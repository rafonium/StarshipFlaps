using System;
using System.Collections.Generic;
using KSP.Localization;
using UnityEngine;

namespace StarshipFlaps
{
    /// <summary>
    /// Dual-axis Starship/OPT/Shuttle hybrid hinged wing + integrated trailing-edge elevon module.
    ///
    /// Engineering highlights:
    /// - Axis 1 (HingePivot, local +Y): folds the entire large wing 0..88 deg leeward for Ascent stowage,
    ///   SpaceShipTwo-style Feather braking, or full 4-flap Starship Skydiver belly-flop reentry.
    /// - Axis 2 (ElevonPivot_*, local +X): deflects the recessed trailing-edge elevon -35..+35 deg
    ///   riding inside the folded wing frame with exact 3D kinematics and zero clipping.
    /// - Hybrid Aerodynamic Regime: smooth C1 blend between high-L/D attached airfoil physics (subsonic/
    ///   transonic/supersonic runway glide) and monotonic Modified Newtonian flat-plate physics (high-AoA
    ///   belly-flop & hypersonic reentry). Evaluates Main Wing and Elevon as two independent 3D panels.
    /// - Dual-Axis 3D Physics-Jacobian Mixer + live ITorqueProvider + ILiftProvider: works natively with
    ///   Manual WASD, Stock SAS, MechJeb2 Smart A.S.S., StarshipFlapGnc, FAR/FARRedux, TweakScale, and KAL-1000.
    /// - Positive-winding Z-mirror symmetry via StarshipFlapMirrorCache across Fairing, Blade, and Elevon.
    /// - Zero per-frame heap allocations (0 B/frame GC) in FixedUpdate / LateUpdate / GetPotentialTorque.
    /// </summary>
    public class ModuleStarshipWingFlap : PartModule, ITorqueProvider, ILiftProvider
    {
        public const int ModeAscent = 0;
        public const int ModeGlide = 1;
        public const int ModeFeather = 2;
        public const int ModeSkydiver = 3;
        public const int ModeFlip = 4;
        public const int ModeFolded = 5;
        public const int ModeManual = 6;

        private const int ElevonSkyLocked = 0;
        private const int ElevonSkyAssist = 1;
        private const int ElevonSkyFull = 2;

        private const int MirrorModeAuto = 0;
        private const int MirrorModeStandard = 1;
        private const int MirrorModeMirrored = 2;

        private const float TorqueConservationFactor = 0.85f;
        private const float GlowStartTemp = 750f;
        private const float GlowMaxTemp = 3100f;

        private static readonly int EmissiveColorPropId = Shader.PropertyToID("_EmissiveColor");

        // =========================================================================
        // Config / B9PartSwitch-driven physical specs
        // =========================================================================

        [KSPField]
        public string hingeTransformName = "HingePivot";

        [KSPField]
        public string fairingTransformName = "HingeFairing";

        [KSPField]
        public bool isForwardFlap = false;

        [KSPField]
        public float basePartScale = 1.0f;

        [KSPField]
        public float flapArea = 16.15f;

        [KSPField]
        public float dragMultiplier = 1.10f;

        [KSPField]
        public float liftMultiplier = 1.00f;

        [KSPField]
        public float minFoldAngle = 0f;

        [KSPField]
        public float maxFoldAngle = 88f;

        [KSPField]
        public float maxElevonAngle = 35f;

        [KSPField]
        public float actuatorSpeed = 42f;

        [KSPField]
        public float elevonSpeed = 120f;

        [KSPField]
        public float actuatorEcRate = 1.10f;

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
            options = new[] { "Ascent", "Glide", "Feather", "Skydiver", "Flip", "Folded", "Manual" })]
        public int flightMode = ModeGlide;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_ascentFold", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0f, maxValue = 88f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float ascentFoldAngle = 0f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_glideFold", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0f, maxValue = 25f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float glideFoldAngle = 0f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_featherFold", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 20f, maxValue = 88f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float featherFoldAngle = 65f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_trim", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 5f, maxValue = 80f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float skydiverTrim = 40f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_authority", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0f, maxValue = 45f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float controlAuthority = 40f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_elevonAuth", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0f, maxValue = 35f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float elevonAuthority = 28f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_skyElevon", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_ChooseOption(scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All,
            options = new[] { "Locked (0°)", "Trim Assist", "Full Hybrid" })]
        public int skydiverElevonMode = ElevonSkyLocked;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_deployElevon", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Deployed", disabledText = "Retracted", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool deployElevon = false;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_deployAngle", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = -30f, maxValue = 30f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float deployElevonAngle = -16f;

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
        public float manualFoldAngle = 0f;

        [KSPAxisField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_manualElevon", guiFormat = "F0", guiUnits = "\u00B0",
            minValue = -35f, maxValue = 35f, incrementalSpeed = 55f, axisMode = KSPAxisMode.Incremental, groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = -35f, maxValue = 35f, stepIncrement = 1f, scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public float manualElevonAngle = 0f;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_pitch", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool enablePitch = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_roll", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool enableRoll = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_yaw", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool enableYaw = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_evPitch", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool elevonPitch = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_evRoll", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool elevonRoll = true;

        [KSPField(isPersistant = true, guiActive = true, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_evYaw", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_Toggle(enabledText = "Active", disabledText = "Inactive", scene = UI_Scene.All, affectSymCounterparts = UI_Scene.All)]
        public bool elevonYaw = false;

        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_previewFold", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = 0f, maxValue = 88f, stepIncrement = 1f, scene = UI_Scene.Editor, affectSymCounterparts = UI_Scene.Editor)]
        public float editorPreviewFold = 0f;

        [KSPField(isPersistant = true, guiActive = false, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_previewElevon", guiFormat = "F0", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        [UI_FloatRange(minValue = -35f, maxValue = 35f, stepIncrement = 1f, scene = UI_Scene.Editor, affectSymCounterparts = UI_Scene.Editor)]
        public float editorPreviewElevon = 0f;

        [KSPField(isPersistant = true)]
        public int mirrorMode = MirrorModeAuto;

        [KSPField(isPersistant = true)]
        public bool bellyInvert = false;

        [KSPField(isPersistant = true)]
        public bool isMirrored = false;

        [KSPField(guiActive = false, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_paw_orientation", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public string orientationStatus = "Auto (Standard)";

        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "#LOC_StarshipFlaps_paw_angle", guiFormat = "F1", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public float currentFoldAngle = 0f;

        [KSPField(guiActive = true, guiActiveEditor = false, guiName = "#LOC_StarshipFlaps_paw_elevonAngle", guiFormat = "F1", guiUnits = "\u00B0", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public float currentElevonAngle = 0f;

        [KSPField(guiFormat = "F2", guiActive = false, guiName = "#autoLOC_6001708", guiUnits = "#autoLOC_7001408")]
        public float liftScalar;

        [KSPField(guiFormat = "F2", guiActive = false, guiName = "#autoLOC_6001711", guiUnits = "#autoLOC_7001408")]
        public float dragScalar;

        // =========================================================================
        // Runtime Cached References (Zero-GC hot paths)
        // =========================================================================

        private struct WingShapeSlot
        {
            public GameObject BladeObject;
            public Transform ElevonPivot;
            public Quaternion ElevonNeutralRot;
            public float WingArea;
            public float ElevonArea;
            public float AspectRatio;
            public Vector3 WingCopLocal;
            public Vector3 ElevonPivotRelHinge;
            public Vector3 ElevonCopInPivot;
        }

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

        private readonly List<WingShapeSlot> _shapeSlots = new List<WingShapeSlot>(6);
        private readonly List<MeshSlot> _meshSlots = new List<MeshSlot>(16);
        private readonly List<ColliderSlot> _colliderSlots = new List<ColliderSlot>(16);
        private readonly List<Renderer> _renderers = new List<Renderer>(16);

        private int _activeShapeIndex = -1;
        private Transform _activeElevonPivot;
        private Quaternion _activeElevonNeutralRot = Quaternion.identity;
        private float _activeWingArea = 12.70f;
        private float _activeElevonArea = 3.45f;
        private float _activeAspectRatio = 2.8f;
        private Vector3 _activeWingCopLocal = new Vector3(-1.35f, -0.76f, 0f);
        private Vector3 _activeElevonPivotRelHinge = new Vector3(-1.99f, -2.345f, 0f);
        private Vector3 _activeElevonCopInPivot = new Vector3(0f, -0.44f, 0f);

        private Transform _partTransform;
        private Transform _modelRoot;
        private Transform _hingePivot;
        private Transform _fairingRoot;
        private Vector3 _hingeLocalPos;
        private float _prefabModelScale = 1f;

        private bool _initialized;
        private bool _mirrorAppliedOnce;
        private bool _appliedMirrorState;
        private float _lastAppliedFoldAngle = float.NaN;
        private float _lastAppliedElevonAngle = float.NaN;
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

            PartResourceDefinition ecDef = PartResourceLibrary.Instance != null
                ? PartResourceLibrary.Instance.GetDefinition("ElectricCharge")
                : null;
            _ecResourceId = ecDef != null ? ecDef.id : -1;

            if (_liftField != null) _liftField.guiUnits = Localizer.Format(_liftField.guiUnits);
            if (_dragField != null) _dragField.guiUnits = Localizer.Format(_dragField.guiUnits);

            InitializeModelCache();
            SyncActiveShapeSpec();
            UpdateMirrorState(forceApply: true);
            ApplyThermalSpecs(1f);

            if (HighLogic.LoadedSceneIsEditor)
            {
                currentFoldAngle = Mathf.Clamp(editorPreviewFold, minFoldAngle, maxFoldAngle);
                currentElevonAngle = Mathf.Clamp(editorPreviewElevon, -maxElevonAngle, maxElevonAngle);
                ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: true);
                GameEvents.onEditorShipModified.Add(OnEditorShipModified);
            }
            else if (HighLogic.LoadedSceneIsFlight)
            {
                currentFoldAngle = GetStaticFoldTargetForMode();
                currentElevonAngle = GetStaticElevonTargetForMode();
                ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: true);
            }
        }

        public override void OnStartFinished(StartState state)
        {
            base.OnStartFinished(state);
            if (!_initialized) InitializeModelCache();
            SyncActiveShapeSpec();
            UpdateMirrorState(forceApply: true);
            ApplyThermalSpecs(1f);
        }

        public override void OnWillBeCopied(bool asSymCounterpart)
        {
            base.OnWillBeCopied(asSymCounterpart);
            if (!_initialized) return;

            if (_mirrorAppliedOnce && _appliedMirrorState)
            {
                ApplyMeshAndColliderMirror(false);
            }
            if (_hingePivot != null) _hingePivot.localRotation = Quaternion.identity;
            for (int i = 0; i < _shapeSlots.Count; i++)
            {
                if (_shapeSlots[i].ElevonPivot != null)
                {
                    _shapeSlots[i].ElevonPivot.localRotation = _shapeSlots[i].ElevonNeutralRot;
                }
            }
        }

        public override void OnWasCopied(PartModule copyPartModule, bool asSymCounterpart)
        {
            base.OnWasCopied(copyPartModule, asSymCounterpart);
            if (_initialized)
            {
                if (_mirrorAppliedOnce) ApplyMeshAndColliderMirror(_appliedMirrorState);
                ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: true);
            }

            if (asSymCounterpart && part != null && part.symMethod == SymmetryMethod.Mirror
                && copyPartModule is ModuleStarshipWingFlap copyWing)
            {
                if (mirrorMode == MirrorModeStandard) copyWing.mirrorMode = MirrorModeMirrored;
                else if (mirrorMode == MirrorModeMirrored) copyWing.mirrorMode = MirrorModeStandard;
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

        [KSPEvent(guiActive = false, guiActiveEditor = false, active = true)]
        public void ModuleDataChanged(BaseEventDetails details)
        {
            if (!_initialized) InitializeModelCache();
            SyncActiveShapeSpec();
            UpdateMirrorState(forceApply: true);
            ApplyThermalSpecs(1f);
            _lastAppliedGlowLevel = -1f;
            if (HighLogic.LoadedSceneIsEditor)
            {
                ApplyJointRotations(
                    Mathf.Clamp(editorPreviewFold, minFoldAngle, maxFoldAngle),
                    Mathf.Clamp(editorPreviewElevon, -maxElevonAngle, maxElevonAngle),
                    force: true);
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
            ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: true);
        }

        [KSPEvent(guiActive = false, guiActiveEditor = true, guiName = "#LOC_StarshipFlaps_evt_swapBelly", groupName = "StarshipFlaps", groupDisplayName = "#LOC_StarshipFlaps_ui_group")]
        public void SwapBellyDirectionEvent()
        {
            bool nextInvert = !bellyInvert;
            bellyInvert = nextInvert;
            UpdateMirrorState(forceApply: true);
            ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: true);

            if (part != null && part.symmetryCounterparts != null)
            {
                for (int i = 0; i < part.symmetryCounterparts.Count; i++)
                {
                    Part sym = part.symmetryCounterparts[i];
                    if (sym == null) continue;
                    ModuleStarshipWingFlap other = sym.FindModuleImplementing<ModuleStarshipWingFlap>();
                    if (other != null)
                    {
                        other.bellyInvert = nextInvert;
                        other.UpdateMirrorState(forceApply: true);
                        other.ApplyJointRotations(other.currentFoldAngle, other.currentElevonAngle, force: true);
                    }
                }
            }
        }

        [KSPAction("#LOC_StarshipFlaps_act_ascent")]
        public void SetModeAscentAction(KSPActionParam param) => flightMode = ModeAscent;

        [KSPAction("#LOC_StarshipFlaps_act_glide")]
        public void SetModeGlideAction(KSPActionParam param) => flightMode = ModeGlide;

        [KSPAction("#LOC_StarshipFlaps_act_feather")]
        public void SetModeFeatherAction(KSPActionParam param) => flightMode = ModeFeather;

        [KSPAction("#LOC_StarshipFlaps_act_skydiver")]
        public void SetModeSkydiverAction(KSPActionParam param) => flightMode = ModeSkydiver;

        [KSPAction("#LOC_StarshipFlaps_act_flip")]
        public void SetModeFlipAction(KSPActionParam param) => flightMode = ModeFlip;

        [KSPAction("#LOC_StarshipFlaps_act_folded")]
        public void SetModeFoldedAction(KSPActionParam param) => flightMode = ModeFolded;

        [KSPAction("#LOC_StarshipFlaps_act_cycle")]
        public void CycleModeAction(KSPActionParam param) => flightMode = (flightMode + 1) % 7;

        [KSPAction("#LOC_StarshipFlaps_act_deployElevon")]
        public void ToggleDeployElevonAction(KSPActionParam param) => deployElevon = !deployElevon;

        // =========================================================================
        // Editor Live Preview & Mirror Tracking
        // =========================================================================

        public void LateUpdate()
        {
            if (!HighLogic.LoadedSceneIsEditor || !_initialized) return;

            SyncActiveShapeSpec();
            if (mirrorMode == MirrorModeAuto)
            {
                UpdateMirrorState(forceApply: false);
            }

            float targetFold = Mathf.Clamp(editorPreviewFold, minFoldAngle, maxFoldAngle);
            float targetElev = Mathf.Clamp(editorPreviewElevon, -maxElevonAngle, maxElevonAngle);
            bool changed = false;
            if (Mathf.Abs(targetFold - currentFoldAngle) > 0.01f)
            {
                currentFoldAngle = Mathf.MoveTowards(currentFoldAngle, targetFold, 160f * Time.deltaTime);
                changed = true;
            }
            if (Mathf.Abs(targetElev - currentElevonAngle) > 0.01f)
            {
                currentElevonAngle = Mathf.MoveTowards(currentElevonAngle, targetElev, 180f * Time.deltaTime);
                changed = true;
            }
            if (changed)
            {
                ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: false);
            }
        }

        // =========================================================================
        // Flight Physics Loop (Zero-GC FixedUpdate)
        // =========================================================================

        public void FixedUpdate()
        {
            if (!HighLogic.LoadedSceneIsFlight || !_initialized || part == null || vessel == null) return;

            if (_liftField != null) _liftField.guiActive = PhysicsGlobals.AeroDataDisplay;
            if (_dragField != null) _dragField.guiActive = PhysicsGlobals.AeroDataDisplay;

            float dt = TimeWarp.fixedDeltaTime;
            float liveScale = GetLiveLinearScale();
            float s2 = liveScale * liveScale;
            float wingAreaM2 = _activeWingArea * s2;
            float elevAreaM2 = _activeElevonArea * s2;

            // 1. Dynamic pressure & local airflow velocity (FAR/FARRedux compatible Q fallback)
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
                    Vector3 copNow = GetWingCopWorld(currentFoldAngle, liveScale);
                    Vector3 pointVel = part.Rigidbody.GetPointVelocity(copNow) + Krakensbane.GetFrameVelocityV3f();
                    float speedSq = pointVel.sqrMagnitude;
                    if (speedSq > 1e-4f)
                    {
                        nVel = pointVel * (1f / Mathf.Sqrt(speedSq));
                        mach = (float)(part.machNumber > 1e-5 ? part.machNumber : vessel.mach);
                        hasAero = true;
                    }
                }
            }

            // 2. Dual-Axis Targets & ITorqueProvider authority
            ComputeTargetsAndPotentialTorque(
                hasAero, nVel, qLiftKpa, qDragKpa, mach, wingAreaM2, elevAreaM2, liveScale,
                out float targetFold, out float targetElevon);

            // 3. EC-aware dual-axis slew
            float foldSpeed = (flightMode == ModeSkydiver || flightMode == ModeFlip)
                ? Mathf.Max(actuatorSpeed, 64f)
                : actuatorSpeed;
            float maxFoldStep = foldSpeed * dt;
            float maxElevStep = Mathf.Max(elevonSpeed, 80f) * dt;
            float dFold = targetFold - currentFoldAngle;
            float dElev = targetElevon - currentElevonAngle;

            if (Mathf.Abs(dFold) > 1e-3f || Mathf.Abs(dElev) > 1e-3f)
            {
                float effScale = 1f;
                if (actuatorEcRate > 0f && _ecResourceId != -1)
                {
                    float fFrac = Mathf.Clamp01(Mathf.Abs(dFold) / Mathf.Max(maxFoldStep, 1e-4f));
                    float eFrac = Mathf.Clamp01(Mathf.Abs(dElev) / Mathf.Max(maxElevStep, 1e-4f)) * 0.25f;
                    double reqEc = actuatorEcRate * s2 * Mathf.Clamp01(fFrac + eFrac) * dt;
                    if (reqEc > 1e-7)
                    {
                        double gotEc = part.RequestResource(_ecResourceId, reqEc, ResourceFlowMode.ALL_VESSEL);
                        if (gotEc < reqEc * 0.9)
                        {
                            effScale = 0.22f + 0.78f * (float)(gotEc / reqEc);
                        }
                    }
                }

                currentFoldAngle = Mathf.MoveTowards(currentFoldAngle, targetFold, maxFoldStep * effScale);
                currentElevonAngle = Mathf.MoveTowards(currentElevonAngle, targetElevon, maxElevStep * effScale);
                ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: false);
            }

            // 4. Evaluate and apply forces independently at Main Wing CoP and Elevon CoP!
            if (hasAero)
            {
                EvaluateWingPanel(
                    currentFoldAngle, nVel, qLiftKpa, qDragKpa, mach, wingAreaM2, liveScale,
                    out Vector3 liftW, out Vector3 dragW, out Vector3 copW, out float windDotW);

                EvaluateElevonPanel(
                    currentFoldAngle, currentElevonAngle, nVel, qLiftKpa, qDragKpa, mach, elevAreaM2, liveScale,
                    out Vector3 liftE, out Vector3 dragE, out Vector3 copE, out float windDotE);

                Vector3 fW = liftW + dragW;
                Vector3 fE = liftE + dragE;
                if (fW.sqrMagnitude > 1e-8f) part.AddForceAtPosition(fW, copW);
                if (fE.sqrMagnitude > 1e-8f) part.AddForceAtPosition(fE, copE);

                _lastLiftForce = liftW + liftE;
                _lastDragForce = dragW + dragE;
                liftScalar = _lastLiftForce.magnitude;
                dragScalar = _lastDragForce.magnitude;

                float wMag = fW.magnitude;
                float eMag = fE.magnitude;
                float totMag = wMag + eMag;
                _lastCopWorld = totMag > 1e-5f ? ((copW * wMag + copE * eMag) / totMag) : copW;

                if (tpsProtected && mach > 2.5f)
                {
                    ApplyThermalSpecs(Mathf.Min(windDotW, windDotE));
                }

                UpdateAeroArrows();
            }
            else
            {
                liftScalar = 0f;
                dragScalar = 0f;
                _lastLiftForce = Vector3.zero;
                _lastDragForce = Vector3.zero;
                if (_liftArrow != null || _dragArrow != null) DestroyAeroArrows();
            }

            // 5. GPU blackbody leading-edge reentry glow
            UpdateThermalGlow();
        }

        // =========================================================================
        // Dual-Axis Physics-Jacobian Mixer & ITorqueProvider
        // =========================================================================

        private void ComputeTargetsAndPotentialTorque(
            bool hasAero,
            Vector3 nVel,
            double qLiftKpa,
            double qDragKpa,
            float mach,
            float wingAreaM2,
            float elevAreaM2,
            float liveScale,
            out float targetFold,
            out float targetElevon)
        {
            _cachedPotentialTorquePos = Vector3.zero;
            _cachedPotentialTorqueNeg = Vector3.zero;

            if (flightMode == ModeAscent)
            {
                targetFold = Mathf.Clamp(ascentFoldAngle, minFoldAngle, maxFoldAngle);
                targetElevon = 0f;
                SetGncStatusCached("OFF", "Inactive");
                return;
            }
            if (flightMode == ModeFolded)
            {
                targetFold = maxFoldAngle;
                targetElevon = 0f;
                SetGncStatusCached("OFF", "Inactive");
                return;
            }
            if (flightMode == ModeManual)
            {
                targetFold = Mathf.Clamp(manualFoldAngle, minFoldAngle, maxFoldAngle);
                targetElevon = Mathf.Clamp(manualElevonAngle, -maxElevonAngle, maxElevonAngle);
                SetGncStatusCached("OFF", "Manual");
                return;
            }

            Transform refT = vessel.ReferenceTransform;
            if (refT == null)
            {
                targetFold = GetStaticFoldTargetForMode();
                targetElevon = GetStaticElevonTargetForMode();
                return;
            }

            Vector3 com = vessel.CurrentCoM;
            Quaternion invRefRot = Quaternion.Inverse(refT.rotation);

            // Determine active axes for current Flight Mode
            bool wingActive = false;
            float baseFold;
            float foldAuth = 0f;

            bool elevActive = false;
            float baseElev = 0f;
            float elevAuth = 0f;

            if (flightMode == ModeGlide)
            {
                baseFold = Mathf.Clamp(glideFoldAngle, minFoldAngle, maxFoldAngle);
                wingActive = false;
                baseElev = deployElevon ? Mathf.Clamp(deployElevonAngle, -maxElevonAngle, maxElevonAngle) : 0f;
                elevAuth = Mathf.Clamp(elevonAuthority, 0f, maxElevonAngle);
                elevActive = elevAuth > 0.1f && (elevonPitch || elevonRoll || elevonYaw);
            }
            else if (flightMode == ModeFeather)
            {
                baseFold = Mathf.Clamp(featherFoldAngle, minFoldAngle, maxFoldAngle);
                wingActive = false;
                baseElev = deployElevon ? Mathf.Clamp(deployElevonAngle, -maxElevonAngle, maxElevonAngle) : 0f;
                elevAuth = Mathf.Clamp(elevonAuthority, 0f, maxElevonAngle);
                elevActive = elevAuth > 0.1f && (elevonPitch || elevonRoll || elevonYaw);
            }
            else if (flightMode == ModeFlip)
            {
                Vector3 copMid = GetWingCopWorld(skydiverTrim, liveScale);
                float longOffset = Vector3.Dot(copMid - com, refT.up);
                bool flipForward = Mathf.Abs(longOffset) > 0.25f ? (longOffset > 0f) : isForwardFlap;
                baseFold = flipForward ? Mathf.Max(minFoldAngle, maxFoldAngle - 3f) : Mathf.Min(maxFoldAngle, minFoldAngle + 3f);
                foldAuth = Mathf.Min(controlAuthority, 25f);
                wingActive = foldAuth > 0.1f && (enableRoll || enableYaw);

                baseElev = 0f;
                elevAuth = Mathf.Clamp(elevonAuthority, 0f, maxElevonAngle);
                elevActive = elevAuth > 0.1f && (elevonPitch || elevonRoll || elevonYaw);
            }
            else // ModeSkydiver
            {
                baseFold = Mathf.Clamp(skydiverTrim, minFoldAngle, maxFoldAngle);
                foldAuth = Mathf.Clamp(controlAuthority, 0f, 45f);
                wingActive = foldAuth > 0.1f && (enablePitch || enableRoll || enableYaw);

                baseElev = 0f;
                if (skydiverElevonMode == ElevonSkyAssist)
                {
                    elevAuth = Mathf.Clamp(elevonAuthority * 0.50f, 0f, maxElevonAngle);
                    elevActive = elevAuth > 0.1f && (elevonPitch || elevonRoll || elevonYaw);
                }
                else if (skydiverElevonMode == ElevonSkyFull)
                {
                    elevAuth = Mathf.Clamp(elevonAuthority, 0f, maxElevonAngle);
                    elevActive = elevAuth > 0.1f && (elevonPitch || elevonRoll || elevonYaw);
                }
            }

            // Synthesize intuitive airflow on pad/runway when stationary so WASD visually checks both axes
            Vector3 evalVel = hasAero
                ? nVel
                : ((flightMode == ModeGlide || flightMode == ModeFeather) ? refT.up : GetWindwardWorld());
            double evalQLift = hasAero ? qLiftKpa : 1.0;
            double evalQDrag = hasAero ? qDragKpa : 1.0;
            float evalMach = hasAero ? mach : 0.35f;

            // Evaluate Axis 1 (Main Wing Fold) Jacobian
            Vector3 tauFoldPos = Vector3.zero;
            Vector3 tauFoldNeg = Vector3.zero;
            float foldMin = Mathf.Clamp(baseFold - foldAuth, minFoldAngle, maxFoldAngle);
            float foldMax = Mathf.Clamp(baseFold + foldAuth, minFoldAngle, maxFoldAngle);

            if (wingActive)
            {
                EvaluateCombinedAt(baseFold, baseElev, evalVel, evalQLift, evalQDrag, evalMach, wingAreaM2, elevAreaM2, liveScale, com, invRefRot, out Vector3 tauMid);
                EvaluateCombinedAt(foldMax, baseElev, evalVel, evalQLift, evalQDrag, evalMach, wingAreaM2, elevAreaM2, liveScale, com, invRefRot, out Vector3 tauMax);
                EvaluateCombinedAt(foldMin, baseElev, evalVel, evalQLift, evalQDrag, evalMach, wingAreaM2, elevAreaM2, liveScale, com, invRefRot, out Vector3 tauMin);
                tauFoldPos = tauMax - tauMid;
                tauFoldNeg = tauMin - tauMid;
            }

            // Evaluate Axis 2 (Elevon Deflection) Jacobian at current wing fold angle!
            Vector3 tauElevPos = Vector3.zero;
            Vector3 tauElevNeg = Vector3.zero;
            float elevFoldRef = wingActive ? currentFoldAngle : baseFold;
            float elevMin = Mathf.Clamp(baseElev - elevAuth, -maxElevonAngle, maxElevonAngle);
            float elevMax = Mathf.Clamp(baseElev + elevAuth, -maxElevonAngle, maxElevonAngle);

            if (elevActive)
            {
                EvaluateElevonPanel(elevFoldRef, baseElev, evalVel, evalQLift, evalQDrag, evalMach, elevAreaM2, liveScale, out Vector3 l0, out Vector3 d0, out Vector3 c0, out _);
                Vector3 tauE0 = invRefRot * Vector3.Cross(c0 - com, l0 + d0);

                EvaluateElevonPanel(elevFoldRef, elevMax, evalVel, evalQLift, evalQDrag, evalMach, elevAreaM2, liveScale, out Vector3 lP, out Vector3 dP, out Vector3 cP, out _);
                tauElevPos = (invRefRot * Vector3.Cross(cP - com, lP + dP)) - tauE0;

                EvaluateElevonPanel(elevFoldRef, elevMin, evalVel, evalQLift, evalQDrag, evalMach, elevAreaM2, liveScale, out Vector3 lN, out Vector3 dN, out Vector3 cN, out _);
                tauElevNeg = (invRefRot * Vector3.Cross(cN - com, lN + dN)) - tauE0;
            }

            // Report realistic live torque authority to Stock SAS, MechJeb2, and StarshipFlapGnc
            if (hasAero && (wingActive || elevActive) && flightMode != ModeFlip)
            {
                float k = TorqueConservationFactor;
                Vector3 refPosCap = Vector3.zero;
                Vector3 refNegCap = Vector3.zero;

                if (wingActive)
                {
                    if (enablePitch) { refPosCap.x += MaxPos(tauFoldPos.x, tauFoldNeg.x); refNegCap.x += MaxPos(-tauFoldPos.x, -tauFoldNeg.x); }
                    if (enableRoll)  { refPosCap.y += MaxPos(tauFoldPos.y, tauFoldNeg.y); refNegCap.y += MaxPos(-tauFoldPos.y, -tauFoldNeg.y); }
                    if (enableYaw)   { refPosCap.z += MaxPos(tauFoldPos.z, tauFoldNeg.z); refNegCap.z += MaxPos(-tauFoldPos.z, -tauFoldNeg.z); }
                }
                if (elevActive)
                {
                    if (elevonPitch) { refPosCap.x += MaxPos(tauElevPos.x, tauElevNeg.x); refNegCap.x += MaxPos(-tauElevPos.x, -tauElevNeg.x); }
                    if (elevonRoll)  { refPosCap.y += MaxPos(tauElevPos.y, tauElevNeg.y); refNegCap.y += MaxPos(-tauElevPos.y, -tauElevNeg.y); }
                    if (elevonYaw)   { refPosCap.z += MaxPos(tauElevPos.z, tauElevNeg.z); refNegCap.z += MaxPos(-tauElevPos.z, -tauElevNeg.z); }
                }

                // ITorqueProvider convention: +pitch -> -X, +roll -> -Y, +yaw -> -Z
                _cachedPotentialTorquePos = refNegCap * k;
                _cachedPotentialTorqueNeg = refPosCap * k;

                if (_cachedGncVessel != vessel)
                {
                    _cachedGncVessel = vessel;
                    _cachedGnc = vessel.FindVesselModuleImplementing<StarshipFlapGnc>();
                }
                if (_cachedGnc != null)
                {
                    _cachedGnc.ReportFlapTorqueCapacity(refPosCap, refNegCap);
                }
            }

            // Read pilot / Stock SAS / MechJeb2 control state
            FlightCtrlState ctrl = vessel.ctrlState;
            float reqX = -ctrl.pitch;
            float reqY = -ctrl.roll;
            float reqZ = -ctrl.yaw;

            // Closed-loop Precision Flap GNC integration (MechJeb2 / VectorHUD TRJ GUID)
            if (enablePrecisionGnc && (flightMode == ModeSkydiver || flightMode == ModeFeather || flightMode == ModeGlide))
            {
                if (_cachedGncVessel != vessel)
                {
                    _cachedGncVessel = vessel;
                    _cachedGnc = vessel.FindVesselModuleImplementing<StarshipFlapGnc>();
                }
                if (_cachedGnc != null && _cachedGnc.TryGetGncDemand(hasAero, qDragKpa, out Vector3 gncCmd, out Vector3 gncMask, out float trimBias))
                {
                    bool gncUsed = false;
                    if (gncMask.x > 0.5f) { reqX = gncCmd.x; gncUsed = true; }
                    if (gncMask.y > 0.5f) { reqY = gncCmd.y; gncUsed = true; }
                    if (gncMask.z > 0.5f) { reqZ = gncCmd.z; gncUsed = true; }
                    if (gncUsed)
                    {
                        string src = _cachedGnc.ActiveSourceName;
                        float refAuth = wingActive ? foldAuth : elevAuth;
                        int halfDeg = Mathf.RoundToInt(trimBias * refAuth * 2f);
                        if (src != _lastGncSrc || halfDeg != _lastGncTrimHalfDeg)
                        {
                            _lastGncSrc = src;
                            _lastGncTrimHalfDeg = halfDeg;
                            gncStatus = $"{src} (Trim {halfDeg * 0.5f:+0.0;-0.0;0.0}\u00B0)";
                        }
                    }
                    else
                    {
                        SetGncStatusCached("OVR", "Manual Override");
                    }
                }
                else
                {
                    SetGncStatusCached("MAN", "Manual / SAS");
                }
            }
            else
            {
                SetGncStatusCached("OFF", "Manual / SAS");
            }

            // Drive Axis 1 (Main Wing Fold)
            if (wingActive)
            {
                float wReqX = (enablePitch && flightMode != ModeFlip) ? reqX : 0f;
                float wReqY = enableRoll ? reqY : 0f;
                float wReqZ = enableYaw ? reqZ : 0f;
                float foldCmd = 0f;
                foldCmd += ComputeAxisCommand(wReqX, tauFoldPos.x, tauFoldNeg.x);
                foldCmd += ComputeAxisCommand(wReqY, tauFoldPos.y, tauFoldNeg.y);
                foldCmd += ComputeAxisCommand(wReqZ, tauFoldPos.z, tauFoldNeg.z);
                foldCmd = Mathf.Clamp(foldCmd, -1f, 1f);
                targetFold = foldCmd >= 0f
                    ? Mathf.Lerp(baseFold, foldMax, foldCmd)
                    : Mathf.Lerp(baseFold, foldMin, -foldCmd);
                targetFold = Mathf.Clamp(targetFold, minFoldAngle, maxFoldAngle);
            }
            else
            {
                targetFold = baseFold;
            }

            // Drive Axis 2 (Elevon Deflection)
            if (elevActive)
            {
                float eReqX = elevonPitch ? (flightMode == ModeFlip ? -1f : reqX) : 0f;
                float eReqY = elevonRoll ? reqY : 0f;
                float eReqZ = elevonYaw ? reqZ : 0f;
                float elevCmd = 0f;
                elevCmd += ComputeAxisCommand(eReqX, tauElevPos.x, tauElevNeg.x);
                elevCmd += ComputeAxisCommand(eReqY, tauElevPos.y, tauElevNeg.y);
                elevCmd += ComputeAxisCommand(eReqZ, tauElevPos.z, tauElevNeg.z);
                elevCmd = Mathf.Clamp(elevCmd, -1f, 1f);
                targetElevon = elevCmd >= 0f
                    ? Mathf.Lerp(baseElev, elevMax, elevCmd)
                    : Mathf.Lerp(baseElev, elevMin, -elevCmd);
                targetElevon = Mathf.Clamp(targetElevon, -maxElevonAngle, maxElevonAngle);
            }
            else
            {
                targetElevon = baseElev;
            }
        }

        private void EvaluateCombinedAt(
            float foldDeg,
            float elevDeg,
            Vector3 nVel,
            double qLiftKpa,
            double qDragKpa,
            float mach,
            float wingAreaM2,
            float elevAreaM2,
            float liveScale,
            Vector3 com,
            Quaternion invRefRot,
            out Vector3 tauRef)
        {
            EvaluateWingPanel(foldDeg, nVel, qLiftKpa, qDragKpa, mach, wingAreaM2, liveScale, out Vector3 lw, out Vector3 dw, out Vector3 cw, out _);
            EvaluateElevonPanel(foldDeg, elevDeg, nVel, qLiftKpa, qDragKpa, mach, elevAreaM2, liveScale, out Vector3 le, out Vector3 de, out Vector3 ce, out _);
            tauRef = invRefRot * (Vector3.Cross(cw - com, lw + dw) + Vector3.Cross(ce - com, le + de));
        }

        private static float MaxPos(float a, float b) => Mathf.Max(0f, Mathf.Max(a, b));

        private static float ComputeAxisCommand(float desiredTorqueAxis, float tauPosAxis, float tauNegAxis)
        {
            float absCmd = Mathf.Abs(desiredTorqueAxis);
            if (absCmd < 1e-4f) return 0f;

            float maxMag = Mathf.Max(Mathf.Abs(tauPosAxis), Mathf.Abs(tauNegAxis));
            if (maxMag < 1e-4f) return 0f;

            float dotPos = desiredTorqueAxis * tauPosAxis;
            float dotNeg = desiredTorqueAxis * tauNegAxis;
            float minUseful = maxMag * 0.02f * absCmd;

            bool posValid = dotPos > minUseful;
            bool negValid = dotNeg > minUseful;

            if (posValid && (!negValid || dotPos >= dotNeg)) return Mathf.Clamp01(absCmd);
            if (negValid) return -Mathf.Clamp01(absCmd);
            return 0f;
        }

        private void SetGncStatusCached(string key, string label)
        {
            if (_lastGncSrc != key)
            {
                _lastGncSrc = key;
                _lastGncTrimHalfDeg = int.MinValue;
                gncStatus = label;
            }
        }

        public void GetPotentialTorque(out Vector3 pos, out Vector3 neg)
        {
            pos = _cachedPotentialTorquePos;
            neg = _cachedPotentialTorqueNeg;
        }

        // =========================================================================
        // Hybrid Subsonic-Airfoil <-> Hypersonic-Newtonian Aerodynamics
        // =========================================================================

        private void EvaluateWingPanel(
            float foldDeg,
            Vector3 nVel,
            double qLiftKpa,
            double qDragKpa,
            float mach,
            float areaM2,
            float liveScale,
            out Vector3 liftVec,
            out Vector3 dragVec,
            out Vector3 copWorld,
            out float windwardDot)
        {
            Quaternion hingeRot = GetHingeLocalRotation(foldDeg);
            Vector3 windwardLocal = isMirrored ? new Vector3(0f, 0f, -1f) : new Vector3(0f, 0f, 1f);
            Vector3 normalWorld = _partTransform.TransformDirection(hingeRot * windwardLocal).normalized;
            copWorld = _partTransform.TransformPoint((_hingeLocalPos + hingeRot * _activeWingCopLocal) * liveScale);

            EvaluateHybridSurface(normalWorld, nVel, qLiftKpa, qDragKpa, mach, areaM2, _activeAspectRatio,
                out liftVec, out dragVec, out windwardDot);
        }

        private void EvaluateElevonPanel(
            float foldDeg,
            float elevonDeg,
            Vector3 nVel,
            double qLiftKpa,
            double qDragKpa,
            float mach,
            float areaM2,
            float liveScale,
            out Vector3 liftVec,
            out Vector3 dragVec,
            out Vector3 copWorld,
            out float windwardDot)
        {
            Quaternion hingeRot = GetHingeLocalRotation(foldDeg);
            Quaternion elevRot = _activeElevonNeutralRot * GetElevonLocalRotation(elevonDeg);
            Vector3 windwardLocal = isMirrored ? new Vector3(0f, 0f, -1f) : new Vector3(0f, 0f, 1f);
            Vector3 normalWorld = _partTransform.TransformDirection(hingeRot * elevRot * windwardLocal).normalized;

            Vector3 localPos = (_hingeLocalPos + hingeRot * (_activeElevonPivotRelHinge + elevRot * _activeElevonCopInPivot)) * liveScale;
            copWorld = _partTransform.TransformPoint(localPos);

            // Elevons have higher effective local control authority slope (aspect ratio ~3.8)
            EvaluateHybridSurface(normalWorld, nVel, qLiftKpa, qDragKpa, mach, areaM2, 3.8f,
                out liftVec, out dragVec, out windwardDot);
        }

        private void EvaluateHybridSurface(
            Vector3 normalWorld,
            Vector3 nVel,
            double qLiftKpa,
            double qDragKpa,
            float mach,
            float areaM2,
            float aspectRatio,
            out Vector3 liftVec,
            out Vector3 dragVec,
            out float windwardDot)
        {
            windwardDot = Vector3.Dot(nVel, normalWorld);
            float absSin = Mathf.Abs(windwardDot);
            float signDot = windwardDot >= 0f ? 1f : -1f;
            float strength = Mathf.Clamp(aeroStrength, 0.25f, 3.0f);

            // 1. Smooth stall & Mach transition weights (C1 continuous)
            float aoaRad = Mathf.Asin(Mathf.Clamp01(absSin));
            // Full attached airfoil up to ~17 deg, smooth cosine decay to 0 by 42 deg
            float stallT = Mathf.Clamp01((aoaRad - 0.297f) / (0.733f - 0.297f));
            float stallEnv = 0.5f * (1f + Mathf.Cos(stallT * Mathf.PI));
            // Attached thin-airfoil regime fades smoothly into pure Newtonian hypersonic across Mach 2.5..5.0
            float machAttach = 1f - Mathf.Clamp01((mach - 2.50f) / 2.50f);
            float wAttach = stallEnv * machAttach;
            float wNewton = 1f - wAttach;

            // 2. Attached Airfoil Lifting-Surface Force (high-L/D runway glide & crisp elevons)
            Vector3 fTotal = Vector3.zero;
            if (wAttach > 1e-4f)
            {
                float clSlope;
                if (mach <= 0.85f)
                    clSlope = 4.90f;
                else if (mach <= 1.15f)
                    clSlope = 4.90f + 0.45f * Mathf.Sin(((mach - 0.85f) / 0.30f) * Mathf.PI);
                else
                    clSlope = Mathf.Min(4.90f, 4.00f / Mathf.Sqrt(Mathf.Max(0.45f, mach * mach - 0.55f)));

                // Prandtl finite-wing lift-curve correction: AR / (AR + 2)
                float arFactor = aspectRatio / (aspectRatio + 1.85f);
                float clMag = clSlope * arFactor * aoaRad * liftMultiplier;
                float cdInduced = (clMag * clMag) / (Mathf.PI * Mathf.Max(1.2f, aspectRatio) * 0.80f);
                float transonicWave = 0.032f * Mathf.Exp(-((mach - 1.05f) * (mach - 1.05f)) / 0.048f);
                float cdAttach = (0.016f + transonicWave + cdInduced) * dragMultiplier;

                Vector3 liftDir = Vector3.ProjectOnPlane(-normalWorld * signDot, nVel);
                if (liftDir.sqrMagnitude > 1e-6f && clMag > 1e-5f)
                {
                    float liftKN = (float)qLiftKpa * areaM2 * clMag * wAttach * strength;
                    fTotal += liftDir.normalized * liftKN;
                }
                float dragAttachKN = (float)qDragKpa * areaM2 * cdAttach * wAttach * strength;
                fTotal -= nVel * dragAttachKN;
            }

            // 3. Monotonic Modified Newtonian Flat-Plate Pressure Force (belly-flop / feathering / hypersonic)
            if (wNewton > 1e-4f)
            {
                float cn = ModuleStarshipFlap.EvaluateNormalCoeff(mach);
                float pExp = Mathf.Lerp(1.35f, 2.00f, Mathf.Clamp01((mach - 0.80f) / 2.20f));
                float sinPow = absSin > 1e-5f ? Mathf.Pow(absSin, pExp) : 0f;
                float qEffKpa = (float)(0.5 * (qLiftKpa + qDragKpa));
                float normalMagKN = qEffKpa * areaM2 * cn * sinPow * dragMultiplier * wNewton * strength;
                fTotal += -normalWorld * (signDot * normalMagKN);

                float skinKN = (float)qDragKpa * areaM2 * 0.022f * dragMultiplier * wNewton * strength;
                fTotal -= nVel * skinKN;
            }

            float dragProj = Vector3.Dot(fTotal, -nVel);
            dragVec = (!float.IsNaN(dragProj) && dragProj > 0f) ? (-nVel * dragProj) : Vector3.zero;
            liftVec = fTotal - dragVec;
            if (float.IsNaN(liftVec.x) || float.IsNaN(liftVec.y) || float.IsNaN(liftVec.z))
                liftVec = Vector3.zero;
        }

        public void OnCenterOfLiftQuery(CenterOfLiftQuery qry)
        {
            if (part == null || part.ShieldedFromAirstream || !_initialized) return;

            double speedOfSound = (HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.mainBody != null)
                ? FlightGlobals.ActiveVessel.mainBody.GetSpeedOfSound(qry.refStaticPressure, qry.refAirDensity)
                : FlightGlobals.GetHomeBody().GetSpeedOfSound(qry.refStaticPressure, qry.refAirDensity);

            float velMag = qry.refVector.magnitude;
            if (velMag < 1e-4f || speedOfSound <= 0.0) return;

            float mach = (float)(velMag / speedOfSound);
            double qKpa = 0.5 * qry.refAirDensity * (double)(velMag * velMag) * 0.001;
            float liveScale = GetLiveLinearScale();
            float s2 = liveScale * liveScale;
            float qFold = HighLogic.LoadedSceneIsEditor ? Mathf.Clamp(editorPreviewFold, minFoldAngle, maxFoldAngle) : currentFoldAngle;
            float qElev = HighLogic.LoadedSceneIsEditor ? Mathf.Clamp(editorPreviewElevon, -maxElevonAngle, maxElevonAngle) : currentElevonAngle;
            Vector3 nVel = qry.refVector / velMag;

            EvaluateWingPanel(qFold, nVel, qKpa, qKpa, mach, _activeWingArea * s2, liveScale, out Vector3 lW, out _, out Vector3 cW, out _);
            EvaluateElevonPanel(qFold, qElev, nVel, qKpa, qKpa, mach, _activeElevonArea * s2, liveScale, out Vector3 lE, out _, out Vector3 cE, out _);

            Vector3 lTot = lW + lE;
            float mW = lW.magnitude;
            float mE = lE.magnitude;
            float mSum = mW + mE;
            qry.pos = mSum > 1e-5f ? ((cW * mW + cE * mE) / mSum) : cW;

            float lMag = lTot.magnitude;
            if (lMag < 1e-5f)
            {
                qry.dir = Vector3.zero;
                qry.lift = 1e-5f;
                return;
            }
            qry.lift = lMag;
            qry.dir = lTot / lMag;
        }

        // =========================================================================
        // Model Discovery, Positive-Winding Z-Mirroring & Dual-Axis Kinematics
        // =========================================================================

        private void InitializeModelCache()
        {
            if (part == null) return;

            _partTransform = part.partTransform;
            _modelRoot = part.FindModelTransform("model") ?? _partTransform.Find("model") ?? _partTransform;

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

            float ls = GetLiveLinearScale();
            if (_hingePivot != null)
            {
                _hingePivot.localRotation = Quaternion.identity;
                Vector3 pivotLocalInPart = _partTransform.InverseTransformPoint(_hingePivot.position);
                _hingeLocalPos = ls > 1e-4f ? (pivotLocalInPart / ls) : pivotLocalInPart;
            }
            else
            {
                _hingeLocalPos = new Vector3(-0.22f * basePartScale, 0f, 0f);
            }

            _meshSlots.Clear();
            _colliderSlots.Clear();
            _renderers.Clear();

            var prefabMeshes = new Dictionary<string, Mesh>(24, StringComparer.Ordinal);
            var prefabColliderCenters = new Dictionary<string, Vector3>(24, StringComparer.Ordinal);
            BuildPrefabLookup(prefabMeshes, prefabColliderCenters);

            CollectVisualsAndColliders(_fairingRoot, fairingTransformName, prefabMeshes, prefabColliderCenters);
            CollectVisualsAndColliders(_hingePivot, hingeTransformName, prefabMeshes, prefabColliderCenters);
            BuildShapeSlots(ls);

            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            _initialized = true;
        }

        private void BuildPrefabLookup(
            Dictionary<string, Mesh> prefabMeshes,
            Dictionary<string, Vector3> prefabColliderCenters)
        {
            if (part == null || part.partInfo == null || part.partInfo.partPrefab == null) return;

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
            if (root == null) return;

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
            if (target == null || target == root) return rootKey;
            string path = target.name;
            Transform cur = target.parent;
            while (cur != null && cur != root)
            {
                path = cur.name + "/" + path;
                cur = cur.parent;
            }
            return rootKey + "/" + path;
        }

        private void BuildShapeSlots(float liveScale)
        {
            _shapeSlots.Clear();
            _activeShapeIndex = -1;
            if (_hingePivot == null) return;

            float s = basePartScale > 1e-4f ? basePartScale : 1f;
            float s2 = s * s;

            RegisterWingShape("ShuttleDelta", 12.70f * s2, 3.45f * s2, 2.6f, new Vector3(-1.35f * s, -0.76f * s, 0f), new Vector3(0f, -0.44f * s, 0f), liveScale);
            RegisterWingShape("OptDelta",     14.90f * s2, 3.25f * s2, 3.1f, new Vector3(-1.48f * s, -0.56f * s, 0f), new Vector3(0f, -0.44f * s, 0f), liveScale);
            RegisterWingShape("OptStrake",     9.80f * s2, 1.85f * s2, 2.0f, new Vector3(-0.94f * s, -0.63f * s, 0f), new Vector3(0f, -0.42f * s, 0f), liveScale);
            RegisterWingShape("OptCruiser",   18.40f * s2, 4.40f * s2, 3.5f, new Vector3(-1.75f * s, -0.79f * s, 0f), new Vector3(0f, -0.47f * s, 0f), liveScale);
            RegisterWingShape("StarClip",     12.05f * s2, 1.60f * s2, 2.1f, new Vector3(-1.16f * s, -0.35f * s, 0f), new Vector3(0f, -0.36f * s, 0f), liveScale);
        }

        private void RegisterWingShape(
            string suffix,
            float wingArea,
            float elevArea,
            float aspectRatio,
            Vector3 wingCopLocal,
            Vector3 elevCopInPivot,
            float liveScale)
        {
            Transform bladeT = _hingePivot.Find("Blade_" + suffix);
            Transform elevPivT = _hingePivot.Find("ElevonPivot_" + suffix);
            if (bladeT == null || elevPivT == null) return;

            // Preserve authored swept trailing-edge pivot orientation from the clean part prefab!
            Quaternion neutralRot = elevPivT.localRotation;
            if (part != null && part.partInfo != null && part.partInfo.partPrefab != null)
            {
                Transform prefabHinge = part.partInfo.partPrefab.FindModelTransform(hingeTransformName);
                Transform prefabElevPiv = prefabHinge != null ? prefabHinge.Find("ElevonPivot_" + suffix) : null;
                if (prefabElevPiv != null) neutralRot = prefabElevPiv.localRotation;
            }
            elevPivT.localRotation = neutralRot;
            Vector3 pivInPart = _partTransform.InverseTransformPoint(elevPivT.position);
            Vector3 pivRelHinge = (liveScale > 1e-4f ? (pivInPart / liveScale) : pivInPart) - _hingeLocalPos;
            pivRelHinge.z = 0f;

            _shapeSlots.Add(new WingShapeSlot
            {
                BladeObject = bladeT.gameObject,
                ElevonPivot = elevPivT,
                ElevonNeutralRot = neutralRot,
                WingArea = wingArea,
                ElevonArea = elevArea,
                AspectRatio = aspectRatio,
                WingCopLocal = wingCopLocal,
                ElevonPivotRelHinge = pivRelHinge,
                ElevonCopInPivot = elevCopInPivot
            });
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
                        WingShapeSlot slot = _shapeSlots[i];
                        _activeElevonPivot = slot.ElevonPivot;
                        _activeElevonNeutralRot = slot.ElevonNeutralRot;
                        _activeWingArea = slot.WingArea;
                        _activeElevonArea = slot.ElevonArea;
                        _activeAspectRatio = slot.AspectRatio;
                        _activeWingCopLocal = slot.WingCopLocal;
                        _activeElevonPivotRelHinge = slot.ElevonPivotRelHinge;
                        _activeElevonCopInPivot = slot.ElevonCopInPivot;
                        _lastAppliedElevonAngle = float.NaN;
                        ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: true);
                    }
                    return;
                }
            }
        }

        private void CollectVisualsAndColliders(
            Transform root,
            string rootKey,
            Dictionary<string, Mesh> prefabMeshes,
            Dictionary<string, Vector3> prefabColliderCenters)
        {
            if (root == null) return;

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
                if (rends[i] != null) _renderers.Add(rends[i]);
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
                if (slot.Filter.sharedMesh != targetMesh) slot.Filter.sharedMesh = targetMesh;
            }

            for (int i = 0; i < _colliderSlots.Count; i++)
            {
                ColliderSlot slot = _colliderSlots[i];
                if (slot.Collider == null) continue;
                Vector3 c = slot.OriginalCenter;
                Vector3 targetCenter = mirrored ? new Vector3(c.x, c.y, -c.z) : c;
                if (slot.Collider.center != targetCenter) slot.Collider.center = targetCenter;
            }
        }

        private void UpdateMirrorState(bool forceApply)
        {
            bool desiredMirror = isMirrored;

            if (HighLogic.LoadedSceneIsEditor)
            {
                if (mirrorMode == MirrorModeStandard) desiredMirror = false;
                else if (mirrorMode == MirrorModeMirrored) desiredMirror = true;
                else desiredMirror = ComputeAutoMirrorInEditor();
                isMirrored = desiredMirror;
            }

            if (HighLogic.LoadedSceneIsEditor)
            {
                orientationStatus = mirrorMode == MirrorModeAuto
                    ? (desiredMirror ? "Auto (Mirrored)" : "Auto (Standard)")
                    : (mirrorMode == MirrorModeStandard ? "Manual (Standard)" : "Manual (Mirrored)");
            }

            if (!forceApply && _mirrorAppliedOnce && _appliedMirrorState == desiredMirror) return;

            ApplyMeshAndColliderMirror(desiredMirror);
            _appliedMirrorState = desiredMirror;
            _mirrorAppliedOnce = true;
            _lastAppliedFoldAngle = float.NaN;
            _lastAppliedElevonAngle = float.NaN;
            ApplyJointRotations(currentFoldAngle, currentElevonAngle, force: true);
        }

        private bool ComputeAutoMirrorInEditor()
        {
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

            if (bellyInvert) bellyRef = -bellyRef;
            return Vector3.Dot(_partTransform.forward, bellyRef) < -0.05f;
        }

        private Quaternion GetHingeLocalRotation(float foldDeg)
        {
            float signedAngle = isMirrored ? foldDeg : -foldDeg;
            return Quaternion.AngleAxis(signedAngle, Vector3.up);
        }

        private Quaternion GetElevonLocalRotation(float elevonDeg)
        {
            // +elevonDeg always deflects trailing edge (-Y) toward leeward (UP), on both standard and mirrored sides.
            float signedAngle = isMirrored ? -elevonDeg : elevonDeg;
            return Quaternion.AngleAxis(signedAngle, Vector3.right);
        }

        private void ApplyJointRotations(float foldDeg, float elevonDeg, bool force)
        {
            if (_hingePivot != null && (force || float.IsNaN(_lastAppliedFoldAngle) || Mathf.Abs(foldDeg - _lastAppliedFoldAngle) >= 1e-4f))
            {
                _hingePivot.localRotation = GetHingeLocalRotation(foldDeg);
                _lastAppliedFoldAngle = foldDeg;
            }

            if (_activeElevonPivot != null && (force || float.IsNaN(_lastAppliedElevonAngle) || Mathf.Abs(elevonDeg - _lastAppliedElevonAngle) >= 1e-4f))
            {
                _activeElevonPivot.localRotation = _activeElevonNeutralRot * GetElevonLocalRotation(elevonDeg);
                _lastAppliedElevonAngle = elevonDeg;
            }
        }

        private Vector3 GetWingCopWorld(float foldDeg, float liveScale)
        {
            Quaternion q = GetHingeLocalRotation(foldDeg);
            return _partTransform.TransformPoint((_hingeLocalPos + q * _activeWingCopLocal) * liveScale);
        }

        private Vector3 GetWindwardWorld()
        {
            Vector3 wLocal = isMirrored ? new Vector3(0f, 0f, -1f) : new Vector3(0f, 0f, 1f);
            return _partTransform.TransformDirection(wLocal).normalized;
        }

        private float GetLiveLinearScale()
        {
            if (_modelRoot == null || _prefabModelScale <= 1e-4f) return 1f;
            float cur = Mathf.Abs(_modelRoot.localScale.x);
            return cur > 1e-4f ? (cur / _prefabModelScale) : 1f;
        }

        private float GetStaticFoldTargetForMode()
        {
            switch (flightMode)
            {
                case ModeAscent: return Mathf.Clamp(ascentFoldAngle, minFoldAngle, maxFoldAngle);
                case ModeGlide: return Mathf.Clamp(glideFoldAngle, minFoldAngle, maxFoldAngle);
                case ModeFeather: return Mathf.Clamp(featherFoldAngle, minFoldAngle, maxFoldAngle);
                case ModeFolded: return maxFoldAngle;
                case ModeManual: return Mathf.Clamp(manualFoldAngle, minFoldAngle, maxFoldAngle);
                default: return Mathf.Clamp(skydiverTrim, minFoldAngle, maxFoldAngle);
            }
        }

        private float GetStaticElevonTargetForMode()
        {
            if (flightMode == ModeManual) return Mathf.Clamp(manualElevonAngle, -maxElevonAngle, maxElevonAngle);
            if ((flightMode == ModeGlide || flightMode == ModeFeather) && deployElevon)
                return Mathf.Clamp(deployElevonAngle, -maxElevonAngle, maxElevonAngle);
            return 0f;
        }

        // =========================================================================
        // Thermal Protection & GPU Blackbody Glow
        // =========================================================================

        private void ApplyThermalSpecs(float windwardDot)
        {
            if (part == null) return;
            part.emissiveConstant = tpsEmissiveConstant;
            part.skinInternalConductionMult = tpsSkinInternalConductionMult;
            part.skinThermalMassModifier = tpsSkinThermalMassModifier;
            part.maxTemp = tpsMaxTemp;

            if (tpsProtected && windwardDot < -0.50f)
            {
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

            if (Mathf.Abs(glowLevel - _lastAppliedGlowLevel) < 0.005f) return;

            _lastAppliedGlowLevel = glowLevel;
            Color emissive;
            if (glowLevel <= 0f)
            {
                emissive = Color.black;
            }
            else
            {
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
                if (r != null && r.gameObject.activeInHierarchy) r.SetPropertyBlock(_mpb);
            }
        }

        // =========================================================================
        // Stock F12 Aero Force Arrows & VAB/SPH Part Info
        // =========================================================================

        private void UpdateAeroArrows()
        {
            if (PhysicsGlobals.AeroForceDisplay)
            {
                Vector3 copLocal = _partTransform.InverseTransformPoint(_lastCopWorld);
                float liftLen = _lastLiftForce.magnitude * PhysicsGlobals.AeroForceDisplayScale;
                if (_liftArrow == null)
                    _liftArrow = ArrowPointer.Create(_partTransform, copLocal, _lastLiftForce, liftLen, Color.yellow, worldSpace: true);
                else
                {
                    _liftArrow.Offset = copLocal;
                    _liftArrow.Direction = _lastLiftForce;
                    _liftArrow.Length = liftLen;
                }

                float dragLen = _lastDragForce.magnitude * PhysicsGlobals.AeroForceDisplayScale;
                if (_dragArrow == null)
                    _dragArrow = ArrowPointer.Create(_partTransform, copLocal, _lastDragForce, dragLen, Color.red, worldSpace: true);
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
            if (_liftArrow != null) { Destroy(_liftArrow.gameObject); _liftArrow = null; }
            if (_dragArrow != null) { Destroy(_dragArrow.gameObject); _dragArrow = null; }
        }

        public override string GetModuleDisplayName()
        {
            return Localizer.Format("#LOC_StarshipFlaps_wing_module_title");
        }

        public override string GetInfo()
        {
            return Localizer.Format(
                "#LOC_StarshipFlaps_wing_module_info",
                flapArea.ToString("F2"),
                minFoldAngle.ToString("F0"),
                maxFoldAngle.ToString("F0"),
                maxElevonAngle.ToString("F0"),
                actuatorSpeed.ToString("F0"),
                elevonSpeed.ToString("F0"),
                actuatorEcRate.ToString("F2"));
        }
    }
}
