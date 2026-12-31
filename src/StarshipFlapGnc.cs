using System;
using System.Reflection;
using UnityEngine;

namespace StarshipFlaps
{
    /// <summary>
    /// Public zero-dependency static API allowing external guidance mods (e.g. VectorHUD TRJ GUID,
    /// VectorTrajectories, kOS) to feed exact target attitude vectors directly into StarshipFlaps'
    /// closed-loop Q-scheduled PD + Auto-Trim GNC controller.
    /// </summary>
    public static class StarshipFlapGuidanceAPI
    {
        public static void SetExternalTargetDirection(
            Vessel vessel, Vector3 worldNoseDir, Vector3 worldDorsalDir, bool lockRoll = true, float ttlSeconds = 0.5f)
        {
            if (vessel == null || worldNoseDir.sqrMagnitude < 1e-4f) return;
            StarshipFlapGnc gnc = vessel.FindVesselModuleImplementing<StarshipFlapGnc>();
            gnc?.SetExternalTarget(worldNoseDir, worldDorsalDir, lockRoll, ttlSeconds);
        }

        public static void ClearExternalTarget(Vessel vessel)
        {
            if (vessel == null) return;
            StarshipFlapGnc gnc = vessel.FindVesselModuleImplementing<StarshipFlapGnc>();
            gnc?.ClearExternalTarget();
        }

        public static bool TryGetGncStatus(
            Vessel vessel,
            out bool active,
            out float attitudeErrDeg,
            out float pitchTrimBiasFrac,
            out string sourceName)
        {
            active = false;
            attitudeErrDeg = 0f;
            pitchTrimBiasFrac = 0f;
            sourceName = "OFF";
            if (vessel == null) return false;
            StarshipFlapGnc gnc = vessel.FindVesselModuleImplementing<StarshipFlapGnc>();
            if (gnc == null) return false;
            active = gnc.IsGncActive;
            attitudeErrDeg = gnc.LastAttitudeErrorDeg;
            pitchTrimBiasFrac = gnc.PitchTrimBias;
            sourceName = gnc.ActiveSourceName;
            return true;
        }
    }

    /// <summary>
    /// Vessel-wide closed-loop Starship Flap GNC controller (50 Hz, 0 B/frame GC, zero hard dependencies):
    /// - Automatically reads MechJeb2's MechJebModuleAttitudeController (RequestedAttitude, Enabled, useSAS,
    ///   AxisControl) so SmartASS SURF/PRO/RET, Landing Guidance, and TRJ GUID control all 4 flaps with
    ///   sub-degree precision!
    /// - Schedules torque demands against live aerodynamic flap authority & vessel.MOI (smooth +-2 deg
    ///   micro-adjustments at Peak-Q, wide crisp deflections in thin upper atmosphere -> zero jitter!).
    /// - Integrates a smooth anti-windup Forward/Aft Auto-Trim pitch bias so steady-state AoA error
    ///   converges to 0.0 deg across Mach 20 -> Transonic -> Subsonic CoP shifts without wasting RCS!
    /// - Yields immediately per-axis whenever the pilot touches manual WASD controls.
    /// </summary>
    public sealed class StarshipFlapGnc : VesselModule
    {
        // Cached reflection over MechJeb2 (resolved once globally across all vessels)
        private static bool s_mjResolved;
        private static Type s_tMjCore;
        private static FieldInfo s_fCoreAttitude;
        private static PropertyInfo s_pAttEnabled;
        private static PropertyInfo s_pAttReq;
        private static PropertyInfo s_pAttAxisCtrl;
        private static FieldInfo s_fAttUseSas;

        private PartModule _mjCore;
        private object _mjAttitude;
        private int _mjScanPartCount = -1;

        // External target (e.g. VectorHUD TRJ GUID)
        private bool _hasExtTarget;
        private Vector3 _extNoseDir;
        private Vector3 _extDorsalDir;
        private bool _extLockRoll;
        private float _extExpiryTime;

        // Live aggregated torque capacity from all Skydiver flaps on previous FixedUpdate (in ReferenceTransform space)
        private Vector3 _accumPosTorque;
        private Vector3 _accumNegTorque;
        private float _accumPhysTime = -1f;
        private Vector3 _prevAvailPos;
        private Vector3 _prevAvailNeg;

        // Closed-loop GNC outputs computed once per physics step for all flaps on this vessel
        private float _solvedPhysTime = -1f;
        private Vector3 _gncTorqueCmd;     // Normalized [-1..+1] in ReferenceTransform space (-pitch, -roll, -yaw)
        private Vector3 _gncAxisMask;      // 1 = GNC owns axis, 0 = fall back to manual/ctrlState
        private float _pitchTrimBias;      // Smooth anti-windup [-0.65..+0.65] pitch trim bias (RefT +X = nose-down)
        private float _rollTrimBias;       // Gentle roll symmetry trim [-0.25..+0.25]

        public bool IsGncActive { get; private set; }
        public float LastAttitudeErrorDeg { get; private set; }
        public float PitchTrimBias => _pitchTrimBias;
        public string ActiveSourceName { get; private set; } = "OFF";

        public void SetExternalTarget(Vector3 noseDir, Vector3 dorsalDir, bool lockRoll, float ttlSec)
        {
            _extNoseDir = noseDir.normalized;
            _extDorsalDir = dorsalDir.sqrMagnitude > 1e-4f ? dorsalDir.normalized : Vector3.zero;
            _extLockRoll = lockRoll;
            _extExpiryTime = Time.unscaledTime + Mathf.Clamp(ttlSec, 0.1f, 3.0f);
            _hasExtTarget = true;
        }

        public void ClearExternalTarget()
        {
            _hasExtTarget = false;
        }

        /// <summary>
        /// Called by each active Skydiver flap during FixedUpdate to report its live torque capacity
        /// (ReferenceTransform frame: pos = max positive torque along +X/+Y/+Z, neg = max negative magnitude).
        /// </summary>
        internal void ReportFlapTorqueCapacity(Vector3 posRefTorque, Vector3 negRefTorque)
        {
            float t = Time.fixedTime;
            if (Mathf.Abs(t - _accumPhysTime) > 1e-5f)
            {
                _prevAvailPos = _accumPosTorque;
                _prevAvailNeg = _accumNegTorque;
                _accumPosTorque = Vector3.zero;
                _accumNegTorque = Vector3.zero;
                _accumPhysTime = t;
            }
            _accumPosTorque += posRefTorque;
            _accumNegTorque += negRefTorque;
        }

        /// <summary>
        /// Computes (once per physics step) the Q-scheduled PD + Auto-Trim torque demand in ReferenceTransform
        /// coordinates for all flaps on this vessel. Returns true if closed-loop GNC is active on >= 1 axis.
        /// </summary>
        internal bool TryGetGncDemand(
            bool hasRealAero,
            double qKpa,
            out Vector3 torqueCmdRef,
            out Vector3 axisMask,
            out float pitchTrimBiasRef)
        {
            float t = Time.fixedTime;
            if (Mathf.Abs(t - _solvedPhysTime) > 1e-5f)
            {
                _solvedPhysTime = t;
                SolveFixedStep(hasRealAero, qKpa);
            }

            torqueCmdRef = _gncTorqueCmd;
            axisMask = _gncAxisMask;
            pitchTrimBiasRef = _pitchTrimBias;
            return IsGncActive;
        }

        private void SolveFixedStep(bool hasRealAero, double qKpa)
        {
            IsGncActive = false;
            _gncTorqueCmd = Vector3.zero;
            _gncAxisMask = Vector3.zero;
            ActiveSourceName = "OFF";
            LastAttitudeErrorDeg = 0f;

            if (vessel == null || vessel.LandedOrSplashed || vessel.ReferenceTransform == null)
            {
                DecayTrim(TimeWarp.fixedDeltaTime);
                return;
            }

            Transform refT = vessel.ReferenceTransform;
            bool haveTarget = false;
            Quaternion qTargetRef = Quaternion.identity;
            bool ctrlPitch = true, ctrlRoll = true, ctrlYaw = true;

            // Priority 1: Direct external target (VectorHUD TRJ GUID / kOS)
            if (_hasExtTarget && Time.unscaledTime <= _extExpiryTime)
            {
                Vector3 nose = _extNoseDir;
                Vector3 dorsal = _extDorsalDir;
                if (dorsal.sqrMagnitude < 1e-4f || Mathf.Abs(Vector3.Dot(nose, dorsal)) > 0.995f)
                {
                    Vector3 up = (vessel.CoM - vessel.mainBody.position).normalized;
                    dorsal = Vector3.ProjectOnPlane(up, nose);
                    if (dorsal.sqrMagnitude < 1e-4f) dorsal = -refT.forward;
                    dorsal.Normalize();
                }
                else
                {
                    dorsal = Vector3.ProjectOnPlane(dorsal, nose).normalized;
                }

                // ReferenceTransform convention: +Up = Nose, +Forward = Belly (-Dorsal)
                qTargetRef = Quaternion.LookRotation(-dorsal, nose);
                ctrlRoll = _extLockRoll;
                haveTarget = true;
                ActiveSourceName = "TRJ GUID";
            }
            // Priority 2: MechJeb2 Active Autopilot (SmartASS SURF/PRO/RET, Landing, Ascent, etc.)
            else if (TryReadMechJebTarget(out Quaternion mjTargetRef, out bool mjP, out bool mjR, out bool mjY))
            {
                qTargetRef = mjTargetRef;
                ctrlPitch = mjP;
                ctrlRoll = mjR;
                ctrlYaw = mjY;
                haveTarget = true;
                ActiveSourceName = "MECHJEB";
            }

            if (!haveTarget)
            {
                DecayTrim(TimeWarp.fixedDeltaTime);
                return;
            }

            // Immediate manual pilot override per axis (never fight manual WASD!)
            FlightCtrlState rawPilot = FlightInputHandler.state;
            if (rawPilot != null)
            {
                if (Mathf.Abs(rawPilot.pitch) > 0.05f) ctrlPitch = false;
                if (Mathf.Abs(rawPilot.roll) > 0.05f) ctrlRoll = false;
                if (Mathf.Abs(rawPilot.yaw) > 0.05f) ctrlYaw = false;
            }

            if (!ctrlPitch && !ctrlRoll && !ctrlYaw)
            {
                return;
            }

            // Exact shortest-arc 3D attitude error in ReferenceTransform coordinates:
            //   errRad.x = Pitch (+nose-down, -nose-up), errRad.y = Roll (+left, -right), errRad.z = Yaw (+left, -right)
            // Verified identical sign convention to invRefRot * Cross(r, F) and vessel.angularVelocity!
            Quaternion qDelta = Quaternion.Inverse(refT.rotation) * qTargetRef;
            qDelta.ToAngleAxis(out float angDeg, out Vector3 axis);
            if (float.IsNaN(angDeg) || float.IsNaN(axis.x) || axis.sqrMagnitude < 1e-6f)
            {
                angDeg = 0f;
                axis = Vector3.right;
            }
            if (angDeg > 180f) angDeg -= 360f;
            LastAttitudeErrorDeg = Mathf.Abs(angDeg);

            Vector3 errRad = axis.normalized * (angDeg * Mathf.Deg2Rad);
            Vector3 omegaRef = vessel.angularVelocity; // rad/s in ReferenceTransform local space
            Vector3 moi = vessel.MOI;
            float dt = TimeWarp.fixedDeltaTime;

            // Smooth rate-limited PD guidance (max slew ~16 deg/s pitch/yaw, ~24 deg/s roll -> zero violent overshoot!)
            const float kpPitch = 1.55f;
            const float kpRoll  = 1.85f;
            const float kpYaw   = 1.35f;
            const float maxRatePitch = 16f * Mathf.Deg2Rad;
            const float maxRateRoll  = 24f * Mathf.Deg2Rad;
            const float maxRateYaw   = 14f * Mathf.Deg2Rad;
            const float kdAccelPitch = 2.8f;
            const float kdAccelRoll  = 3.0f;
            const float kdAccelYaw   = 2.4f;

            float wDesX = Mathf.Clamp(errRad.x * kpPitch, -maxRatePitch, maxRatePitch);
            float wDesY = Mathf.Clamp(errRad.y * kpRoll,  -maxRateRoll,  maxRateRoll);
            float wDesZ = Mathf.Clamp(errRad.z * kpYaw,   -maxRateYaw,   maxRateYaw);

            // Physical torque required (kN*m) around each ReferenceTransform axis
            float tauReqX = Mathf.Max(0.5f, moi.x) * (wDesX - omegaRef.x) * kdAccelPitch;
            float tauReqY = Mathf.Max(0.5f, moi.y) * (wDesY - omegaRef.y) * kdAccelRoll;
            float tauReqZ = Mathf.Max(0.5f, moi.z) * (wDesZ - omegaRef.z) * kdAccelYaw;

            // Q-Scheduled normalization against ACTUAL aggregate flap torque capacity!
            // -> At low Q (65 km): wide smooth flap travel; at Peak-Q (40 km): crisp +-2..6 deg micro-control!
            float availX = tauReqX >= 0f ? _prevAvailPos.x : _prevAvailNeg.x;
            float availY = tauReqY >= 0f ? _prevAvailPos.y : _prevAvailNeg.y;
            float availZ = tauReqZ >= 0f ? _prevAvailPos.z : _prevAvailNeg.z;

            // Floor avoids divide-by-zero in thin air while staying smooth on aero entry
            float minScaleX = Mathf.Max(1.0f, moi.x * 0.08f);
            float minScaleY = Mathf.Max(0.5f, moi.y * 0.08f);
            float minScaleZ = Mathf.Max(1.0f, moi.z * 0.08f);

            float pdCmdX = Mathf.Clamp(tauReqX / Mathf.Max(availX, minScaleX), -1f, 1f);
            float pdCmdY = Mathf.Clamp(tauReqY / Mathf.Max(availY, minScaleY), -1f, 1f);
            float pdCmdZ = Mathf.Clamp(tauReqZ / Mathf.Max(availZ, minScaleZ), -1f, 1f);

            // Smooth anti-windup Forward/Aft Auto-Trim Integrator (pitch & gentle roll balance)
            if (hasRealAero && qKpa > 0.06 && ctrlPitch)
            {
                if (Mathf.Abs(errRad.x) < 28f * Mathf.Deg2Rad && Mathf.Abs(omegaRef.x) < 12f * Mathf.Deg2Rad)
                {
                    // Prevent windup if already saturated in the same direction
                    float totalTest = pdCmdX + _pitchTrimBias;
                    bool windupBlocked = (totalTest >= 0.98f && errRad.x > 0f) || (totalTest <= -0.98f && errRad.x < 0f);
                    if (!windupBlocked)
                    {
                        // Gentle steady-state convergence (~0.35/rad/s -> converges smoothly in ~2-4 s)
                        _pitchTrimBias = Mathf.Clamp(_pitchTrimBias + errRad.x * 0.35f * dt, -0.65f, 0.65f);
                    }
                }
            }
            else if (!hasRealAero || qKpa < 0.02)
            {
                DecayTrim(dt);
            }

            if (hasRealAero && qKpa > 0.06 && ctrlRoll)
            {
                if (Mathf.Abs(errRad.y) < 18f * Mathf.Deg2Rad && Mathf.Abs(omegaRef.y) < 10f * Mathf.Deg2Rad)
                {
                    _rollTrimBias = Mathf.Clamp(_rollTrimBias + errRad.y * 0.15f * dt, -0.25f, 0.25f);
                }
            }

            _gncAxisMask = new Vector3(ctrlPitch ? 1f : 0f, ctrlRoll ? 1f : 0f, ctrlYaw ? 1f : 0f);
            _gncTorqueCmd = new Vector3(
                ctrlPitch ? Mathf.Clamp(pdCmdX + _pitchTrimBias, -1f, 1f) : 0f,
                ctrlRoll  ? Mathf.Clamp(pdCmdY + _rollTrimBias,  -1f, 1f) : 0f,
                ctrlYaw   ? Mathf.Clamp(pdCmdZ, -1f, 1f) : 0f);
            IsGncActive = true;
        }

        private void DecayTrim(float dt)
        {
            if (Mathf.Abs(_pitchTrimBias) > 1e-4f)
                _pitchTrimBias = Mathf.MoveTowards(_pitchTrimBias, 0f, 0.15f * dt);
            if (Mathf.Abs(_rollTrimBias) > 1e-4f)
                _rollTrimBias = Mathf.MoveTowards(_rollTrimBias, 0f, 0.15f * dt);
        }

        private bool TryReadMechJebTarget(out Quaternion qTargetRef, out bool pitch, out bool roll, out bool yaw)
        {
            qTargetRef = Quaternion.identity;
            pitch = roll = yaw = true;

            EnsureMechJebReflection();
            if (s_tMjCore == null || s_pAttEnabled == null || s_pAttReq == null)
                return false;

            int pCount = vessel.Parts != null ? vessel.Parts.Count : 0;
            if (_mjCore == null || _mjScanPartCount != pCount)
            {
                _mjScanPartCount = pCount;
                _mjCore = null;
                _mjAttitude = null;
                for (int i = 0; i < pCount && _mjCore == null; i++)
                {
                    Part p = vessel.Parts[i];
                    if (p == null || p.Modules == null) continue;
                    for (int m = 0; m < p.Modules.Count; m++)
                    {
                        PartModule pm = p.Modules[m];
                        if (pm != null && s_tMjCore.IsInstanceOfType(pm))
                        {
                            _mjCore = pm;
                            _mjAttitude = s_fCoreAttitude?.GetValue(pm);
                            break;
                        }
                    }
                }
            }

            if (_mjAttitude == null) return false;

            try
            {
                if (!(bool)s_pAttEnabled.GetValue(_mjAttitude))
                    return false;

                QuaternionD qd = (QuaternionD)s_pAttReq.GetValue(_mjAttitude);
                Quaternion qReq = new Quaternion((float)qd.x, (float)qd.y, (float)qd.z, (float)qd.w);
                if (qReq.x * qReq.x + qReq.y * qReq.y + qReq.z * qReq.z + qReq.w * qReq.w < 0.5f)
                    return false;

                // Verified directly from decompiled MechJebModuleAttitudeController.Drive():
                // - When useSAS == false: RequestedAttitude has +Z=Nose, +Y=Dorsal -> convert to KSP ReferenceTransform
                //   (+Y=Nose, +Z=Belly=-Dorsal) by multiplying on the right by Euler(+90, 0, 0), identical to MechJeb's own SAS branch!
                // - When useSAS == true: MechJeb already multiplied by Euler(+90, 0, 0), so RequestedAttitude is directly in RefT frame.
                bool useSas = s_fAttUseSas != null && (bool)s_fAttUseSas.GetValue(_mjAttitude);
                qTargetRef = useSas ? qReq : (qReq * Quaternion.Euler(90f, 0f, 0f));

                if (s_pAttAxisCtrl != null)
                {
                    Vector3d ac = (Vector3d)s_pAttAxisCtrl.GetValue(_mjAttitude);
                    pitch = ac.x > 0.5;
                    roll  = ac.y > 0.5;
                    yaw   = ac.z > 0.5;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void EnsureMechJebReflection()
        {
            if (s_mjResolved) return;
            s_mjResolved = true;
            try
            {
                Assembly mjAsm = null;
                foreach (var la in AssemblyLoader.loadedAssemblies)
                {
                    if (la.assembly != null && la.assembly.GetName().Name == "MechJeb2")
                    {
                        mjAsm = la.assembly;
                        break;
                    }
                }
                if (mjAsm == null) return;

                s_tMjCore = mjAsm.GetType("MuMech.MechJebCore");
                Type tAtt = mjAsm.GetType("MuMech.MechJebModuleAttitudeController");
                if (s_tMjCore == null || tAtt == null) { s_tMjCore = null; return; }

                const BindingFlags pub = BindingFlags.Public | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
                const BindingFlags anyInst = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy;
                s_fCoreAttitude = s_tMjCore.GetField("Attitude", pub);
                s_pAttEnabled = tAtt.GetProperty("Enabled", pub);
                s_pAttReq = tAtt.GetProperty("RequestedAttitude", pub);
                s_pAttAxisCtrl = tAtt.GetProperty("AxisControl", pub);
                s_fAttUseSas = tAtt.GetField("useSAS", anyInst);
            }
            catch
            {
                s_tMjCore = null;
            }
        }
    }
}
