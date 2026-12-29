using System;
using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace StarshipFlaps
{
    /// <summary>
    /// High-performance Starship-style aerodynamic control flap module for KSP 1.12.5.
    ///
    /// Engineering highlights:
    /// - True 0..90 deg AoA stock-compatible lifting + drag surface physics driven directly by the
    ///   hinged blade's real-time world normal and shifting Center of Pressure (CoP).
    /// - Physics-Jacobian two-branch 4-flap control mixer supporting Pitch, Roll, and true diagonal
    ///   X-mixing Yaw from vessel.ctrlState (works natively with Manual WASD, Stock SAS, and MechJeb2).
    /// - Implements ITorqueProvider so Stock SAS and MechJeb2 Smart A.S.S. receive accurate live
    ///   aerodynamic torque authority scaled by dynamic pressure Q and CoM lever arm.
    /// - Implements ILiftProvider so the VAB/SPH Center of Lift marker reflects flap area & fold angle.
    /// - Automatic VAB 2x Radial & SPH Mirror Symmetry detection with shared positive-winding Z-mirror
    ///   mesh cache (keeps windward TPS tiles aligned to the rocket belly on both sides).
    /// - Seamless B9PartSwitch (ModuleDataChanged) + TweakScale live linear scale tracking without
    ///   double-scaling or drift when switching variants & scale in any order.
    /// - Zero per-frame heap allocations (0 B/frame GC) in FixedUpdate / LateUpdate / GetPotentialTorque,
    ///   plus GPU MaterialPropertyBlock blackbody leading-edge reentry thermal glow.
    /// </summary>
    public class ModuleStarshipFlap : PartModule, ITorqueProvider, ILiftProvider
    {
        public const int ModeAscent = 0;
        public const int ModeSkydiver = 1;
        public const int ModeFlip = 2;
        public const int ModeFolded = 3;
        public const int ModeManual = 4;

        private const int MirrorModeAuto = 0;
        private const int MirrorModeStandard = 1;
        private const int MirrorModeMirrored = 2;

        // KSP Stock Wing conversion: deflectionLiftCoeff ≈ area_m2 / 3.52 (Big-S Delta 17.6 m^2 -> 5.0)
        private const float AreaToLiftCoeff = 1f / 3.52f;
        private const float Deg2Rad = Mathf.Deg2Rad;
        private const float TorqueConservationFactor = 0.85f;
        private const float GlowStartTemp = 750f;
        private const float GlowMaxTemp = 3100f;

        private static readonly int EmissiveColorPropId = Shader.PropertyToID("_EmissiveColor");

        // Shared static Stock lifting surface curves (cached once across all flap instances).
        private static FloatCurve s_liftCurve;
        private static FloatCurve s_liftMachCurve;
        private static FloatCurve s_dragCurve;
        private static FloatCurve s_dragMachCurve;
        private static bool s_curvesLoaded;

        // =========================================================================
        // Config / B9PartSwitch-driven physical specs
        // =========================================================================

        [KSPField]
        public string hingeTransformName = "HingePivot";

        [KSPField]
        public string fairingTransformName = "HingeFairing";

        /// <summary>True for forward/canard flaps, false for aft skirt flaps (fallback when near CoM).</summary>
        [KSPField]
        public bool isForwardFlap = false;

        /// <summary>Authored planform area (m^2) at this part's default config scale (updated by B9 shape DATA).</summary>
        [KSPField]
        public float flapArea = 7.40f;

        /// <summary>Part-local blade Center of Pressure offset relative to HingePivot at 0 deg fold (meters, X negative).</summary>
        [KSPField]
        public Vector3 bladeCopLocal = new Vector3(-1.05f, 0.0f, 0.0f);

        /// <summary>Aerodynamic drag multiplier at 90 deg broadside AoA (calibrated for realistic RSS/Stock belly-flop terminal velocity).</summary>
        [KSPField]
        public float dragMultiplier = 1.15f;

        /// <summary>Aerodynamic lift multiplier (drives glide L/D and diagonal yaw authority).</summary>
        [KSPField]
        public float liftMultiplier = 1.00f;

        /// <summary>Minimum allowed fold angle (degrees, 0 = flat extended).</summary>
        [KSPField]
        public float minFoldAngle = 0f;

        /// <summary>Maximum allowed fold angle (degrees, 90 = fully folded leeward).</summary>
        [KSPField]
        public float maxFoldAngle = 88f;

        /// <summary>Default stowed fold angle in Ascent mode (degrees).</summary>
        [KSPField]
        public float ascentFoldAngle = 0f;

        /// <summary>Maximum actuator angular speed (deg/s).</summary>
        [KSPField]
        public float actuatorSpeed = 55f;

        /// <summary>ElectricCharge/s consumed at full actuator slew rate at default part scale.</summary>
        [KSPField]
        public float actuatorEcRate = 0.6f;

        /// <summary>Base scale factor of this part relative to the 5.0m reference model (0.50, 0.75, 1.00, 1.50, 1.80).</summary>
        [KSPField]
        public float basePartScale = 1.0f;

        // Per-shape aerodynamic profiles read from active Blade_* transform.
        // Keeping shape specs here instead of a second B9 MODULE{DATA} prevents B9PartSwitch Deactivate()
        // from resetting flapFinish thermal DATA when switching flapShape!
        private struct ShapeSlot
        {
            public GameObject BladeObject;
            public float FlapArea;
            public Vector3 BladeCopLocal;
        }

        private readonly List<ShapeSlot> _shapeSlots = new List<ShapeSlot>(8);
        private int _activeShapeIndex = -1;
        private float _activeFlapArea = 7.40f;
        private Vector3 _activeBladeCopLocal = new Vector3(-1.05f, 0.0f, 0.0f);

        // --- B9PartSwitch Thermal Protection (TPS) DATA fields ---

        [KSPField]
        public bool tpsProtected = false;

        [KSPField]
        public double tpsEmissiveConstant = 0.60;

        [KSPField]
        public double tpsSkinInternalConductionMult = 0.50;

        [KSPField]
        public double tpsSkinThermalMassModifier = 1.00;

        [KSPField]
        public double tpsMaxTemp = 2400.0;

        [KSPField]
        public double tpsSkinMaxTemp = 2600.0;

        [KSPField]
        public double tpsLeewardSkinMaxTemp = 2500.0;

        // =========================================================================
        // Persisted Flight & Editor PAW Controls
        // =========================================================================

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_mode", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_ChooseOption(scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All,
            options = new[] { "Ascent", "Skydiver", "Flip", "Folded", "Manual" })]
        public int flightMode = ModeSkydiver;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_trim", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 5f, maxValue = 80f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float skydiverTrim = 40f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_authority", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0f, maxValue = 45f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float controlAuthority = 42f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_strength", guiFormat = "F2", guiUnits = "x", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0.50f, maxValue = 2.50f, stepIncrement = 0.05f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float aeroStrength = 1.00f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_gnc", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Auto (MJ2/TRJ)", disabledText = "Manual / SAS", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool enablePrecisionGnc = true;

        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "#LOC_StarshipFlaps_paw_gncStatus", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public string gncStatus = "Standby";

        [KSPAxisField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_manualAngle", guiFormat = "F0", guiUnits = "\u00B0",
            minValue = 0f, maxValue = 88f, incrementalSpeed = 35f, axisMode = KSPAxisMode.Incremental, groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0f, maxValue = 88f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float manualFoldAngle = 45f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_pitch", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool enablePitch = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_roll", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool enableRoll = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_yaw", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool enableYaw = true;

        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_previewFold", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0f, maxValue = 88f, stepIncrement = 1f, scene = UI_Scene.Editor, affectSymCounterparts = UI_Scene.Editor)]
        public float editorPreviewFold = 0f;

        [KSPField(isPersistant = true)]
        public int mirrorMode = MirrorModeAuto;

        [KSPField(isPersistant = true)]
        public bool bellyInvert = false;

        [KSPField(isPersistant = true)]
        public bool isMirrored = false;

        [KSPField(guiActive = false, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_orientation", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public string orientationStatus = "Auto (Port)";

        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "#LOC_StarshipFlaps_paw_angle", guiFormat = "F1", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public float currentFoldAngle = 0f;

        [KSPField(guiFormat = "F2", guiActive = false, guiName = "#autoLOC_6001708", guiUnits = "#autoLOC_7001408")]
        public float liftScalar;

        [KSPField(guiFormat = "F2", guiActive = false, guiName = "#autoLOC_6001711", guiUnits = "#autoLOC_7001408")]
        public float dragScalar;

        // =========================================================================
        // Runtime Cached References (Zero-GC hot paths)
        // =========================================================================

        private Transform _partTransform;
        private Transform _modelRoot;
        private Transform _hingePivot;
        private Transform _fairingRoot;
        private Quaternion _hingeNeutralRot = Quaternion.identity;
        private Vector3 _hingeLocalPos;
        private float _prefabModelScale = 1f;

        private bool _initialized;
        private bool _mirrorAppliedOnce;
        private bool _appliedMirrorState;
        private float _lastAppliedFoldAngle = float.NaN;
        private float _lastAppliedGlowLevel = -1f;

        private BaseField _liftField;
        private BaseField _dragField;
        private int _ecResourceId = -1;

        private Vector3 _cachedPotentialTorquePos;
        private Vector3 _cachedPotentialTorqueNeg;
        private Vector3 _lastLiftForce;
        private Vector3 _lastDragForce;
        private Vector3 _lastCopWorld;

        private ArrowPointer _liftArrow;
        private ArrowPointer _dragArrow;
        private StarshipFlapGnc _cachedGnc;
        private Vessel _cachedGncVessel;
        private string _lastGncSrc;
        private int _lastGncTrimHalfDeg = int.MinValue;

        private MaterialPropertyBlock _mpb;

        private struct MeshSlot
        {
            public MeshFilter Filter;
            public Mesh OriginalMesh;
        }

        private struct ColliderSlot
        {
            public BoxCollider Collider;
            public Vector3 OriginalCenter;
        }

        private readonly List<MeshSlot> _meshSlots = new List<MeshSlot>(16);
        private readonly List<ColliderSlot> _colliderSlots = new List<ColliderSlot>(16);
        private readonly List<Renderer> _renderers = new List<Renderer>(16);

        // ILiftProvider
        public bool DisableBodyLift => true;
        public bool IsLifting => liftScalar > 0.001f;

        // =========================================================================
        // KSP Lifecycle
        // =========================================================================

        public override void OnAwake()
        {
            base.OnAwake();
            _partTransform = part != null ? part.partTransform : transform;
            _liftField = Fields["liftScalar"];
            _dragField = Fields["dragScalar"];
            EnsureStaticAeroCurves();
        }

        public override void OnLoad(ConfigNode node)
        {
            base.OnLoad(node);
            if (_initialized)
            {
                ApplyThermalSpecs(1f);
            }
        }

        public override void OnStart(StartState state)
        {
            base.OnStart(state);
            EnsureStaticAeroCurves();

            PartResourceDefinition ecDef = PartResourceLibrary.Instance != null
                ? PartResourceLibrary.Instance.GetDefinition("ElectricCharge")
                : null;
            _ecResourceId = ecDef != null ? ecDef.id : -1;

            if (_liftField != null)
            {
                _liftField.guiUnits = Localizer.Format(_liftField.guiUnits);
            }
            if (_dragField != null)
            {
                _dragField.guiUnits = Localizer.Format(_dragField.guiUnits);
            }

            InitializeModelCache();
            SyncActiveShapeSpec();
            UpdateMirrorState(forceApply: true);
            ApplyThermalSpecs(1f);

            if (HighLogic.LoadedSceneIsEditor)
            {
                currentFoldAngle = Mathf.Clamp(editorPreviewFold, minFoldAngle, maxFoldAngle);
                ApplyHingeRotation(currentFoldAngle, force: true);
                GameEvents.onEditorShipModified.Add(OnEditorShipModified);
            }
            else if (HighLogic.LoadedSceneIsFlight)
            {
                currentFoldAngle = GetStaticTargetAngleForMode();
                ApplyHingeRotation(currentFoldAngle, force: true);
            }
        }

        public override void OnStartFinished(StartState state)
        {
            base.OnStartFinished(state);
            if (!_initialized)
            {
                InitializeModelCache();
            }
            SyncActiveShapeSpec();
            UpdateMirrorState(forceApply: true);
            ApplyThermalSpecs(1f);
        }

        public override void OnWillBeCopied(bool asSymCounterpart)
        {
            base.OnWillBeCopied(asSymCounterpart);
            // Temporarily restore clean unmodified prefab meshes, collider centers, and neutral
            // hinge pose before UnityEngine.Object.Instantiate clones this part for symmetry or
            // Alt+Click duplication, preventing mirror-state clone pollution on the counterpart.
            if (!_initialized)
            {
                return;
            }

            if (_mirrorAppliedOnce && _appliedMirrorState)
            {
                ApplyMeshAndColliderMirror(false);
            }
            if (_hingePivot != null)
            {
                _hingePivot.localRotation = _hingeNeutralRot;
            }
        }

        public override void OnWasCopied(PartModule copyPartModule, bool asSymCounterpart)
        {
            base.OnWasCopied(copyPartModule, asSymCounterpart);
            if (_initialized)
            {
                if (_mirrorAppliedOnce)
                {
                    ApplyMeshAndColliderMirror(_appliedMirrorState);
                }
                ApplyHingeRotation(currentFoldAngle, force: true);
            }

            if (asSymCounterpart && part != null && part.symMethod == SymmetryMethod.Mirror
                && copyPartModule is ModuleStarshipFlap copyFlap)
            {
                if (mirrorMode == MirrorModeStandard)
                {
                    copyFlap.mirrorMode = MirrorModeMirrored;
                }
                else if (mirrorMode == MirrorModeMirrored)
                {
                    copyFlap.mirrorMode = MirrorModeStandard;
                }
            }
        }

        public override void OnCopy(PartModule fromModule)
        {
            base.OnCopy(fromModule);
            if (HighLogic.LoadedSceneIsEditor && _initialized)
            {
                UpdateMirrorState(forceApply: true);
            }
        }

        public void OnDestroy()
        {
            if (HighLogic.LoadedSceneIsEditor)
            {
                GameEvents.onEditorShipModified.Remove(OnEditorShipModified);
            }
            DestroyAeroArrows();
        }

        private void OnEditorShipModified(ShipConstruct ship)
        {
            if (_initialized)
            {
                SyncActiveShapeSpec();
                UpdateMirrorState(forceApply: false);
            }
        }

        /// <summary>
        /// Invoked automatically by B9PartSwitch's ModuleDataHandlerBasic whenever finish/TPS changes.
        /// </summary>
        [KSPEvent(guiActive = false, guiActiveEditor = false, active = true)]
        public void ModuleDataChanged(BaseEventDetails details)
        {
            if (!_initialized)
            {
                InitializeModelCache();
            }
            SyncActiveShapeSpec();
            UpdateMirrorState(forceApply: true);
            ApplyThermalSpecs(1f);
            _lastAppliedGlowLevel = -1f;
            if (HighLogic.LoadedSceneIsEditor)
            {
                ApplyHingeRotation(Mathf.Clamp(editorPreviewFold, minFoldAngle, maxFoldAngle), force: true);
            }
        }

        // =========================================================================
        // PAW Events & Action Groups
        // =========================================================================

        [KSPEvent(guiActive = false, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_evt_cycleMirror", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public void CycleMirrorModeEvent()
        {
            mirrorMode = (mirrorMode + 1) % 3;
            UpdateMirrorState(forceApply: true);
            ApplyHingeRotation(currentFoldAngle, force: true);
        }

        [KSPEvent(guiActive = false, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_evt_swapBelly", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public void SwapBellyDirectionEvent()
        {
            bool nextInvert = !bellyInvert;
            bellyInvert = nextInvert;
            UpdateMirrorState(forceApply: true);
            ApplyHingeRotation(currentFoldAngle, force: true);

            if (part != null && part.symmetryCounterparts != null)
            {
                for (int i = 0; i < part.symmetryCounterparts.Count; i++)
                {
                    Part sym = part.symmetryCounterparts[i];
                    if (sym == null) continue;
                    ModuleStarshipFlap other = sym.FindModuleImplementing<ModuleStarshipFlap>();
                    if (other != null)
                    {
                        other.bellyInvert = nextInvert;
                        other.UpdateMirrorState(forceApply: true);
                        other.ApplyHingeRotation(other.currentFoldAngle, force: true);
                    }
                }
            }
        }

        [KSPAction("#LOC_StarshipFlaps_act_ascent")]
        public void SetModeAscentAction(KSPActionParam param) => flightMode = ModeAscent;

        [KSPAction("#LOC_StarshipFlaps_act_skydiver")]
        public void SetModeSkydiverAction(KSPActionParam param) => flightMode = ModeSkydiver;

        [KSPAction("#LOC_StarshipFlaps_act_flip")]
        public void SetModeFlipAction(KSPActionParam param) => flightMode = ModeFlip;

        [KSPAction("#LOC_StarshipFlaps_act_folded")]
        public void SetModeFoldedAction(KSPActionParam param) => flightMode = ModeFolded;

        [KSPAction("#LOC_StarshipFlaps_act_cycle")]
        public void CycleModeAction(KSPActionParam param)
        {
            flightMode = (flightMode + 1) % 5;
        }

        // =========================================================================
        // Editor Live Preview & Mirror Tracking
        // =========================================================================

        public void LateUpdate()
        {
            if (!HighLogic.LoadedSceneIsEditor || !_initialized)
            {
                return;
            }

            SyncActiveShapeSpec();
            if (mirrorMode == MirrorModeAuto)
            {
                UpdateMirrorState(forceApply: false);
            }

            float targetPreview = Mathf.Clamp(editorPreviewFold, minFoldAngle, maxFoldAngle);
            if (Mathf.Abs(targetPreview - currentFoldAngle) > 0.01f)
            {
                currentFoldAngle = Mathf.MoveTowards(currentFoldAngle, targetPreview, 180f * Time.deltaTime);
                ApplyHingeRotation(currentFoldAngle, force: false);
            }
        }

        // =========================================================================
        // Flight Physics Loop (Zero-GC FixedUpdate)
        // =========================================================================

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || !_initialized || part == null || vessel == null)
            {
                return;
            }

            if (_liftField != null)
            {
                _liftField.guiActive = PhysicsGlobals.AeroDataDisplay;
            }
            if (_dragField != null)
            {
                _dragField.guiActive = PhysicsGlobals.AeroDataDisplay;
            }

            float dt = TimeWarp.fixedDeltaTime;
            float liveScale = GetLiveLinearScale();
            float effectiveAreaM2 = _activeFlapArea * liveScale * liveScale;

            // 1. Dynamic pressure & local airflow velocity
            // FAR / FARRedux zeroes part.dynamicPressurekPa via ModularFlightIntegratorRegisterer and
            // stores flight Q in vessel.dynamicPressurekPa -> fall back seamlessly for 100% FAR compatibility!
            double qLiftKpa = 0.0;
            double qDragKpa = 0.0;
            Vector3 nVel = Vector3.zero;
            float mach = 0f;
            bool hasAero = false;

            if (part.Rigidbody != null && !part.ShieldedFromAirstream)
            {
                double sub = part.submergedPortion;
                double air = 1.0 - sub;
                double airQ = part.dynamicPressurekPa > 1e-6 ? part.dynamicPressurekPa : vessel.dynamicPressurekPa;
                qLiftKpa = airQ * air + part.submergedDynamicPressurekPa * sub * part.submergedLiftScalar;
                qDragKpa = airQ * air + part.submergedDynamicPressurekPa * sub * part.submergedDragScalar;

                if (qLiftKpa > 1e-5 || qDragKpa > 1e-5)
                {
                    Vector3 copAtCurrent = GetBladeCopWorld(currentFoldAngle, liveScale);
                    Vector3 pointVel = part.Rigidbody.GetPointVelocity(copAtCurrent) + Krakensbane.GetFrameVelocityV3f();
                    float speedSq = pointVel.sqrMagnitude;
                    if (speedSq > 1e-4f)
                    {
                        nVel = pointVel * (1f / Mathf.Sqrt(speedSq));
                        mach = (float)(part.machNumber > 1e-5 ? part.machNumber : vessel.mach);
                        hasAero = true;
                    }
                }
            }

            // 2. Compute target fold angle & update ITorqueProvider authority
            float targetFold = ComputeTargetFoldAndPotentialTorque(
                hasAero, nVel, qLiftKpa, qDragKpa, mach, effectiveAreaM2, liveScale);

            // 3. Slew actuator smoothly (crisp 75+ deg/s active Skydiver/Flip response for SAS/SmartASS)
            float activeSlew = (flightMode == ModeSkydiver || flightMode == ModeFlip)
                ? Mathf.Max(actuatorSpeed, 78f)
                : actuatorSpeed;
            float maxStep = activeSlew * dt;
            float deltaReq = targetFold - currentFoldAngle;
            if (Mathf.Abs(deltaReq) > 1e-3f)
            {
                float effSpeedScale = 1f;
                if (actuatorEcRate > 0f && _ecResourceId != -1)
                {
                    float frac = Mathf.Clamp01(Mathf.Abs(deltaReq) / Mathf.Max(maxStep, 1e-4f));
                    double reqEc = actuatorEcRate * liveScale * liveScale * frac * dt;
                    if (reqEc > 1e-7)
                    {
                        double gotEc = part.RequestResource(_ecResourceId, reqEc, ResourceFlowMode.ALL_VESSEL);
                        if (gotEc < reqEc * 0.9)
                        {
                            // Emergency degraded actuator speed on low EC rather than dead-sticking.
                            effSpeedScale = 0.20f + 0.80f * (float)(gotEc / reqEc);
                        }
                    }
                }

                currentFoldAngle = Mathf.MoveTowards(currentFoldAngle, targetFold, maxStep * effSpeedScale);
                ApplyHingeRotation(currentFoldAngle, force: false);
            }

            // 4. Apply exact aerodynamic lift & drag forces at live shifted CoP
            if (hasAero)
            {
                EvaluateAeroForces(
                    currentFoldAngle, nVel, qLiftKpa, qDragKpa, mach, effectiveAreaM2, liveScale,
                    out _lastLiftForce, out _lastDragForce, out _lastCopWorld, out float windwardDot);

                if (_lastLiftForce.sqrMagnitude > 1e-8f)
                {
                    part.AddForceAtPosition(_lastLiftForce, _lastCopWorld);
                    liftScalar = _lastLiftForce.magnitude;
                }
                else
                {
                    liftScalar = 0f;
                }

                if (_lastDragForce.sqrMagnitude > 1e-8f)
                {
                    part.AddForceAtPosition(_lastDragForce, _lastCopWorld);
                    dragScalar = _lastDragForce.magnitude;
                }
                else
                {
                    dragScalar = 0f;
                }

                // Directional thermal awareness for TPS variants at hypersonic reentry speeds
                if (tpsProtected && mach > 2.5f)
                {
                    ApplyThermalSpecs(windwardDot);
                }

                UpdateAeroArrows();
            }
            else
            {
                liftScalar = 0f;
                dragScalar = 0f;
                _lastLiftForce = Vector3.zero;
                _lastDragForce = Vector3.zero;
                if (_liftArrow != null || _dragArrow != null)
                {
                    DestroyAeroArrows();
                }
            }

            // 5. GPU blackbody leading-edge reentry glow (zero cost when cool)
            UpdateThermalGlow();
        }

        // =========================================================================
        // Physics-Jacobian Two-Branch 4-Flap Mixer & ITorqueProvider
        // =========================================================================

        private float ComputeTargetFoldAndPotentialTorque(
            bool hasAero,
            Vector3 nVel,
            double qLiftKpa,
            double qDragKpa,
            float mach,
            float effectiveAreaM2,
            float liveScale)
        {
            _cachedPotentialTorquePos = Vector3.zero;
            _cachedPotentialTorqueNeg = Vector3.zero;

            if (flightMode == ModeAscent)
            {
                return Mathf.Clamp(ascentFoldAngle, minFoldAngle, maxFoldAngle);
            }
            if (flightMode == ModeFolded)
            {
                return maxFoldAngle;
            }
            if (flightMode == ModeManual)
            {
                return Mathf.Clamp(manualFoldAngle, minFoldAngle, maxFoldAngle);
            }

            Transform refT = vessel.ReferenceTransform;
            if (refT == null)
            {
                return Mathf.Clamp(skydiverTrim, minFoldAngle, maxFoldAngle);
            }

            Vector3 com = vessel.CurrentCoM;
            Quaternion invRefRot = Quaternion.Inverse(refT.rotation);

            // Flip mode: automatically fold forward flaps and extend aft flaps for rapid tail-down pitch-up,
            // while retaining damped roll/yaw stability authority!
            float baseTrim;
            float auth;
            bool flipForward = false;
            if (flightMode == ModeFlip)
            {
                Vector3 copMid = GetBladeCopWorld(skydiverTrim, liveScale);
                float longOffset = Vector3.Dot(copMid - com, refT.up);
                flipForward = Mathf.Abs(longOffset) > 0.25f ? (longOffset > 0f) : isForwardFlap;
                baseTrim = flipForward ? Mathf.Max(minFoldAngle, maxFoldAngle - 3f) : Mathf.Min(maxFoldAngle, minFoldAngle + 3f);
                auth = Mathf.Min(controlAuthority, 28f);
            }
            else
            {
                baseTrim = Mathf.Clamp(skydiverTrim, minFoldAngle, maxFoldAngle);
                auth = Mathf.Clamp(controlAuthority, 0f, 45f);
            }

            if (auth < 0.1f || (!enablePitch && !enableRoll && !enableYaw))
            {
                return baseTrim;
            }

            float thetaMin = Mathf.Clamp(baseTrim - auth, minFoldAngle, maxFoldAngle);
            float thetaMax = Mathf.Clamp(baseTrim + auth, minFoldAngle, maxFoldAngle);

            // When in very thin air or sitting on the launchpad, synthesize a belly-flop reference velocity
            // strictly for visual control check so WASD/SAS deflects flaps intuitively without adding any
            // false ITorqueProvider authority.
            Vector3 evalVel = hasAero ? nVel : GetWindwardWorld();
            double evalQLift = hasAero ? qLiftKpa : 1.0;
            double evalQDrag = hasAero ? qDragKpa : 1.0;
            float evalMach = hasAero ? mach : 0.3f;

            // Evaluate exact aerodynamic torque vector at baseTrim, full-fold (thetaMax), and full-extend (thetaMin)
            EvaluateAeroForces(baseTrim, evalVel, evalQLift, evalQDrag, evalMach, effectiveAreaM2, liveScale,
                out Vector3 lMid, out Vector3 dMid, out Vector3 copMidW, out _);
            Vector3 tauMidRef = invRefRot * Vector3.Cross(copMidW - com, lMid + dMid);

            EvaluateAeroForces(thetaMax, evalVel, evalQLift, evalQDrag, evalMach, effectiveAreaM2, liveScale,
                out Vector3 lFold, out Vector3 dFold, out Vector3 copFoldW, out _);
            Vector3 tauFoldDelta = (invRefRot * Vector3.Cross(copFoldW - com, lFold + dFold)) - tauMidRef;

            EvaluateAeroForces(thetaMin, evalVel, evalQLift, evalQDrag, evalMach, effectiveAreaM2, liveScale,
                out Vector3 lExt, out Vector3 dExt, out Vector3 copExtW, out _);
            Vector3 tauExtDelta = (invRefRot * Vector3.Cross(copExtW - com, lExt + dExt)) - tauMidRef;

            // Report realistic physical torque capacity to Stock SAS, MechJeb2, and StarshipFlapGnc (only when real aero exists!)
            if (hasAero && flightMode == ModeSkydiver)
            {
                // KSP ReferenceTransform convention (verified from ModuleReactionWheel):
                // +pitch -> -X torque, +roll -> -Y torque, +yaw -> -Z torque.
                // ITorqueProvider expects non-negative magnitudes in both pos and neg.
                float k = TorqueConservationFactor;
                if (enablePitch)
                {
                    _cachedPotentialTorquePos.x = Mathf.Max(0f, Mathf.Max(-tauFoldDelta.x, -tauExtDelta.x)) * k;
                    _cachedPotentialTorqueNeg.x = Mathf.Max(0f, Mathf.Max(tauFoldDelta.x, tauExtDelta.x)) * k;
                }
                if (enableRoll)
                {
                    _cachedPotentialTorquePos.y = Mathf.Max(0f, Mathf.Max(-tauFoldDelta.y, -tauExtDelta.y)) * k;
                    _cachedPotentialTorqueNeg.y = Mathf.Max(0f, Mathf.Max(tauFoldDelta.y, tauExtDelta.y)) * k;
                }
                if (enableYaw)
                {
                    _cachedPotentialTorquePos.z = Mathf.Max(0f, Mathf.Max(-tauFoldDelta.z, -tauExtDelta.z)) * k;
                    _cachedPotentialTorqueNeg.z = Mathf.Max(0f, Mathf.Max(tauFoldDelta.z, tauExtDelta.z)) * k;
                }

                // Report raw RefT positive/negative torque bounds to vessel-wide StarshipFlapGnc for Q-scheduled normalization
                if (_cachedGncVessel != vessel)
                {
                    _cachedGncVessel = vessel;
                    _cachedGnc = vessel.FindVesselModuleImplementing<StarshipFlapGnc>();
                }
                if (_cachedGnc != null)
                {
                    Vector3 refPos = new Vector3(
                        enablePitch ? Mathf.Max(0f, Mathf.Max(tauFoldDelta.x, tauExtDelta.x)) : 0f,
                        enableRoll  ? Mathf.Max(0f, Mathf.Max(tauFoldDelta.y, tauExtDelta.y)) : 0f,
                        enableYaw   ? Mathf.Max(0f, Mathf.Max(tauFoldDelta.z, tauExtDelta.z)) : 0f);
                    Vector3 refNeg = new Vector3(
                        enablePitch ? Mathf.Max(0f, Mathf.Max(-tauFoldDelta.x, -tauExtDelta.x)) : 0f,
                        enableRoll  ? Mathf.Max(0f, Mathf.Max(-tauFoldDelta.y, -tauExtDelta.y)) : 0f,
                        enableYaw   ? Mathf.Max(0f, Mathf.Max(-tauFoldDelta.z, -tauExtDelta.z)) : 0f);
                    _cachedGnc.ReportFlapTorqueCapacity(refPos, refNeg);
                }
            }

            // Read Stock SAS / MechJeb2 / Manual pilot control state
            FlightCtrlState ctrl = vessel.ctrlState;
            float cmdPitch = (enablePitch && flightMode != ModeFlip) ? ctrl.pitch : 0f;
            float cmdRoll = enableRoll ? ctrl.roll : 0f;
            float cmdYaw = enableYaw ? ctrl.yaw : 0f;

            // Desired torque direction in ReferenceTransform space (-pitch, -roll, -yaw)
            float reqX = -cmdPitch;
            float reqY = -cmdRoll;
            float reqZ = -cmdYaw;

            // Closed-Loop Precision Flap GNC (MechJeb2 Autopilot & VectorHUD TRJ GUID direct attitude + auto-trim!)
            bool gncUsed = false;
            if (enablePrecisionGnc && flightMode == ModeSkydiver)
            {
                if (_cachedGncVessel != vessel)
                {
                    _cachedGncVessel = vessel;
                    _cachedGnc = vessel.FindVesselModuleImplementing<StarshipFlapGnc>();
                }
                if (_cachedGnc != null && _cachedGnc.TryGetGncDemand(hasAero, qDragKpa, out Vector3 gncCmd, out Vector3 gncMask, out float trimBias))
                {
                    if (enablePitch && gncMask.x > 0.5f) { reqX = gncCmd.x; gncUsed = true; }
                    if (enableRoll  && gncMask.y > 0.5f) { reqY = gncCmd.y; gncUsed = true; }
                    if (enableYaw   && gncMask.z > 0.5f) { reqZ = gncCmd.z; gncUsed = true; }
                    if (gncUsed)
                    {
                        string src = _cachedGnc.ActiveSourceName;
                        int halfDeg = Mathf.RoundToInt(trimBias * auth * 2f);
                        if (src != _lastGncSrc || halfDeg != _lastGncTrimHalfDeg)
                        {
                            _lastGncSrc = src;
                            _lastGncTrimHalfDeg = halfDeg;
                            gncStatus = $"{src} (Trim {halfDeg * 0.5f:+0.0;-0.0;0.0}°)";
                        }
                    }
                    else if (_lastGncSrc != "OVR")
                    {
                        _lastGncSrc = "OVR";
                        gncStatus = "Manual Override";
                    }
                }
                else if (_lastGncSrc != "MAN")
                {
                    _lastGncSrc = "MAN";
                    gncStatus = "Manual / SAS";
                }
            }
            else if (_lastGncSrc != "OFF")
            {
                _lastGncSrc = "OFF";
                gncStatus = flightMode == ModeSkydiver ? "Manual / SAS" : "Inactive";
            }

            // Fixed full-authority two-branch mixer: each branch (fold or extend) drives 0..100% of its own
            // physical travel proportional to pilot/GNC demand instead of being throttled by |tauExt|/|tauFold|!
            float foldCommand = 0f;
            foldCommand += ComputeAxisFoldCommand(reqX, tauFoldDelta.x, tauExtDelta.x);
            foldCommand += ComputeAxisFoldCommand(reqY, tauFoldDelta.y, tauExtDelta.y);
            foldCommand += ComputeAxisFoldCommand(reqZ, tauFoldDelta.z, tauExtDelta.z);

            foldCommand = Mathf.Clamp(foldCommand, -1f, 1f);
            float target = foldCommand >= 0f
                ? Mathf.Lerp(baseTrim, thetaMax, foldCommand)
                : Mathf.Lerp(baseTrim, thetaMin, -foldCommand);

            return Mathf.Clamp(target, minFoldAngle, maxFoldAngle);
        }

        private static float ComputeAxisFoldCommand(float desiredTorqueAxis, float tauFoldAxis, float tauExtAxis)
        {
            float absCmd = Mathf.Abs(desiredTorqueAxis);
            if (absCmd < 1e-4f)
            {
                return 0f;
            }

            float maxMag = Mathf.Max(Mathf.Abs(tauFoldAxis), Mathf.Abs(tauExtAxis));
            if (maxMag < 1e-4f)
            {
                return 0f;
            }

            // Check torque alignment of each branch without penalizing the weaker branch's deflection!
            float dotFold = desiredTorqueAxis * tauFoldAxis;
            float dotExt = desiredTorqueAxis * tauExtAxis;
            float minUseful = maxMag * 0.02f * absCmd;

            bool foldValid = dotFold > minUseful;
            bool extValid = dotExt > minUseful;

            if (foldValid && (!extValid || dotFold >= dotExt))
            {
                return Mathf.Clamp01(absCmd);
            }
            if (extValid)
            {
                return -Mathf.Clamp01(absCmd);
            }
            return 0f;
        }

        public void GetPotentialTorque(out Vector3 pos, out Vector3 neg)
        {
            pos = _cachedPotentialTorquePos;
            neg = _cachedPotentialTorqueNeg;
        }

        // =========================================================================
        // Monotonic Newtonian + Flat-Plate 0..90 deg Aerodynamic Model & ILiftProvider
        // =========================================================================

        /// <summary>
        /// Smooth physical flat-plate normal-force coefficient across Mach regimes:
        /// Subsonic flat-plate (1.28) -> Transonic shock peak (1.65) -> Modified Newtonian hypersonic (1.84).
        /// </summary>
        public static float EvaluateNormalCoeff(float mach)
        {
            if (mach <= 0.60f) return 1.28f;
            if (mach <= 1.15f) return 1.28f + 0.37f * ((mach - 0.60f) / 0.55f);
            if (mach <= 3.00f) return 1.65f + 0.13f * ((mach - 1.15f) / 1.85f);
            if (mach <= 10.0f) return 1.78f + 0.06f * ((mach - 3.00f) / 7.00f);
            return 1.84f;
        }

        private void EvaluateAeroForces(
            float foldDeg,
            Vector3 nVel,
            double qLiftKpa,
            double qDragKpa,
            float mach,
            float effectiveAreaM2,
            float liveScale,
            out Vector3 liftVec,
            out Vector3 dragVec,
            out Vector3 copWorld,
            out float windwardDot)
        {
            Quaternion hingeRot = GetHingeLocalRotation(foldDeg);
            Vector3 windwardLocal = isMirrored ? new Vector3(0f, 0f, -1f) : new Vector3(0f, 0f, 1f);
            Vector3 normalLocal = hingeRot * windwardLocal;
            Vector3 normalWorld = _partTransform.TransformDirection(normalLocal).normalized;

            Vector3 scaledCopLocal = (_hingeLocalPos + hingeRot * _activeBladeCopLocal) * liveScale;
            copWorld = _partTransform.TransformPoint(scaledCopLocal);

            windwardDot = Vector3.Dot(nVel, normalWorld);
            float absDot = Mathf.Abs(windwardDot);
            float signDot = windwardDot >= 0f ? 1f : -1f;
            float strength = Mathf.Clamp(aeroStrength, 0.25f, 3.0f);

            // Strictly monotonic Newtonian + Flat-Plate normal pressure force (kN):
            //   F_n = q_kPa * A_m2 * Cn(Mach) * sin(theta)^p(Mach) * dragMultiplier * aeroStrength
            //   where p blends smoothly from 1.35 (subsonic separated wake) to 2.00 (Modified Newtonian sin^2).
            // Maximum at fold=0 deg (flat into airflow), smooth monotonic decay to 0 at fold=90 deg (feathered)!
            float cn = EvaluateNormalCoeff(mach);
            float pExp = Mathf.Lerp(1.35f, 2.00f, Mathf.Clamp01((mach - 0.80f) / 2.20f));
            float sinPow = absDot > 1e-5f ? Mathf.Pow(absDot, pExp) : 0f;

            // Pressure normal force vector (kN), automatically yielding both Newtonian drag & glide/yaw lift!
            float qEffKpa = (float)(0.5 * (qLiftKpa + qDragKpa));
            float normalMagKN = qEffKpa * effectiveAreaM2 * cn * sinPow * dragMultiplier * strength;
            Vector3 fNormal = -normalWorld * (signDot * normalMagKN);

            // Tangential skin friction & edge drag (kN)
            float skinDragKN = (float)qDragKpa * effectiveAreaM2 * 0.025f * dragMultiplier * strength;
            Vector3 fTotal = fNormal - nVel * skinDragKN;

            // Gentle attached-flow circulation lift at low AoA (<33 deg) & subsonic/transonic speeds only
            // (strictly perpendicular to nVel; fades out completely at belly-flop AoA so monotonicity stays pure!)
            if (absDot > 1e-4f && absDot < 0.55f && mach < 2.0f)
            {
                float subFactor = 1f - Mathf.Clamp01((mach - 0.60f) / 1.40f);
                float aoaFade = 1f - (absDot / 0.55f);
                float attachedKN = (float)qLiftKpa * effectiveAreaM2 * 0.55f * subFactor * aoaFade * absDot * liftMultiplier * strength;
                Vector3 perpDir = Vector3.ProjectOnPlane(-normalWorld * signDot, nVel);
                if (perpDir.sqrMagnitude > 1e-6f)
                    fTotal += perpDir.normalized * attachedKN;
            }

            // Orthogonal decomposition into Drag (along -nVel) and Lift (perpendicular to nVel) for telemetry & F12 arrows
            float dragProj = Vector3.Dot(fTotal, -nVel);
            dragVec = (!float.IsNaN(dragProj) && dragProj > 0f) ? (-nVel * dragProj) : Vector3.zero;
            liftVec = fTotal - dragVec;
            if (float.IsNaN(liftVec.x) || float.IsNaN(liftVec.y) || float.IsNaN(liftVec.z))
                liftVec = Vector3.zero;
        }

        public void OnCenterOfLiftQuery(CenterOfLiftQuery qry)
        {
            if (part == null || part.ShieldedFromAirstream || !_initialized)
            {
                return;
            }

            EnsureStaticAeroCurves();
            double speedOfSound = (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody != null)
                ? FlightGlobals.ActiveVessel.mainBody.GetSpeedOfSound(qry.refStaticPressure, qry.refAirDensity)
                : FlightGlobals.GetHomeBody().GetSpeedOfSound(qry.refStaticPressure, qry.refAirDensity);

            float velMag = qry.refVector.magnitude;
            if (velMag < 1e-4f || speedOfSound <= 0.0)
            {
                return;
            }

            float mach = (float)(velMag / speedOfSound);
            double qKpa = 0.5 * qry.refAirDensity * (double)(velMag * velMag) * 0.001;
            float liveScale = GetLiveLinearScale();
            float effectiveAreaM2 = _activeFlapArea * liveScale * liveScale;
            float queryAngle = HighLogic.LoadedSceneIsEditor
                ? Mathf.Clamp(editorPreviewFold, minFoldAngle, maxFoldAngle)
                : currentFoldAngle;

            EvaluateAeroForces(
                queryAngle, qry.refVector / velMag, qKpa, qKpa, mach, effectiveAreaM2, liveScale,
                out Vector3 liftVec, out _, out Vector3 copWorld, out float dot);

            qry.pos = copWorld;
            if (Mathf.Abs(dot) < 0.001f || liftVec.sqrMagnitude < 1e-8f)
            {
                qry.dir = Vector3.zero;
                qry.lift = 1e-5f;
                return;
            }

            qry.lift = liftVec.magnitude;
            qry.dir = liftVec / qry.lift;
        }

        // =========================================================================
        // Model Discovery, Symmetry Auto-Mirroring & Hinge Rotation
        // =========================================================================

        private void InitializeModelCache()
        {
            if (part == null)
            {
                return;
            }

            _partTransform = part.partTransform;
            _modelRoot = part.FindModelTransform("model") ?? _partTransform.Find("model") ?? _partTransform;

            // Capture prefab model scale so live TweakScale ratio = currentModelScale / prefabModelScale
            if (part.partInfo != null && part.partInfo.partPrefab != null)
            {
                Transform prefabModel = part.partInfo.partPrefab.FindModelTransform("model")
                    ?? part.partInfo.partPrefab.partTransform.Find("model");
                if (prefabModel != null && prefabModel.localScale.x > 1e-4f)
                {
                    _prefabModelScale = prefabModel.localScale.x;
                }
            }

            _hingePivot = part.FindModelTransform(hingeTransformName);
            _fairingRoot = part.FindModelTransform(fairingTransformName);

            if (_hingePivot != null)
            {
                _hingeNeutralRot = Quaternion.identity;
                // Compute hinge position in unscaled part-local space
                Vector3 pivotLocalInPart = _partTransform.InverseTransformPoint(_hingePivot.position);
                float ls = GetLiveLinearScale();
                _hingeLocalPos = ls > 1e-4f ? (pivotLocalInPart / ls) : pivotLocalInPart;
            }
            else
            {
                _hingeLocalPos = new Vector3(-0.18f, 0f, 0f);
            }

            _meshSlots.Clear();
            _colliderSlots.Clear();
            _renderers.Clear();

            var prefabMeshes = new Dictionary<string, Mesh>(16, StringComparer.Ordinal);
            var prefabColliderCenters = new Dictionary<string, Vector3>(16, StringComparer.Ordinal);
            BuildPrefabLookup(prefabMeshes, prefabColliderCenters);

            CollectVisualsAndColliders(_fairingRoot, fairingTransformName, prefabMeshes, prefabColliderCenters);
            CollectVisualsAndColliders(_hingePivot, hingeTransformName, prefabMeshes, prefabColliderCenters);
            BuildShapeSlots();

            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            _initialized = true;
        }

        private void BuildPrefabLookup(
            Dictionary<string, Mesh> prefabMeshes,
            Dictionary<string, Vector3> prefabColliderCenters)
        {
            if (part == null || part.partInfo == null || part.partInfo.partPrefab == null)
            {
                return;
            }

            Part prefab = part.partInfo.partPrefab;
            CollectPrefabSubtree(prefab.FindModelTransform(fairingTransformName), fairingTransformName, prefabMeshes, prefabColliderCenters);
            CollectPrefabSubtree(prefab.FindModelTransform(hingeTransformName), hingeTransformName, prefabMeshes, prefabColliderCenters);
        }

        private static void CollectPrefabSubtree(
            Transform root,
            string rootKey,
            Dictionary<string, Mesh> prefabMeshes,
            Dictionary<string, Vector3> prefabColliderCenters)
        {
            if (root == null)
            {
                return;
            }

            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(includeInactive: true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf != null && mf.sharedMesh != null)
                {
                    prefabMeshes[GetRelativePathKey(root, mf.transform, rootKey)] = mf.sharedMesh;
                }
            }

            BoxCollider[] cols = root.GetComponentsInChildren<BoxCollider>(includeInactive: true);
            for (int i = 0; i < cols.Length; i++)
            {
                BoxCollider bc = cols[i];
                if (bc != null)
                {
                    prefabColliderCenters[GetRelativePathKey(root, bc.transform, rootKey)] = bc.center;
                }
            }
        }

        private static string GetRelativePathKey(Transform root, Transform target, string rootKey)
        {
            if (target == null || target == root)
            {
                return rootKey;
            }

            string path = target.name;
            Transform cur = target.parent;
            while (cur != null && cur != root)
            {
                path = cur.name + "/" + path;
                cur = cur.parent;
            }
            return rootKey + "/" + path;
        }

        private void BuildShapeSlots()
        {
            _shapeSlots.Clear();
            _activeShapeIndex = -1;
            _activeFlapArea = flapArea;
            _activeBladeCopLocal = bladeCopLocal;

            if (_hingePivot == null)
            {
                return;
            }

            // Calibrated 5.0m reference planform areas (scales by basePartScale^2: 9.0m RSS = ~16.2 m^2 Fwd / ~31.1 m^2 Aft)
            float s = basePartScale > 1e-4f ? basePartScale : 1f;
            float s2 = s * s;

            if (isForwardFlap)
            {
                RegisterShapeSlot("Blade_Block1",     5.00f * s2, new Vector3(-0.66f * s, -0.10f * s, 0f));
                RegisterShapeSlot("Blade_Block2",     3.85f * s2, new Vector3(-0.54f * s, -0.08f * s, 0f));
                RegisterShapeSlot("Blade_Shuttle",    4.50f * s2, new Vector3(-0.62f * s, -0.12f * s, 0f));
                RegisterShapeSlot("Blade_Heavy",      6.40f * s2, new Vector3(-0.82f * s, -0.05f * s, 0f));
                RegisterShapeSlot("Blade_WideCanard", 4.25f * s2, new Vector3(-1.05f * s, -0.10f * s, 0f));
                RegisterShapeSlot("Blade_Rect",       4.70f * s2, new Vector3(-0.77f * s,  0.00f,     0f));
                RegisterShapeSlot("Blade_Trapezoid",  4.50f * s2, new Vector3(-0.71f * s,  0.00f,     0f));
            }
            else
            {
                RegisterShapeSlot("Blade_Block1",     9.60f * s2, new Vector3(-1.02f * s, -0.15f * s, 0f));
                RegisterShapeSlot("Blade_Block2",     8.40f * s2, new Vector3(-0.92f * s, -0.14f * s, 0f));
                RegisterShapeSlot("Blade_Shuttle",   10.40f * s2, new Vector3(-1.08f * s, -0.18f * s, 0f));
                RegisterShapeSlot("Blade_Heavy",     12.60f * s2, new Vector3(-1.26f * s, -0.08f * s, 0f));
                RegisterShapeSlot("Blade_Rect",      10.05f * s2, new Vector3(-1.11f * s,  0.00f,     0f));
                RegisterShapeSlot("Blade_Trapezoid",  9.45f * s2, new Vector3(-1.03f * s,  0.00f,     0f));
            }
        }

        private void RegisterShapeSlot(string bladeName, float area, Vector3 copLocal)
        {
            Transform t = _hingePivot.Find(bladeName);
            if (t != null)
            {
                _shapeSlots.Add(new ShapeSlot
                {
                    BladeObject = t.gameObject,
                    FlapArea = area,
                    BladeCopLocal = copLocal
                });
            }
        }

        private void SyncActiveShapeSpec()
        {
            for (int i = 0; i < _shapeSlots.Count; i++)
            {
                GameObject go = _shapeSlots[i].BladeObject;
                if (go != null && go.activeSelf)
                {
                    if (_activeShapeIndex != i)
                    {
                        _activeShapeIndex = i;
                        _activeFlapArea = _shapeSlots[i].FlapArea;
                        _activeBladeCopLocal = _shapeSlots[i].BladeCopLocal;
                    }
                    return;
                }
            }
            _activeFlapArea = flapArea;
            _activeBladeCopLocal = bladeCopLocal;
        }

        private void CollectVisualsAndColliders(
            Transform root,
            string rootKey,
            Dictionary<string, Mesh> prefabMeshes,
            Dictionary<string, Vector3> prefabColliderCenters)
        {
            if (root == null)
            {
                return;
            }

            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(includeInactive: true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf != null && mf.sharedMesh != null)
                {
                    string key = GetRelativePathKey(root, mf.transform, rootKey);
                    if (!prefabMeshes.TryGetValue(key, out Mesh origMesh) || origMesh == null)
                    {
                        origMesh = StarshipFlapMirrorCache.UnwrapOriginal(mf.sharedMesh);
                    }
                    _meshSlots.Add(new MeshSlot { Filter = mf, OriginalMesh = origMesh });
                }
            }

            BoxCollider[] cols = root.GetComponentsInChildren<BoxCollider>(includeInactive: true);
            for (int i = 0; i < cols.Length; i++)
            {
                BoxCollider bc = cols[i];
                if (bc != null)
                {
                    string key = GetRelativePathKey(root, bc.transform, rootKey);
                    Vector3 origCenter = prefabColliderCenters.TryGetValue(key, out Vector3 pc) ? pc : bc.center;
                    _colliderSlots.Add(new ColliderSlot { Collider = bc, OriginalCenter = origCenter });
                }
            }

            Renderer[] rends = root.GetComponentsInChildren<Renderer>(includeInactive: true);
            for (int i = 0; i < rends.Length; i++)
            {
                if (rends[i] != null)
                {
                    _renderers.Add(rends[i]);
                }
            }
        }

        private void ApplyMeshAndColliderMirror(bool mirrored)
        {
            for (int i = 0; i < _meshSlots.Count; i++)
            {
                MeshSlot slot = _meshSlots[i];
                if (slot.Filter == null || slot.OriginalMesh == null) continue;
                Mesh targetMesh = mirrored
                    ? StarshipFlapMirrorCache.GetOrCreateMirroredZ(slot.OriginalMesh)
                    : slot.OriginalMesh;
                if (slot.Filter.sharedMesh != targetMesh)
                {
                    slot.Filter.sharedMesh = targetMesh;
                }
            }

            for (int i = 0; i < _colliderSlots.Count; i++)
            {
                ColliderSlot slot = _colliderSlots[i];
                if (slot.Collider == null) continue;
                Vector3 c = slot.OriginalCenter;
                Vector3 targetCenter = mirrored ? new Vector3(c.x, c.y, -c.z) : c;
                if (slot.Collider.center != targetCenter)
                {
                    slot.Collider.center = targetCenter;
                }
            }
        }

        private void UpdateMirrorState(bool forceApply)
        {
            bool desiredMirror = isMirrored;

            if (HighLogic.LoadedSceneIsEditor)
            {
                if (mirrorMode == MirrorModeStandard)
                {
                    desiredMirror = false;
                }
                else if (mirrorMode == MirrorModeMirrored)
                {
                    desiredMirror = true;
                }
                else
                {
                    desiredMirror = ComputeAutoMirrorInEditor();
                }
                isMirrored = desiredMirror;
            }
            else
            {
                // Flight always honors the persisted editor orientation regardless of orbital attitude.
                desiredMirror = isMirrored;
            }

            UpdateOrientationStatusUi(desiredMirror);

            if (!forceApply && _mirrorAppliedOnce && _appliedMirrorState == desiredMirror)
            {
                return;
            }

            ApplyMeshAndColliderMirror(desiredMirror);

            _appliedMirrorState = desiredMirror;
            _mirrorAppliedOnce = true;
            _lastAppliedFoldAngle = float.NaN;
            ApplyHingeRotation(currentFoldAngle, force: true);
        }

        private bool ComputeAutoMirrorInEditor()
        {
            // Reference belly direction:
            // - SPH: world down (-Vector3.up) is always the spaceplane ventral belly.
            // - VAB: root part's +Z gives a unified belly plane perpendicular to the X mirror plane
            //   (with a +X fallback only for Radial symmetry mounted on front/back faces).
            Vector3 bellyRef;
            if (EditorDriver.editorFacility == EditorFacility.SPH)
            {
                bellyRef = -Vector3.up;
            }
            else
            {
                Part root = (part != null && part.localRoot != null && part.localRoot != part)
                    ? part.localRoot
                    : EditorLogic.RootPart;
                if (root != null && root.transform != null)
                {
                    Transform rootT = root.transform;
                    bellyRef = rootT.forward;
                    bool isMirrorSym = (part != null && part.symMethod == SymmetryMethod.Mirror)
                        || (EditorLogic.fetch != null && EditorLogic.fetch.symmetryMethod == SymmetryMethod.Mirror);
                    if (!isMirrorSym && Mathf.Abs(Vector3.Dot(_partTransform.forward, bellyRef)) < 0.25f)
                    {
                        bellyRef = rootT.right;
                    }
                }
                else
                {
                    bellyRef = Vector3.forward;
                }
            }

            if (bellyInvert)
            {
                bellyRef = -bellyRef;
            }

            return Vector3.Dot(_partTransform.forward, bellyRef) < -0.05f;
        }

        private void UpdateOrientationStatusUi(bool mirrored)
        {
            if (!HighLogic.LoadedSceneIsEditor)
            {
                return;
            }

            if (mirrorMode == MirrorModeAuto)
            {
                orientationStatus = mirrored ? "Auto (Mirrored)" : "Auto (Standard)";
            }
            else if (mirrorMode == MirrorModeStandard)
            {
                orientationStatus = "Manual (Standard)";
            }
            else
            {
                orientationStatus = "Manual (Mirrored)";
            }
        }

        private Quaternion GetHingeLocalRotation(float foldDeg)
        {
            // Unity Left-Handed: -deg around +Y swings -X blade toward -Z (authored leeward).
            // When Z-mirrored, +deg around +Y swings -X blade toward +Z (mirrored leeward).
            float signedAngle = isMirrored ? foldDeg : -foldDeg;
            return _hingeNeutralRot * Quaternion.AngleAxis(signedAngle, Vector3.up);
        }

        private void ApplyHingeRotation(float foldDeg, bool force)
        {
            if (_hingePivot == null)
            {
                return;
            }
            if (!force && !float.IsNaN(_lastAppliedFoldAngle) && Mathf.Abs(foldDeg - _lastAppliedFoldAngle) < 1e-4f)
            {
                return;
            }

            _hingePivot.localRotation = GetHingeLocalRotation(foldDeg);
            _lastAppliedFoldAngle = foldDeg;
        }

        private Vector3 GetBladeCopWorld(float foldDeg, float liveScale)
        {
            Quaternion q = GetHingeLocalRotation(foldDeg);
            return _partTransform.TransformPoint((_hingeLocalPos + q * _activeBladeCopLocal) * liveScale);
        }

        private Vector3 GetWindwardWorld()
        {
            Vector3 wLocal = isMirrored ? new Vector3(0f, 0f, -1f) : new Vector3(0f, 0f, 1f);
            return _partTransform.TransformDirection(wLocal).normalized;
        }

        private float GetLiveLinearScale()
        {
            if (_modelRoot == null || _prefabModelScale <= 1e-4f)
            {
                return 1f;
            }
            float cur = Mathf.Abs(_modelRoot.localScale.x);
            return cur > 1e-4f ? (cur / _prefabModelScale) : 1f;
        }

        private float GetStaticTargetAngleForMode()
        {
            switch (flightMode)
            {
                case ModeAscent: return Mathf.Clamp(ascentFoldAngle, minFoldAngle, maxFoldAngle);
                case ModeFolded: return maxFoldAngle;
                case ModeManual: return Mathf.Clamp(manualFoldAngle, minFoldAngle, maxFoldAngle);
                default: return Mathf.Clamp(skydiverTrim, minFoldAngle, maxFoldAngle);
            }
        }

        // =========================================================================
        // Thermal Protection (B9PartSwitch DATA) & GPU Blackbody Glow
        // =========================================================================

        private void ApplyThermalSpecs(float windwardDot)
        {
            if (part == null)
            {
                return;
            }

            part.emissiveConstant = tpsEmissiveConstant;
            part.skinInternalConductionMult = tpsSkinInternalConductionMult;
            part.skinThermalMassModifier = tpsSkinThermalMassModifier;
            part.maxTemp = tpsMaxTemp;

            if (tpsProtected && windwardDot < -0.50f)
            {
                // Flying completely leeward-first into hypersonic plasma smoothly lowers skin limit
                // toward bare stainless/cladding tolerance.
                float t = Mathf.Clamp01((-windwardDot - 0.50f) / 0.50f);
                part.skinMaxTemp = tpsSkinMaxTemp + (tpsLeewardSkinMaxTemp - tpsSkinMaxTemp) * t;
            }
            else
            {
                part.skinMaxTemp = tpsSkinMaxTemp;
            }
        }

        private void UpdateThermalGlow()
        {
            double skinT = part.skinTemperature;
            float glowLevel = skinT > GlowStartTemp
                ? Mathf.Clamp01((float)((skinT - GlowStartTemp) / (GlowMaxTemp - GlowStartTemp)))
                : 0f;

            if (Mathf.Abs(glowLevel - _lastAppliedGlowLevel) < 0.005f)
            {
                return;
            }

            _lastAppliedGlowLevel = glowLevel;
            Color emissive;
            if (glowLevel <= 0f)
            {
                emissive = Color.black;
            }
            else
            {
                // Physical blackbody ramp: deep cherry red -> crimson -> glowing orange -> white-hot amber
                float r = Mathf.Clamp01(glowLevel * 2.1f);
                float g = Mathf.Clamp01((glowLevel - 0.28f) * 1.45f);
                float b = Mathf.Clamp01((glowLevel - 0.68f) * 1.60f);
                float intensity = glowLevel * glowLevel * 2.4f;
                emissive = new Color(r * intensity, g * intensity, b * intensity, 1f);
            }

            _mpb.SetColor(EmissiveColorPropId, emissive);
            for (int i = 0; i < _renderers.Count; i++)
            {
                Renderer r = _renderers[i];
                if (r != null && r.gameObject.activeInHierarchy)
                {
                    r.SetPropertyBlock(_mpb);
                }
            }
        }

        // =========================================================================
        // Stock F12 Aero Force Arrows & VAB Part Info
        // =========================================================================

        private void UpdateAeroArrows()
        {
            if (PhysicsGlobals.AeroForceDisplay)
            {
                Vector3 copLocal = _partTransform.InverseTransformPoint(_lastCopWorld);
                float liftLen = _lastLiftForce.magnitude * PhysicsGlobals.AeroForceDisplayScale;
                if (_liftArrow == null)
                {
                    _liftArrow = ArrowPointer.Create(_partTransform, copLocal, _lastLiftForce, liftLen, Color.yellow, worldSpace: true);
                }
                else
                {
                    _liftArrow.Offset = copLocal;
                    _liftArrow.Direction = _lastLiftForce;
                    _liftArrow.Length = liftLen;
                }

                float dragLen = _lastDragForce.magnitude * PhysicsGlobals.AeroForceDisplayScale;
                if (_dragArrow == null)
                {
                    _dragArrow = ArrowPointer.Create(_partTransform, copLocal, _lastDragForce, dragLen, Color.red, worldSpace: true);
                }
                else
                {
                    _dragArrow.Offset = copLocal;
                    _dragArrow.Direction = _lastDragForce;
                    _dragArrow.Length = dragLen;
                }
            }
            else if (_liftArrow != null || _dragArrow != null)
            {
                DestroyAeroArrows();
            }
        }

        private void DestroyAeroArrows()
        {
            if (_liftArrow != null)
            {
                Destroy(_liftArrow.gameObject);
                _liftArrow = null;
            }
            if (_dragArrow != null)
            {
                Destroy(_dragArrow.gameObject);
                _dragArrow = null;
            }
        }

        private static void EnsureStaticAeroCurves()
        {
            if (s_curvesLoaded)
            {
                return;
            }

            PhysicsGlobals.LiftingSurfaceCurve curve = PhysicsGlobals.GetLiftingSurfaceCurve("Default");
            if (curve != null)
            {
                s_liftCurve = curve.liftCurve;
                s_liftMachCurve = curve.liftMachCurve;
                s_dragCurve = curve.dragCurve;
                s_dragMachCurve = curve.dragMachCurve;
                s_curvesLoaded = true;
            }
            else
            {
                // Fallback flat-plate curves if queried outside Flight/Editor init
                s_liftCurve = new FloatCurve();
                s_liftCurve.Add(0f, 0f);
                s_liftCurve.Add(0.5f, 1.0f);
                s_liftCurve.Add(1f, 0f);
                s_liftMachCurve = new FloatCurve();
                s_liftMachCurve.Add(0f, 1f);
                s_dragCurve = new FloatCurve();
                s_dragCurve.Add(0f, 0.02f);
                s_dragCurve.Add(1f, 1.45f);
                s_dragMachCurve = new FloatCurve();
                s_dragMachCurve.Add(0f, 1f);
            }
        }

        public override string GetModuleDisplayName()
        {
            return Localizer.Format("#LOC_StarshipFlaps_module_title");
        }

        public override string GetInfo()
        {
            return Localizer.Format(
                "#LOC_StarshipFlaps_module_info",
                flapArea.ToString("F2"),
                minFoldAngle.ToString("F0"),
                maxFoldAngle.ToString("F0"),
                actuatorSpeed.ToString("F0"),
                actuatorEcRate.ToString("F2"));
        }
    }
}
