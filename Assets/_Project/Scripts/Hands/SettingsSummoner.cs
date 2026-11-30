using System;
using System.Collections.Generic;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Hands
{
    // The app's settings panel (Core's toolbar), summoned as visionOS offers its controls: look at your
    // palm and a round gear button appears between your thumb and index finger, following the hand;
    // pinch while it shows and the panel opens in front of you. Its X button closes it, and so does
    // moving to another scene (Close). The panel is the same in every scene, so demos need no controls
    // of their own for what it does. While open, the panel follows the user lazily (Follow): always
    // M3Theme.k_OverlayDistance from the head, in front of any scene's panels, and turning to stay in
    // front once the head has turned past the panel's edge (DeadZone), so looking at any of its buttons,
    // even the outermost, doesn't make it slide away.
    //   Which hand pipeline is used follows the mode: in 6DoF HandTracker, whose 3D joints place the
    //   button; in 3DoF PinchSensor, which only sees the hand in the image, so the button goes in that
    //   direction at k_ButtonDistance (the hand isn't drawn in 3DoF anyway). Either way the palm test
    //   is PalmGesture's, on the image. The gear's pinch opens the panel and nothing else
    //   (TryConsumePinch, which PinchRouter asks first). The phone-screen menu can open it too
    //   (SettingsPanelHub), for when there's no hand. Put it on the XR Origin. Logs [Settings].
    [DefaultExecutionOrder(-115)]
    public class SettingsSummoner : MonoBehaviour
    {
        // Where the 3DoF button goes, in meters along the hand's direction.
        const float k_ButtonDistance = 0.4f;
        // The 3DoF camera's view, as PinchSensor's 4:3 frames see it, in degrees.
        const float k_CameraHorizontal = 64f;
        const float k_CameraVertical = 50f;
        // The button sits this far in front of the hand, toward the eyes, in meters.
        const float k_InFront = 0.03f;
        // The panel sits at least this far below the line of sight (level, at the head's height), and
        // farther if the panel above it (the app library, at eye level) needs the room: k_PanelGap
        // between them. Both face the head; the library stands upright, the panel tilts up to it.
        public const float k_MinPanelDrop = 15f;
        const float k_PanelGap = 1.5f;
        // The panel turns to follow the head once the head is past its edge by this much, in degrees,
        // and keeps turning until it's within k_FollowSettled. A fixed 15 degrees was less than the
        // toolbar's own half-width (about 23), so aiming at its outer buttons set it moving away.
        public const float k_FollowMargin = 10f;
        const float k_FollowSettled = 1f;
        // How it catches up: a damped spring that eases out of rest and into place, taking about this
        // long, no faster than k_FollowMaxSpeed degrees a second. A plain exponential catch-up (about
        // 0.12 s) felt locked to the head the moment the dead zone was left.
        public const float k_FollowSmoothTime = 0.5f;
        const float k_FollowMaxSpeed = 90f;
        // How long the panel takes to follow the head's position, for a step or a lean.
        const float k_PositionSmoothTime = 0.25f;
        // Thumb and index joints between which the button sits.
        const int k_ThumbJoint = 3;
        const int k_IndexJoint = 6;
        const int k_MiddleKnuckle = 9;
        // How much each palm-facing frame moves the upright vote (see Upright).
        const float k_VoteRate = 0.1f;
        // Looking down past this angle (degrees) shows gaze-clickable buttons low below the horizon;
        // looking back up above k_LookDownHideDeg hides them.
        const float k_LookDownShowDeg = 50f;
        const float k_LookDownHideDeg = 38f;
        const float k_LookDownButtonPitchDeg = 64f;
        const float k_LookDownButtonDistance = 1.15f;
        // Dynamic Pill overhead anchor: +40 deg above the horizon so it sits well clear above tall apps.
        const float k_LookUpShowDeg = 34f;
        const float k_LookUpHideDeg = 22f;
        public const float k_LookUpBarPitchDeg = 40f;
        public const float k_LookUpBarMaxPitchDeg = 64f;
        public const float k_LookUpBarClearanceDeg = 4.5f;
        public const float k_LookUpBarDistance = 1.28f;
        public const float k_PillRestOpacity = 0.72f;
        public const float k_PillCinemaRestOpacity = 0.15f;
        public const float k_PillExpandedOpacity = 0.96f;
        public const float k_PillRestWidth = 186f;
        public const float k_PillRestRecordingWidth = 272f;
        public const float k_PillRestHeight = 52f;
        public const float k_PillExpandedHeight = 72f;
        public const float k_PillCollapseGraceSeconds = 0.45f;
        public const float k_BottomBarRestOpacity = 0.45f;
        public const float k_BottomBarExpandedOpacity = 0.98f;
        public const float k_BottomBarRestHeight = 48f;
        public const float k_BottomBarExpandedHeight = 72f;
        public const float k_BottomBarRestItemWidth = 46f;
        public const float k_BottomBarExpandedItemWidth = 68f;
        public const float k_BottomBarRestPadding = 6f;
        public const float k_BottomBarExpandedPadding = 8f;
        public const float k_BottomBarRestDividerGap = 6f;
        public const float k_BottomBarExpandedDividerGap = 10f;
        const float k_OutsideCloseGuardSeconds = 0.25f;
        public const float k_LowBatteryThreshold = 0.15f;
        public const float k_LowBatteryPulsePeriodSeconds = 3.0f;
        const float k_PillRestFollowDeadzoneDeg = 18f;
        // Compact vertical smartphone hologram resting realistically between palm & fingers,
        // dynamically sized and tilted to follow the user's real hand rotation.
        const float k_PalmWidthScale = 1.15f;
        const float k_MinPalmPhoneWidth = 0.075f;
        const float k_MaxPalmPhoneWidth = 0.130f;
        const float k_DefaultPalmWidth = 0.088f;
        const float k_PalmHoverForward = 0.018f;
        const float k_PalmDetachGap = 0.009f;
        const float k_PalmMenuWidth = 204f;
        const float k_PalmMenuHeight = 196f;
        const float k_MinPalmMenuWidth = 0.084f;
        const float k_MaxPalmMenuWidth = 0.135f;

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] HandTracker m_Tracker;
        [SerializeField] PinchSensor m_Sensor;
        [Tooltip("The settings panel, hidden until summoned.")]
        [SerializeField] RectTransform m_Panel;
        [Tooltip("The gear button's canvas, shown while a palm faces the user.")]
        [SerializeField] RectTransform m_Button;
        [Tooltip("Optional: shown at eye level above the panel, as part of it (the app library).")]
        [SerializeField] RectTransform m_Above;
        [SerializeField] TMP_Text m_ToolbarClockText;
        [SerializeField] TMP_Text m_ToolbarBatteryText;
        [SerializeField] M3Button m_ToolbarCleanBtn;
        [SerializeField] M3Button m_ToolbarNotifBtn;
        [SerializeField] M3Button m_ToolbarControlCenterBtn;
        [SerializeField] GameObject m_ToolbarNotifBadge;
        [SerializeField] TMP_Text m_ToolbarNotifBadgeText;

        static SettingsSummoner s_Instance;

        readonly PalmFacingState m_Palm = new();
        readonly OneEuroFilter m_ButtonFilter = new(2f, 2f);
        bool m_ButtonShown;
        bool m_PalmMode;
        bool m_CapturedNormalScale;
        Vector3 m_NormalPanelScale = Vector3.one;
        float m_SmoothPalmWidth = k_DefaultPalmWidth;
        M3Button m_DetachButton;
        M3Button m_PalmTorchButton;
        M3Button m_PalmReorderButton;
        RectTransform m_TrashBarRoot;
        M3Button m_TrashBarButton;
        UnityEngine.UI.Image m_TrashBarBg;
        float m_TrashBarScale = 1f;
        RectTransform m_PalmMenu;
        M3Button m_PalmAppsBtn;
        M3Button m_PalmNotifBtn;
        M3Button m_PalmControlCenterBtn;
        M3Button m_PalmEnvBtn;
        GameObject m_PalmNotifBadge;
        TMP_Text m_PalmNotifBadgeText;
        GameObject m_CloseButton;
        UnityEngine.UI.Image m_PanelBackground;
        M3Toolbar m_Toolbar;
        readonly System.Collections.Generic.List<GameObject> m_ToolbarChildren = new();
        readonly System.Collections.Generic.List<GameObject> m_HiddenForPalm = new();

        struct BottomBarButtonEntry
        {
            public TMP_Text Label;
            public RectTransform Icon;
            public RectTransform Indicator;
            public float ExpandedIconY;
            public float ExpandedIndicatorY;
            public float LabelBaseAlpha;
        }

        struct BottomBarDividerEntry
        {
            public UnityEngine.UI.Image Image;
            public float BaseAlpha;
        }

        RectTransform m_ToolbarBatteryItem;
        TMP_Text m_ToolbarBatteryIcon;
        RectTransform m_BottomBarHitbox;
        VisionSurfaceEffect m_PanelGlassEffect;
        float m_PanelBackgroundBaseAlpha = 0.80f;
        float m_BottomBarExpand;
        float m_BottomBarExpandVel;
        float m_LastBottomBarHoverAt = float.NegativeInfinity;
        float m_OpenedAt;
        bool m_OutsideClickSubscribed;
        readonly List<CanvasGroup> m_ToolbarItemGroups = new();
        readonly List<BottomBarButtonEntry> m_BottomBarButtons = new();
        readonly List<BottomBarDividerEntry> m_BottomBarDividers = new();
        static readonly List<RectTransform> s_AvoidancePanels = new();

        // The panel's heading around the user, in degrees, whether it's turning to catch up and how fast,
        // and where the head is taken to be, following it smoothly.
        float m_PanelYaw;
        float m_PanelPitchOffset;
        float m_Distance = M3Theme.k_OverlayDistance;
        bool m_Following;
        bool m_WatchGrabbed;
        float m_YawSpeed;
        Vector3 m_Center;
        Vector3 m_CenterVelocity;
        // Whether PinchSensor's image is upright, as the hand shows it: +1 upright, -1 upside down. A
        // safeguard for a camera that turns its image without saying so: turning doesn't change the
        // palm test, only where the button goes. (The iPhone's image was mirrored instead, which
        // PinchSensor now corrects.)
        float m_UprightVote;
        bool m_LoggedUpright;
        RectTransform m_LookDownButton;
        M3Button m_LookDownAppsBtn;
        M3Button m_LookDownRecenterBtn;
        M3Button m_LookDownStowBtn;
        M3Button m_LookDownExtraBtn;
        bool m_LookDownShown;
        float m_LookDownYaw;

        RectTransform m_LookUpBar;
        CanvasGroup m_LookUpCanvasGroup;
        VisionSurfaceEffect m_LookUpGlassEffect;
        RectTransform m_LookUpHitbox;
        RectTransform m_LookUpClockGroup;
        RectTransform m_LookUpBatteryGroup;
        RectTransform m_LookUpIconsGroup;
        CanvasGroup m_LookUpIconsCanvasGroup;
        TMP_Text m_LookUpClockText;
        TMP_Text m_LookUpBatteryIcon;
        TMP_Text m_LookUpBatteryText;
        RectTransform m_LookUpRecGroup;
        CanvasGroup m_LookUpRecCanvasGroup;
        UnityEngine.UI.Image m_LookUpRecDot;
        TMP_Text m_LookUpRecTimeText;
        RectTransform m_LookUpRecControlsPill;
        CanvasGroup m_LookUpRecControlsGroup;
        M3Button m_LookUpRecPauseBtn;
        M3Button m_LookUpRecStopBtn;
        int m_LastRecSeconds = -1;
        M3Button m_LookUpAppsBtn;
        M3Button m_LookUpEnvBtn;
        M3Button m_LookUpEnvNextBtn;
        M3Button m_LookUpTorchBtn;
        M3Button m_LookUpCleanBtn;
        M3Button m_LookUpNotifBtn;
        M3Button m_LookUpControlCenterBtn;
        GameObject m_LookUpNotifBadge;
        TMP_Text m_LookUpNotifBadgeText;
        RectTransform m_LookUpNotifDot;
        UnityEngine.UI.Image m_LookUpNotifDotGlow;
        RectTransform m_LookUpRestNotifDot;
        UnityEngine.UI.Image m_LookUpRestNotifDotGlow;
        bool m_LookUpShown;
        float m_LookUpYaw;
        bool m_LookUpFollowing;
        float m_LookUpYawSpeed;
        float m_LookUpExpandedWidth = 540f;
        float m_CurrentLookUpPitchDeg = k_LookUpBarPitchDeg;
        float m_TargetLookUpPitchDeg = k_LookUpBarPitchDeg;
        float m_PillExpand;
        float m_PillExpandVel;
        float m_LastPillHoverAt = float.NegativeInfinity;
        int m_LookUpLayer = -1;
        GazePointer m_CachedGaze;

        Quaternion m_PalmRot = Quaternion.identity;
        bool m_HasPalmRot;
        int m_LastClockMinute = -1;
        int m_LastBatteryPercent = -2;
        float m_LastBatteryLevel = -1f;
        bool m_LastBatteryCharging;
        float m_NextBatteryPollAt;

        static string s_ExtraLookDownIcon;
        static System.Action s_ExtraLookDownAction;

        // Optional scene-specific callback kept for legacy callers; global Recenter targets PhoneApps only.
        public static System.Action RecenterAction { get; set; }
        // Registered by PhoneAppsDemo so Recenter only arranges open phone app windows.
        public static System.Action PhoneAppsRecenterAction { get; set; }

        // Optional provider supplying locked head yaw from an already-docked look-up notification banner.
        public static System.Func<float?> PreferredLookUpYawProvider { get; set; }
        public static bool IsLookUpBarShown => s_Instance != null && s_Instance.m_LookUpShown;
        public static float LookUpBarYaw => s_Instance != null ? s_Instance.m_LookUpYaw : 0f;
        public static Vector3 LookUpBarWorldPosition =>
            s_Instance != null && s_Instance.m_LookUpBar != null ? s_Instance.m_LookUpBar.position : Vector3.zero;
        public static bool HasLookUpBar => s_Instance != null && s_Instance.m_LookUpBar != null;

        public static void RecenterAllGlobal()
        {
            if (s_Instance != null)
                s_Instance.TriggerRecenterAll();
            else
                PhoneAppsRecenterAction?.Invoke();
        }

        // Suppresses the palm Home gear/menu and normal look-down/look-up bars during VR SBS fullscreen mode.
        public static bool SuppressForFullscreen { get; set; }
        public static System.Action FullscreenExitAction { get; set; }

        public bool IsOpen => m_Panel != null && M3Fade.IsShown(m_Panel.gameObject);
        public bool IsPalmMode => m_PalmMode;
        public RectTransform PalmMenu => m_PalmMenu;
        public M3Button PalmAppsButton => m_PalmAppsBtn;
        public M3Button PalmNotifButton => m_PalmNotifBtn;
        public M3Button PalmControlCenterButton => m_PalmControlCenterBtn;
        public M3Button PalmEnvButton => m_PalmEnvBtn;
        public RectTransform LookUpRecGroup => m_LookUpRecGroup;
        public UnityEngine.UI.Image LookUpRecDot => m_LookUpRecDot;
        public TMP_Text LookUpRecTimeText => m_LookUpRecTimeText;
        public RectTransform LookUpRecControlsPill => m_LookUpRecControlsPill;
        public M3Button LookUpRecPauseBtn => m_LookUpRecPauseBtn;
        public M3Button LookUpRecStopBtn => m_LookUpRecStopBtn;
        public RectTransform LookUpBatteryGroup => m_LookUpBatteryGroup;
        public TMP_Text LookUpBatteryIcon => m_LookUpBatteryIcon;
        public TMP_Text LookUpBatteryText => m_LookUpBatteryText;
        public GameObject LookUpNotifDot => m_LookUpNotifDot != null ? m_LookUpNotifDot.gameObject : null;
        public GameObject LookUpRestNotifDot => m_LookUpRestNotifDot != null ? m_LookUpRestNotifDot.gameObject : null;
        public RectTransform ToolbarBatteryItem => m_ToolbarBatteryItem;
        public GameObject CloseButtonObject => m_CloseButton;
        public float BottomBarExpand => m_BottomBarExpand;
        public float CurrentLookUpPitchDeg => m_CurrentLookUpPitchDeg;

        // Whether the panel is open, for PinchRouter: demos don't take pinches meanwhile.
        public static bool IsPanelOpen => s_Instance != null && s_Instance.IsOpen;

        // The panel opened (true) or closed (false). A demo can pause while it's open, as Orb Rush does.
        public event System.Action<bool> OpenChanged;
        // Fired when opening the palm pops the miniature vertical smartphone Home/Apps onto the user's hand.
        public event System.Action PalmOpened;
        // Fired whenever switching between vertical smartphone palm mode (true) and horizontal floating mode (false).
        public event System.Action<bool> PalmModeChanged;

        void Awake()
        {
            s_Instance = this;
            CaptureNormalScales();
            m_Panel.gameObject.SetActive(false);
            m_Button.gameObject.SetActive(false);
            if (m_Above != null)
                FloatingWindowHandle.Exclude(m_Above);
            if (m_Panel != null)
                FloatingWindowHandle.Exclude(m_Panel);
            BuildDetachButton();
            BuildPalmMenu();
            BuildLookDownButton();
            BuildLookUpBar();
            UiRenderQueue.ApplyRecursive(m_Panel, UiRenderQueue.k_PalmOverlayQueue);
            UiRenderQueue.ApplyRecursive(m_Button, UiRenderQueue.k_PalmOverlayQueue);
        }

        public void BuildPalmMenu()
        {
            if (m_PalmMenu != null)
                return;

            m_PalmMenu = M3.Canvas("Palm Quick Menu", null, new Vector2(k_PalmMenuWidth, k_PalmMenuHeight), 0.4f,
                M3Theme.SurfaceContainerHigh, M3Theme.k_ShapePanel, style: VisionSurfaceStyle.Frosted);
            m_PalmMenu.gameObject.AddComponent<GazeCanvas>();
            FloatingWindowHandle.Exclude(m_PalmMenu);
            if (gameObject.scene.IsValid() && m_PalmMenu.gameObject.scene != gameObject.scene)
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(m_PalmMenu.gameObject, gameObject.scene);

            const float btnSize = 52f;
            const float colX = 46f;
            const float topBtnY = 44f;
            const float botBtnY = -34f;
            const float labelOffset = 38f;

            m_PalmAppsBtn = M3.IconButton("Apps", m_PalmMenu, "apps", M3Button.Variant.Filled,
                new Vector2(-colX, topBtnY), OnPalmAppsClicked, btnSize);
            AddPalmMenuLabel("Apps Label", new Vector2(-colX, topBtnY - labelOffset), "Apps");

            m_PalmNotifBtn = M3.IconButton("Notifiche", m_PalmMenu, "notifications", M3Button.Variant.Tonal,
                new Vector2(colX, topBtnY), OnPalmNotifClicked, btnSize);
            AddPalmMenuLabel("Notifiche Label", new Vector2(colX, topBtnY - labelOffset), "Notifiche");

            var badgeImg = M3.Surface("Palm Unread Badge", (RectTransform)m_PalmNotifBtn.transform,
                new Vector2(18f, 18f), new Vector2(20f, 20f), new Color(0.92f, 0.24f, 0.28f, 0.98f),
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy);
            m_PalmNotifBadgeText = M3.Text("Count", badgeImg.rectTransform, "", M3Theme.Type.LabelLarge,
                Vector2.zero, new Vector2(20f, 20f), Color.white, TextAlignmentOptions.Center);
            m_PalmNotifBadgeText.fontSize = 10.5f;
            m_PalmNotifBadge = badgeImg.gameObject;
            m_PalmNotifBadge.SetActive(false);

            m_PalmControlCenterBtn = M3.SpriteIconButton("Controllo", m_PalmMenu, M3Shapes.ControlCenterSwitches,
                M3Button.Variant.Tonal, new Vector2(-colX, botBtnY), OnPalmControlCenterClicked, btnSize);
            AddPalmMenuLabel("Controllo Label", new Vector2(-colX, botBtnY - labelOffset), "Controllo");

            m_PalmEnvBtn = M3.IconButton("Ambienti", m_PalmMenu, "landscape", M3Button.Variant.Tonal,
                new Vector2(colX, botBtnY), OnPalmEnvClicked, btnSize);
            AddPalmMenuLabel("Ambienti Label", new Vector2(colX, botBtnY - labelOffset), "Ambienti");

            UiRenderQueue.ApplyRecursive(m_PalmMenu, UiRenderQueue.k_PalmOverlayQueue);
            m_PalmMenu.gameObject.SetActive(false);
        }

        void AddPalmMenuLabel(string objName, Vector2 pos, string labelText)
        {
            var txt = M3.Text(objName, m_PalmMenu, labelText, M3Theme.Type.LabelLarge,
                pos, new Vector2(86f, 20f), M3Theme.OnSurface, TextAlignmentOptions.Center);
            txt.fontSize = 11.5f;
            txt.textWrappingMode = TextWrappingModes.NoWrap;
        }

        public void OnPalmAppsClicked()
        {
            ClosePalmMenu();
            if (SettingsPanelHub.IsControlCenterOpen)
                SettingsPanelHub.ToggleControlCenter();
            if (SettingsPanelHub.IsNotificationCenterOpen)
                SettingsPanelHub.ToggleNotificationCenter();
            if (SettingsPanelHub.IsCleanConfirmOpen)
                SettingsPanelHub.RequestCleanSpace();
            SettingsPanelHub.OpenApps();
        }

        public void OnPalmNotifClicked()
        {
            ClosePalmMenu();
            SettingsPanelHub.OpenNotificationCenter();
        }

        public void OnPalmControlCenterClicked()
        {
            ClosePalmMenu();
            SettingsPanelHub.OpenControlCenter();
        }

        public void OnPalmEnvClicked()
        {
            ClosePalmMenu();
            if (SettingsPanelHub.IsControlCenterOpen)
                SettingsPanelHub.ToggleControlCenter();
            if (SettingsPanelHub.IsNotificationCenterOpen)
                SettingsPanelHub.ToggleNotificationCenter();
            if (SettingsPanelHub.IsCleanConfirmOpen)
                SettingsPanelHub.RequestCleanSpace();
            SettingsPanelHub.OpenEnvironments();
        }

        void CaptureNormalScales()
        {
            if (m_CapturedNormalScale)
                return;
            m_NormalPanelScale = NormalScaleOf(m_Panel);
            m_CapturedNormalScale = true;
        }

        static Vector3 NormalScaleOf(RectTransform panel)
        {
            if (panel == null)
                return Vector3.one;
            var dist = panel.TryGetComponent<M3Canvas>(out var canvas) ? canvas.Distance : M3Theme.k_OverlayDistance;
            return Vector3.one * M3Theme.DpToMeters(1f, dist);
        }

        void BuildDetachButton()
        {
            if (m_Panel == null)
                return;
            m_PanelBackground = m_Panel.GetComponent<UnityEngine.UI.Image>();
            m_Toolbar = m_Panel.GetComponent<M3Toolbar>();
            m_ToolbarChildren.Clear();
            for (var i = 0; i < m_Panel.childCount; i++)
            {
                var child = m_Panel.GetChild(i);
                if (child == m_Above)
                    continue;
                if (child.name == "Close")
                {
                    m_CloseButton = child.gameObject;
                    continue;
                }
                m_ToolbarChildren.Add(child.gameObject);
            }
            // Centered cleanly at (0, 0) on m_Panel while in vertical smartphone palm mode
            // (directly underneath the smartphone bottom edge), flanked by quick Torcia & Riordina toggles.
            m_PalmTorchButton = M3.IconButton("Palm Torch", m_Panel, "flashlight_on", M3Button.Variant.Tonal,
                new Vector2(-114f, 0f), () => TorchManager.ToggleGlobal(), 46f);
            m_PalmTorchButton.gameObject.SetActive(false);

            m_DetachButton = M3.Button("Detach To Floating", m_Panel, "Fluttuante", M3Button.Variant.Filled,
                Vector2.zero, DetachToFloating, "open_in_new", 164f);
            m_DetachButton.gameObject.SetActive(false);

            m_PalmReorderButton = M3.IconButton("Palm Reorder", m_Panel, "swap_horiz", M3Button.Variant.Tonal,
                new Vector2(114f, 0f), () => SettingsPanelHub.ToggleReorder(), 46f);
            m_PalmReorderButton.gameObject.SetActive(false);

            BuildTrashBar();

            M3LocalizedText.AttachToHierarchy(m_Panel);

            if (m_CloseButton != null)
                m_CloseButton.SetActive(false);
            SetupBottomBarVisualsAndBattery();
        }

        public static RectTransform ActiveTrashBarRect =>
            s_Instance != null && s_Instance.IsTrashBarShown ? s_Instance.m_TrashBarRoot : null;

        public bool IsTrashBarShown =>
            m_TrashBarRoot != null && m_TrashBarRoot.gameObject.activeInHierarchy;

        void BuildTrashBar()
        {
            if (m_Panel == null || m_TrashBarRoot != null)
                return;
            var red = new Color(0.84f, 0.19f, 0.22f, 0.96f);
            m_TrashBarButton = M3.Button("Bottom Trash Bin", m_Panel, "Elimina", M3Button.Variant.Filled,
                Vector2.zero, SettingsPanelHub.RequestTrashDrop, "delete", 224f);
            m_TrashBarRoot = m_TrashBarButton.GetComponent<RectTransform>();
            m_TrashBarBg = m_TrashBarButton.GetComponent<UnityEngine.UI.Image>();
            if (m_TrashBarBg != null)
                m_TrashBarBg.color = red;
            m_TrashBarRoot.gameObject.SetActive(false);
        }

        void SyncTrashBarState()
        {
            if (m_Panel == null)
                return;
            var showTrash = !m_PalmMode && SettingsPanelHub.IsTrashBarActive;
            if (m_TrashBarRoot != null)
                m_TrashBarRoot.gameObject.SetActive(showTrash);

            var hideToolbar = m_PalmMode || showTrash;
            if (m_PanelBackground != null)
                m_PanelBackground.enabled = !hideToolbar;
            SetToolbarHiddenForPalm(hideToolbar);
            if (m_Toolbar != null)
            {
                m_Toolbar.enabled = !hideToolbar;
                if (!hideToolbar)
                    m_Toolbar.Layout();
            }
            if (showTrash)
            {
                m_Panel.sizeDelta = new Vector2(232f, 68f);
                ApplyTrashHoverVisuals(SettingsPanelHub.IsTrashHovered, immediate: false);
            }
            else if (!m_PalmMode)
            {
                ApplyBottomBarVisuals(m_BottomBarExpand);
            }
        }

        void OnTrashBarActiveChanged(bool _) => SyncTrashBarState();

        void OnTrashHoveredChanged(bool hovered) => ApplyTrashHoverVisuals(hovered, immediate: false);

        void ApplyTrashHoverVisuals(bool hovered, bool immediate)
        {
            if (m_TrashBarBg != null)
            {
                m_TrashBarBg.color = hovered
                    ? new Color(0.95f, 0.22f, 0.25f, 1f)
                    : new Color(0.84f, 0.19f, 0.22f, 0.96f);
            }
            if (immediate && m_TrashBarRoot != null)
            {
                m_TrashBarScale = hovered ? 1.14f : 1f;
                m_TrashBarRoot.localScale = Vector3.one * m_TrashBarScale;
            }
        }

        public static float ComputeBottomBarOpacity(float expand01) =>
            Mathf.Lerp(k_BottomBarRestOpacity, k_BottomBarExpandedOpacity, Mathf.Clamp01(expand01));

        void SetupBottomBarVisualsAndBattery()
        {
            if (m_Panel == null)
                return;

            m_PanelGlassEffect = m_Panel.GetComponent<VisionSurfaceEffect>();
            if (m_PanelBackground != null)
                m_PanelBackgroundBaseAlpha = m_PanelBackground.color.a > 0.05f ? m_PanelBackground.color.a : 0.80f;

            if (m_ToolbarClockText != null)
            {
                var clkRt = m_ToolbarClockText.rectTransform;
                clkRt.anchoredPosition = Vector2.zero;
                clkRt.sizeDelta = new Vector2(64f, 26f);
            }

            if (m_ToolbarBatteryText != null && m_Toolbar != null && m_ToolbarBatteryItem == null)
            {
                m_ToolbarBatteryItem = M3.Group("Battery", m_Panel, Vector2.zero, new Vector2(68f, 56f));
                m_ToolbarBatteryIcon = M3.Icon("Battery Icon", m_ToolbarBatteryItem, "battery_std", 15f,
                    new Vector2(-19f, 0f), M3Theme.OnSurfaceVariant);
                var batRt = m_ToolbarBatteryText.rectTransform;
                batRt.SetParent(m_ToolbarBatteryItem, false);
                batRt.anchoredPosition = new Vector2(11f, 0f);
                batRt.sizeDelta = new Vector2(44f, 24f);

                var rightDiv = M3.Surface("Divider 4", m_Panel, new Vector2(0f, 2f), new Vector2(1f, 30f),
                    M3Theme.OutlineVariant, 0f, raycastTarget: false, style: VisionSurfaceStyle.Pure);
                m_Toolbar.AppendItem(m_ToolbarBatteryItem, 4, rightDiv);
                m_ToolbarChildren.Add(m_ToolbarBatteryItem.gameObject);
                m_ToolbarChildren.Add(rightDiv.gameObject);
            }

            if (m_BottomBarHitbox == null)
            {
                var hit = M3.Surface("Bottom Hover Hitbox", m_Panel, Vector2.zero,
                    m_Panel.sizeDelta + new Vector2(28f, 28f), Color.clear,
                    M3Theme.k_ShapeFull, raycastTarget: true, style: VisionSurfaceStyle.Pure);
                m_BottomBarHitbox = hit.rectTransform;
                m_BottomBarHitbox.SetAsFirstSibling();
                m_ToolbarChildren.Add(m_BottomBarHitbox.gameObject);
            }

            m_ToolbarItemGroups.Clear();
            m_BottomBarButtons.Clear();
            m_BottomBarDividers.Clear();
            if (m_Toolbar != null)
            {
                var items = m_Toolbar.Items;
                if (items != null)
                {
                    for (var i = 0; i < items.Length; i++)
                    {
                        var item = items[i];
                        if (item == null)
                            continue;
                        var cg = item.GetComponent<CanvasGroup>();
                        if (cg == null)
                            cg = item.gameObject.AddComponent<CanvasGroup>();
                        m_ToolbarItemGroups.Add(cg);

                        var labelTf = item.Find("Label");
                        var iconTf = item.Find("Icon") as RectTransform;
                        var indicatorTf = item.Find("Indicator") as RectTransform;
                        if (labelTf != null || iconTf != null || indicatorTf != null)
                        {
                            var labelTmp = labelTf != null ? labelTf.GetComponent<TMP_Text>() : null;
                            m_BottomBarButtons.Add(new BottomBarButtonEntry
                            {
                                Label = labelTmp,
                                Icon = iconTf,
                                Indicator = indicatorTf,
                                ExpandedIconY = iconTf != null ? iconTf.anchoredPosition.y : 10f,
                                ExpandedIndicatorY = indicatorTf != null ? indicatorTf.anchoredPosition.y : 10f,
                                LabelBaseAlpha = labelTmp != null ? labelTmp.color.a : 1f,
                            });
                        }
                    }
                }

                var divs = m_Toolbar.Dividers;
                if (divs != null)
                {
                    for (var i = 0; i < divs.Length; i++)
                    {
                        if (divs[i] == null)
                            continue;
                        m_BottomBarDividers.Add(new BottomBarDividerEntry
                        {
                            Image = divs[i],
                            BaseAlpha = divs[i].color.a > 0.01f ? divs[i].color.a : 0.25f,
                        });
                    }
                }
            }

            ApplyBottomBarVisuals(0f);
        }

        public void RefreshBottomBarVisualsForTesting(float expand01)
        {
            m_BottomBarExpand = Mathf.Clamp01(expand01);
            ApplyBottomBarVisuals(m_BottomBarExpand);
        }

        void ApplyBottomBarVisuals(float expand01)
        {
            if (m_Panel == null || m_PalmMode || IsTrashBarShown)
                return;

            var clamped = Mathf.Clamp01(expand01);
            if (m_Toolbar != null)
            {
                m_Toolbar.SetMetrics(
                    Mathf.Lerp(k_BottomBarRestItemWidth, k_BottomBarExpandedItemWidth, clamped),
                    Mathf.Lerp(k_BottomBarRestPadding, k_BottomBarExpandedPadding, clamped),
                    Mathf.Lerp(k_BottomBarRestDividerGap, k_BottomBarExpandedDividerGap, clamped));
            }

            var barH = Mathf.Lerp(k_BottomBarRestHeight, k_BottomBarExpandedHeight, clamped);
            m_Panel.sizeDelta = new Vector2(m_Panel.sizeDelta.x, barH);

            var opacity = ComputeBottomBarOpacity(clamped);
            if (m_PanelBackground != null && m_PanelBackground.enabled)
            {
                var bgc = m_PanelBackground.color;
                bgc.a = Mathf.Lerp(k_BottomBarRestOpacity, m_PanelBackgroundBaseAlpha, clamped);
                m_PanelBackground.color = bgc;
            }
            if (m_PanelGlassEffect != null)
            {
                m_PanelGlassEffect.RimStrength = Mathf.Lerp(0.48f, 1.35f, clamped);
                m_PanelGlassEffect.SheenStrength = Mathf.Lerp(0.45f, 1.05f, clamped);
            }

            for (var i = 0; i < m_ToolbarItemGroups.Count; i++)
            {
                var cg = m_ToolbarItemGroups[i];
                if (cg != null)
                    cg.alpha = opacity;
            }

            var divScale = opacity / k_BottomBarExpandedOpacity;
            for (var i = 0; i < m_BottomBarDividers.Count; i++)
            {
                var d = m_BottomBarDividers[i];
                if (d.Image == null)
                    continue;
                var c = d.Image.color;
                c.a = d.BaseAlpha * divScale;
                d.Image.color = c;
            }

            var labelAlpha = Mathf.Clamp01((clamped - 0.25f) / 0.75f);
            for (var i = 0; i < m_BottomBarButtons.Count; i++)
            {
                var b = m_BottomBarButtons[i];
                if (b.Label != null)
                {
                    b.Label.gameObject.SetActive(labelAlpha > 0.02f);
                    var lc = b.Label.color;
                    lc.a = b.LabelBaseAlpha * labelAlpha;
                    b.Label.color = lc;
                }
                if (b.Icon != null)
                {
                    var p = b.Icon.anchoredPosition;
                    p.y = Mathf.Lerp(0f, b.ExpandedIconY, clamped);
                    b.Icon.anchoredPosition = p;
                }
                if (b.Indicator != null)
                {
                    var p = b.Indicator.anchoredPosition;
                    p.y = Mathf.Lerp(0f, b.ExpandedIndicatorY, clamped);
                    b.Indicator.anchoredPosition = p;
                }
            }

            if (m_BottomBarHitbox != null)
                m_BottomBarHitbox.sizeDelta = m_Panel.sizeDelta + new Vector2(28f, 28f);
        }

        bool IsGazeOnBottomBar(GameObject target)
        {
            if (target == null || m_Panel == null)
                return false;
            var tr = target.transform;
            if (m_Above != null && tr.IsChildOf(m_Above))
                return false;
            return tr.IsChildOf(m_Panel);
        }

        void SubscribeOutsideClose(bool subscribe)
        {
            if (m_OutsideClickSubscribed == subscribe)
                return;
            m_OutsideClickSubscribed = subscribe;
            if (subscribe)
            {
                GazePointer.EmptySpaceClicked += OnOutsidePanelEmptyClick;
                GazePointer.AnyTriggerDown += OnAnyTriggerWhilePanelOpen;
            }
            else
            {
                GazePointer.EmptySpaceClicked -= OnOutsidePanelEmptyClick;
                GazePointer.AnyTriggerDown -= OnAnyTriggerWhilePanelOpen;
            }
        }

        void OnOutsidePanelEmptyClick()
        {
            if (!IsOpen || m_PalmMode)
                return;
            if (Time.unscaledTime - m_OpenedAt < k_OutsideCloseGuardSeconds)
                return;
            Close();
        }

        void OnAnyTriggerWhilePanelOpen()
        {
            if (!IsOpen || m_PalmMode || WatchGrabController.IsBusy)
                return;
            if (Time.unscaledTime - m_OpenedAt < k_OutsideCloseGuardSeconds)
                return;
            if (SettingsPanelHub.IsControlCenterOpen || SettingsPanelHub.IsNotificationCenterOpen ||
                SettingsPanelHub.IsCleanConfirmOpen || SettingsPanelHub.IsCoolingConfirmOpen)
                return;
            var target = m_CachedGaze != null ? m_CachedGaze.Target : null;
            if (target == null)
                return;
            if (IsOnPanel(target) || IsLookUpTarget(target) || target.name.Contains("EnvSearch", StringComparison.OrdinalIgnoreCase))
                return;
            Close();
        }

        void BuildLookDownButton()
        {
            m_LookDownButton = M3.Canvas("Look Down Apps Button", null, new Vector2(226f, 72f), k_LookDownButtonDistance,
                M3Theme.SurfaceContainerHigh, M3Theme.k_ShapeFull);
            m_LookDownButton.gameObject.AddComponent<GazeCanvas>();
            FloatingWindowHandle.Exclude(m_LookDownButton);
            m_LookDownAppsBtn = M3.IconButton("Apps", m_LookDownButton, "apps", M3Button.Variant.Filled,
                new Vector2(-68f, 0f), OnLookDownAppsClicked, 54f);
            m_LookDownRecenterBtn = M3.IconButton("Recenter All", m_LookDownButton, "my_location", M3Button.Variant.Tonal,
                Vector2.zero, OnLookDownRecenterClicked, 54f);
            m_LookDownStowBtn = M3.IconButton("Stow Floating", m_LookDownButton, "visibility_off", M3Button.Variant.Tonal,
                new Vector2(68f, 0f), OnLookDownStowClicked, 54f);
            m_LookDownExtraBtn = M3.IconButton("Extra", m_LookDownButton, "keyboard", M3Button.Variant.Tonal,
                new Vector2(136f, 0f), OnLookDownExtraClicked, 54f);
            m_LookDownExtraBtn.gameObject.SetActive(false);
            RefreshLookDownLayout();
            UiRenderQueue.ApplyRecursive(m_LookDownButton, UiRenderQueue.k_PalmOverlayQueue);
            m_LookDownButton.gameObject.SetActive(false);
        }

        public static void StepDynamicPillSpring(ref float value, ref float velocity, float target, float dt,
            float stiffness = 220f, float damping = 22f)
        {
            var remaining = Mathf.Max(0f, dt);
            while (remaining > 0f)
            {
                var step = Mathf.Min(remaining, 1f / 120f);
                var force = (target - value) * stiffness - velocity * damping;
                velocity += force * step;
                value += velocity * step;
                remaining -= step;
            }
        }

        public static float ComputeDynamicPillOpacity(float expand01, bool cinemaMode = false)
        {
            var rest = cinemaMode ? k_PillCinemaRestOpacity : k_PillRestOpacity;
            return Mathf.Lerp(rest, k_PillExpandedOpacity, Mathf.Clamp01(expand01));
        }

        public static float ComputePillRestWidth(bool recordingActive) =>
            recordingActive ? k_PillRestRecordingWidth : k_PillRestWidth;

        public static float ComputeRecordingDotAlpha(bool paused, float unscaledTime)
        {
            if (paused)
                return 0.95f;
            return 0.22f + 0.78f * (0.5f + 0.5f * Mathf.Sin(unscaledTime * Mathf.PI * 2f));
        }

        public static float ComputeLowBatteryPulse(float batteryLevel01, bool charging, float unscaledTime)
        {
            if (charging || batteryLevel01 < 0f || batteryLevel01 >= k_LowBatteryThreshold)
                return 0f;
            var phase = Mathf.Repeat(unscaledTime, k_LowBatteryPulsePeriodSeconds);
            if (phase >= 0.75f)
                return 0f;
            return Mathf.Sin((phase / 0.75f) * Mathf.PI);
        }

        public static void ComputeDynamicPillHitbox(Vector2 pillSize, bool expanded, out Vector2 hitboxSize, out Vector2 hitboxOffset,
            bool recordingActive = false)
        {
            if (expanded)
            {
                var extraDown = recordingActive ? 66f : 0f;
                hitboxSize = pillSize + new Vector2(44f, 68f + extraDown);
                hitboxOffset = new Vector2(0f, -22f - extraDown * 0.5f);
            }
            else
            {
                hitboxSize = pillSize + new Vector2(24f, 24f);
                hitboxOffset = Vector2.zero;
            }
        }

        void BuildLookUpBar()
        {
            var topBarSurface = M3Theme.WithAlpha(M3Theme.SurfaceContainerHigh, 0.92f);
            m_LookUpBar = M3.Canvas("Look Up Quick Bar", null, new Vector2(k_PillRestWidth, k_PillRestHeight),
                k_LookUpBarDistance, topBarSurface, M3Theme.k_ShapeFull);
            if (m_LookUpBar.TryGetComponent<M3Fade>(out var fade))
                fade.enabled = false;
            m_LookUpCanvasGroup = m_LookUpBar.GetComponent<CanvasGroup>();
            if (m_LookUpCanvasGroup == null)
                m_LookUpCanvasGroup = m_LookUpBar.gameObject.AddComponent<CanvasGroup>();
            m_LookUpGlassEffect = m_LookUpBar.GetComponent<VisionSurfaceEffect>();
            m_LookUpBar.gameObject.AddComponent<GazeCanvas>();
            FloatingWindowHandle.Exclude(m_LookUpBar);

            // Invisible gaze attraction / anti-frustration hysteresis hitbox (grows downward when expanded).
            var hitImg = M3.Surface("Hover Hitbox", m_LookUpBar, Vector2.zero,
                new Vector2(k_PillRestWidth + 24f, k_PillRestHeight + 24f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: true, style: VisionSurfaceStyle.Pure);
            m_LookUpHitbox = hitImg.rectTransform;
            m_LookUpHitbox.SetAsFirstSibling();

            // Left edge: live clock ("10:24").
            m_LookUpClockGroup = M3.Group("Clock", m_LookUpBar, new Vector2(-40f, 0f), new Vector2(72f, 36f));
            m_LookUpClockText = M3.Text("Clock Time", m_LookUpClockGroup, DateTime.Now.ToString("HH:mm"),
                M3Theme.Type.TitleMedium, Vector2.zero, new Vector2(70f, 28f), M3Theme.OnSurface, TextAlignmentOptions.Center);
            m_LookUpClockText.fontSize = 18.5f;
            m_LookUpClockText.textWrappingMode = TextWrappingModes.NoWrap;

            // Right edge: battery icon + percentage ("84%").
            m_LookUpBatteryGroup = M3.Group("Battery", m_LookUpBar, new Vector2(40f, 0f), new Vector2(76f, 36f));
            m_LookUpBatteryIcon = M3.Icon("Battery Icon", m_LookUpBatteryGroup, "battery_std", 16f,
                new Vector2(-21f, 0f), M3Theme.OnSurfaceVariant);
            m_LookUpBatteryText = M3.Text("Battery Level", m_LookUpBatteryGroup, "", M3Theme.Type.LabelLarge,
                new Vector2(11f, 0f), new Vector2(48f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            m_LookUpBatteryText.fontSize = 14.5f;
            m_LookUpBatteryText.textWrappingMode = TextWrappingModes.NoWrap;

            // Center action icons: fade & scale smoothly in during hover/gaze expansion.
            m_LookUpIconsGroup = M3.Group("Center Icons", m_LookUpBar, Vector2.zero, new Vector2(400f, 56f));
            m_LookUpIconsCanvasGroup = m_LookUpIconsGroup.gameObject.AddComponent<CanvasGroup>();
            m_LookUpIconsCanvasGroup.alpha = 0f;
            m_LookUpIconsCanvasGroup.interactable = false;
            m_LookUpIconsCanvasGroup.blocksRaycasts = false;
            m_LookUpIconsGroup.localScale = Vector3.one * 0.45f;

            m_LookUpAppsBtn = M3.IconButton("Apps", m_LookUpIconsGroup, "apps", M3Button.Variant.Filled,
                Vector2.zero, OnLookUpAppsClicked, 48f);
            m_LookUpEnvBtn = M3.IconButton("Ambienti", m_LookUpIconsGroup, "landscape", M3Button.Variant.Tonal,
                Vector2.zero, OnLookUpEnvClicked, 48f);
            m_LookUpEnvNextBtn = M3.IconButton("Esci dall'ambiente", m_LookUpIconsGroup, "view_in_ar", M3Button.Variant.Tonal,
                Vector2.zero, OnLookUpEnvExitClicked, 48f);
            m_LookUpEnvNextBtn.gameObject.SetActive(false);
            m_LookUpTorchBtn = M3.IconButton("Torcia", m_LookUpIconsGroup, "flashlight_on", M3Button.Variant.Tonal,
                Vector2.zero, OnLookUpTorchClicked, 48f);
            m_LookUpCleanBtn = M3.IconButton("Pulisci", m_LookUpIconsGroup, "delete", M3Button.Variant.Tonal,
                Vector2.zero, OnLookUpCleanClicked, 48f);
            m_LookUpNotifBtn = M3.IconButton("Notifiche", m_LookUpIconsGroup, "notifications", M3Button.Variant.Tonal,
                Vector2.zero, OnLookUpNotifClicked, 48f);

            var badgeImg = M3.Surface("Unread Badge", (RectTransform)m_LookUpNotifBtn.transform,
                new Vector2(16f, 16f), new Vector2(20f, 20f), new Color(1f, 0.27f, 0.23f, 0.98f),
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy);
            m_LookUpNotifBadgeText = M3.Text("Count", badgeImg.rectTransform, "", M3Theme.Type.LabelLarge,
                Vector2.zero, new Vector2(20f, 20f), Color.white, TextAlignmentOptions.Center);
            m_LookUpNotifBadgeText.fontSize = 11f;
            m_LookUpNotifBadge = badgeImg.gameObject;
            m_LookUpNotifBadge.SetActive(false);

            // Luminous unread dot beside the notifications bell icon.
            m_LookUpNotifDotGlow = M3.Surface("Luminous Notif Glow", (RectTransform)m_LookUpNotifBtn.transform,
                new Vector2(-17f, 15f), new Vector2(18f, 18f), new Color(0.28f, 0.84f, 1f, 0.42f),
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            m_LookUpNotifDot = m_LookUpNotifDotGlow.rectTransform;
            M3.Surface("Luminous Notif Core", m_LookUpNotifDot, Vector2.zero, new Vector2(9f, 9f),
                new Color(0.55f, 0.94f, 1f, 1f), M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            m_LookUpNotifDot.gameObject.SetActive(false);

            // Compact luminous unread dot visible directly on the resting Dynamic Pill.
            m_LookUpRestNotifDotGlow = M3.Surface("Rest Luminous Notif Glow", m_LookUpBar,
                new Vector2(0f, 17f), new Vector2(14f, 14f), new Color(0.28f, 0.84f, 1f, 0.45f),
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            m_LookUpRestNotifDot = m_LookUpRestNotifDotGlow.rectTransform;
            M3.Surface("Rest Luminous Notif Core", m_LookUpRestNotifDot, Vector2.zero, new Vector2(7f, 7f),
                new Color(0.60f, 0.95f, 1f, 1f), M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            m_LookUpRestNotifDot.gameObject.SetActive(false);

            m_LookUpControlCenterBtn = M3.SpriteIconButton("Control Center", m_LookUpIconsGroup,
                M3Shapes.ControlCenterSwitches, M3Button.Variant.Tonal, Vector2.zero, OnLookUpControlCenterClicked, 48f);

            // Center rest recording pill indicator (blinking red dot + elapsed MM:SS while recording).
            m_LookUpRecGroup = M3.Group("Recording Indicator", m_LookUpBar, Vector2.zero, new Vector2(92f, 34f));
            m_LookUpRecCanvasGroup = m_LookUpRecGroup.gameObject.AddComponent<CanvasGroup>();
            m_LookUpRecCanvasGroup.interactable = false;
            m_LookUpRecCanvasGroup.blocksRaycasts = false;
            m_LookUpRecDot = M3.Surface("Rec Dot", m_LookUpRecGroup, new Vector2(-28f, 0f), new Vector2(11f, 11f),
                new Color(1f, 0.20f, 0.20f, 1f), M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            m_LookUpRecTimeText = M3.Text("Rec Time", m_LookUpRecGroup, "00:00", M3Theme.Type.LabelLarge,
                new Vector2(11f, 0f), new Vector2(62f, 24f), new Color(1f, 0.92f, 0.92f, 1f), TextAlignmentOptions.Center);
            m_LookUpRecTimeText.fontSize = 14.5f;
            m_LookUpRecTimeText.textWrappingMode = TextWrappingModes.NoWrap;
            m_LookUpRecGroup.gameObject.SetActive(false);

            // Secondary floating recording pill displayed underneath when looking up during a recording.
            m_LookUpRecControlsPill = M3.Surface("Recording Controls Pill", m_LookUpBar, new Vector2(0f, -66f),
                new Vector2(128f, 56f), M3Theme.WithAlpha(M3Theme.SurfaceContainerHigh, 0.92f), M3Theme.k_ShapeFull,
                raycastTarget: true, style: VisionSurfaceStyle.Frosted).rectTransform;
            m_LookUpRecControlsGroup = m_LookUpRecControlsPill.gameObject.AddComponent<CanvasGroup>();
            m_LookUpRecPauseBtn = M3.IconButton("Pause Record", m_LookUpRecControlsPill, "pause", M3Button.Variant.Tonal,
                new Vector2(-29f, 0f), OnLookUpRecPauseClicked, 42f);
            m_LookUpRecStopBtn = M3.IconButton("Stop Record", m_LookUpRecControlsPill, "stop", M3Button.Variant.Tonal,
                new Vector2(29f, 0f), OnLookUpRecStopClicked, 42f);
            if (m_LookUpRecStopBtn.IconGraphic != null)
                m_LookUpRecStopBtn.IconGraphic.gameObject.SetActive(false);
            M3.Surface("Stop Square", (RectTransform)m_LookUpRecStopBtn.transform, Vector2.zero, new Vector2(18f, 18f),
                new Color(0.95f, 0.20f, 0.20f, 1f), 4f, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            m_LookUpRecControlsPill.gameObject.SetActive(false);

            RefreshLookUpLayout();
            ApplyDynamicPillVisuals(0f, expandedHitbox: false);
            UiRenderQueue.ApplyRecursive(m_LookUpBar, UiRenderQueue.k_PalmOverlayQueue);
            m_LookUpBar.gameObject.SetActive(false);
        }

        void OnLookUpRecPauseClicked()
        {
            ScreenRecorderController.TogglePauseGlobal();
            SyncRecordingVisuals();
        }

        void OnLookUpRecStopClicked()
        {
            ScreenRecorderController.StopGlobal();
            SyncRecordingVisuals();
        }

        // Registers an optional extra circular icon button beside Apps, Recenter & Stow when looking down
        // (e.g. a Keyboard toggle in Web Cinema).
        public static void SetLookDownExtra(string icon, System.Action onClick)
        {
            s_ExtraLookDownIcon = icon;
            s_ExtraLookDownAction = onClick;
            s_Instance?.RefreshLookDownLayout();
        }

        public static void ClearLookDownExtra()
        {
            s_ExtraLookDownIcon = null;
            s_ExtraLookDownAction = null;
            s_Instance?.RefreshLookDownLayout();
        }

        void RefreshLookDownLayout()
        {
            if (m_LookDownButton == null || m_LookDownAppsBtn == null || m_LookDownRecenterBtn == null ||
                m_LookDownStowBtn == null || m_LookDownExtraBtn == null)
                return;
            var hasExtra = s_ExtraLookDownAction != null && !string.IsNullOrEmpty(s_ExtraLookDownIcon);

            var active = new List<M3Button>
            {
                m_LookDownAppsBtn,
                m_LookDownRecenterBtn,
                m_LookDownStowBtn,
            };
            m_LookDownExtraBtn.gameObject.SetActive(hasExtra);
            if (hasExtra)
            {
                var iconTmp = m_LookDownExtraBtn.GetComponentInChildren<TMP_Text>(true);
                if (iconTmp != null)
                    iconTmp.text = M3Icons.Glyph(s_ExtraLookDownIcon);
                active.Add(m_LookDownExtraBtn);
            }

            const float step = 68f;
            var width = 22f + active.Count * step;
            m_LookDownButton.sizeDelta = new Vector2(width, 72f);
            var startX = -(active.Count - 1) * step * 0.5f;
            for (var i = 0; i < active.Count; i++)
                ((RectTransform)active[i].transform).anchoredPosition = new Vector2(startX + i * step, 0f);
            RefreshLookDownStowButton();
        }

        void RefreshLookUpLayout()
        {
            if (m_LookUpBar == null || m_LookUpIconsGroup == null || m_LookUpAppsBtn == null || m_LookUpEnvBtn == null ||
                m_LookUpEnvNextBtn == null || m_LookUpTorchBtn == null ||
                m_LookUpCleanBtn == null || m_LookUpNotifBtn == null || m_LookUpControlCenterBtn == null)
                return;

            var hasEnv = EnvironmentManager.IsIsolated;
            var active = new List<M3Button>
            {
                m_LookUpAppsBtn,
                m_LookUpEnvBtn,
            };
            m_LookUpEnvNextBtn.gameObject.SetActive(hasEnv);
            if (hasEnv)
                active.Add(m_LookUpEnvNextBtn);
            active.Add(m_LookUpTorchBtn);
            active.Add(m_LookUpCleanBtn);
            active.Add(m_LookUpNotifBtn);
            active.Add(m_LookUpControlCenterBtn);

            const float step = 54f;
            const float sidePadding = 196f;
            var iconsSpan = active.Count * step;
            m_LookUpIconsGroup.sizeDelta = new Vector2(iconsSpan, 56f);
            m_LookUpExpandedWidth = sidePadding + iconsSpan;

            var startX = -(active.Count - 1) * step * 0.5f;
            for (var i = 0; i < active.Count; i++)
                ((RectTransform)active[i].transform).anchoredPosition = new Vector2(startX + i * step, 0f);

            SyncQuickToggleStates();
        }

        void OnLookUpAppsClicked()
        {
            if (SettingsPanelHub.IsControlCenterOpen)
                SettingsPanelHub.ToggleControlCenter();
            if (SettingsPanelHub.IsNotificationCenterOpen)
                SettingsPanelHub.ToggleNotificationCenter();
            SettingsPanelHub.OpenApps();
        }

        void OnLookUpEnvClicked()
        {
            if (SettingsPanelHub.IsControlCenterOpen)
                SettingsPanelHub.ToggleControlCenter();
            if (SettingsPanelHub.IsNotificationCenterOpen)
                SettingsPanelHub.ToggleNotificationCenter();
            SettingsPanelHub.OpenEnvironments();
        }

        void OnLookUpEnvExitClicked()
        {
            EnvironmentManager.ExitEnvironmentGlobal();
            RefreshLookUpLayout();
        }

        void OnLookUpTorchClicked()
        {
            TorchManager.ToggleGlobal();
            SyncQuickToggleStates();
        }

        void OnLookUpCleanClicked()
        {
            if (SettingsPanelHub.IsControlCenterOpen)
                SettingsPanelHub.ToggleControlCenter();
            if (SettingsPanelHub.IsNotificationCenterOpen)
                SettingsPanelHub.ToggleNotificationCenter();
            SettingsPanelHub.RequestCleanSpace();
        }

        void OnLookUpNotifClicked() => SettingsPanelHub.ToggleNotificationCenter();

        void OnLookUpControlCenterClicked() => SettingsPanelHub.ToggleControlCenter();

        void RefreshLookDownStowButton()
        {
            if (m_LookDownStowBtn == null)
                return;
            var stowed = SpatialWindowAnchor.AreFloatingStowed;
            m_LookDownStowBtn.Selected = stowed;
            var iconTmp = m_LookDownStowBtn.GetComponentInChildren<TMPro.TMP_Text>(true);
            if (iconTmp != null)
                iconTmp.text = M3Icons.Glyph(stowed ? "visibility" : "visibility_off");
        }

        void OnLookDownStowClicked()
        {
            SpatialWindowAnchor.ToggleFloatingStowed();
            RefreshLookDownStowButton();
            ShowLookDown(false);
        }

        void OnLookDownAppsClicked()
        {
            ShowLookDown(false);
            Debug.Log("[Settings] Clicked look-down Apps button");
            SettingsPanelHub.OpenApps();
        }

        void OnLookDownRecenterClicked()
        {
            ShowLookDown(false);
            Debug.Log("[Settings] Clicked look-down Recenter All button");
            TriggerRecenterAll();
        }

        void TriggerRecenterAll()
        {
            WatchGrabController.Release();
            var gaze = m_Fusion != null ? m_Fusion.GetComponentInChildren<GazePointer>() : null;
            if (gaze != null)
                gaze.CursorAnglesDeg = Vector2.zero;

            if (IsOpen && m_Fusion != null)
            {
                m_PanelYaw = HeadYaw();
                m_PanelPitchOffset = 0f;
                m_Following = false;
                m_YawSpeed = 0f;
                m_Center = m_Fusion.transform.position;
                PlacePanel();
            }

            // Only recenter open Phone App windows; leave room paintings, objects, and other windows anchored.
            PhoneAppsRecenterAction?.Invoke();
        }

        void RecenterActiveCanvases()
        {
            if (m_Fusion == null)
                return;
            var head = m_Fusion.transform;
            var flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            var baseRot = flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized) : Quaternion.identity;

            var panels = new System.Collections.Generic.List<RectTransform>();
            var canvases = GazeCanvas.Active;
            for (var i = 0; i < canvases.Count; i++)
            {
                var c = canvases[i];
                if (c == null || !c.gameObject.activeInHierarchy)
                    continue;
                if (IsLookDownTarget(c.gameObject) || IsLookUpTarget(c.gameObject) ||
                    IsPalmButtonTarget(c.gameObject) || IsOnPanel(c.gameObject) ||
                    FloatingWindowHandle.IsExcluded(c.transform))
                    continue;
                if (c.transform is RectTransform rt && rt.rect.width >= 180f)
                    panels.Add(rt);
            }

            const float stepYaw = 38f;
            var startYaw = -(panels.Count - 1) * stepYaw * 0.5f;
            for (var i = 0; i < panels.Count; i++)
            {
                var rt = panels[i];
                var dist = Mathf.Clamp((rt.position - head.position).magnitude, 1.35f, 2.25f);
                var yaw = startYaw + i * stepYaw;
                var pos = head.position + baseRot * Quaternion.Euler(-2f, yaw, 0f) * Vector3.forward * dist;
                rt.SetPositionAndRotation(pos, M3Theme.FacingRotation(pos, head.position));
                SpatialWindowAnchor.PinAtCurrentPose(rt);
            }
        }

        void OnLookDownExtraClicked()
        {
            ShowLookDown(false);
            Debug.Log($"[Settings] Clicked look-down extra button ({s_ExtraLookDownIcon})");
            s_ExtraLookDownAction?.Invoke();
        }

        public static bool IsLookDownTarget(GameObject target) =>
            s_Instance != null && s_Instance.m_LookDownButton != null && target != null &&
            target.transform.IsChildOf(s_Instance.m_LookDownButton);

        public static bool IsLookUpTarget(GameObject target) =>
            s_Instance != null && s_Instance.m_LookUpBar != null && target != null &&
            target.transform.IsChildOf(s_Instance.m_LookUpBar);

        public static bool IsPalmButtonTarget(GameObject target) =>
            s_Instance != null && target != null &&
            ((s_Instance.m_Button != null && target.transform.IsChildOf(s_Instance.m_Button)) ||
             (s_Instance.m_PalmMenu != null && target.transform.IsChildOf(s_Instance.m_PalmMenu)));

        public static bool IsOnPanel(GameObject target)
        {
            if (s_Instance == null || !s_Instance.IsOpen || target == null)
                return false;
            var t = target.transform;
            return (s_Instance.m_Panel != null && t.IsChildOf(s_Instance.m_Panel)) ||
                   (s_Instance.m_Above != null && t.IsChildOf(s_Instance.m_Above));
        }

        public static void SetWatchGrabbed(bool grabbed)
        {
            if (s_Instance == null)
                return;
            s_Instance.m_WatchGrabbed = grabbed;
            s_Instance.m_CenterVelocity = Vector3.zero;
            if (grabbed)
            {
                s_Instance.m_Following = false;
                s_Instance.m_YawSpeed = 0f;
                if (s_Instance.m_Fusion != null)
                    s_Instance.m_Center = s_Instance.m_Fusion.transform.position;
            }
        }

        public static void ApplyWatchGrab(float deltaYawDeg, float deltaPitchDeg, float deltaDistMeters)
        {
            if (s_Instance == null || !s_Instance.IsOpen)
                return;
            var headPosition = s_Instance.m_Fusion != null
                ? s_Instance.m_Fusion.transform.position
                : s_Instance.m_Center;
            ApplyWatchGrab(headPosition, deltaYawDeg, deltaPitchDeg, deltaDistMeters);
        }

        public static void ApplyWatchGrab(Vector3 headPosition, float deltaYawDeg, float deltaPitchDeg, float deltaDistMeters)
        {
            if (s_Instance == null || !s_Instance.IsOpen)
                return;
            s_Instance.m_Center = headPosition;
            s_Instance.m_PanelYaw += deltaYawDeg;
            s_Instance.m_PanelPitchOffset = Mathf.Clamp(s_Instance.m_PanelPitchOffset + deltaPitchDeg, -35f, 45f);
            s_Instance.m_Distance = Mathf.Clamp(s_Instance.m_Distance + deltaDistMeters,
                WatchGrabController.k_MinDragDistance, WatchGrabController.k_MaxDragDistance);
            s_Instance.PlacePanel();
        }

        void OnEnable()
        {
            SettingsPanelHub.OpenRequested += Open;
            SettingsPanelHub.EnvironmentsOpenChanged += OnQuickToggleChanged;
            EnvironmentManager.IsolationChanged += OnQuickToggleChanged;
            TorchManager.TorchChanged += OnQuickToggleChanged;
            SettingsPanelHub.ReorderModeChanged += OnQuickToggleChanged;
            SettingsPanelHub.TrashBarActiveChanged += OnTrashBarActiveChanged;
            SettingsPanelHub.TrashHoveredChanged += OnTrashHoveredChanged;
            SettingsPanelHub.UnreadNotificationsChanged += OnUnreadCountChanged;
            SettingsPanelHub.CleanConfirmOpenChanged += OnQuickToggleChanged;
            SettingsPanelHub.ControlCenterOpenChanged += OnQuickToggleChanged;
            SettingsPanelHub.NotificationCenterOpenChanged += OnQuickToggleChanged;
            SettingsPanelHub.CinemaModeChanged += OnCinemaModeChanged;
            ScreenRecorderController.StateChanged += OnRecordingStateChanged;
            SyncQuickToggleStates();
            SyncRecordingVisuals();
        }

        void OnDisable()
        {
            SettingsPanelHub.OpenRequested -= Open;
            SettingsPanelHub.EnvironmentsOpenChanged -= OnQuickToggleChanged;
            EnvironmentManager.IsolationChanged -= OnQuickToggleChanged;
            TorchManager.TorchChanged -= OnQuickToggleChanged;
            SettingsPanelHub.ReorderModeChanged -= OnQuickToggleChanged;
            SettingsPanelHub.TrashBarActiveChanged -= OnTrashBarActiveChanged;
            SettingsPanelHub.TrashHoveredChanged -= OnTrashHoveredChanged;
            SettingsPanelHub.UnreadNotificationsChanged -= OnUnreadCountChanged;
            SettingsPanelHub.CleanConfirmOpenChanged -= OnQuickToggleChanged;
            SettingsPanelHub.ControlCenterOpenChanged -= OnQuickToggleChanged;
            SettingsPanelHub.NotificationCenterOpenChanged -= OnQuickToggleChanged;
            SettingsPanelHub.CinemaModeChanged -= OnCinemaModeChanged;
            ScreenRecorderController.StateChanged -= OnRecordingStateChanged;
            ShowButton(false);
            ClosePalmMenu();
            ShowLookDown(false);
            ShowLookUpBar(false);
        }

        void OnRecordingStateChanged(RecordingState _) => SyncRecordingVisuals();

        void OnCinemaModeChanged(bool _)
        {
            if (m_LookUpBar != null)
                ApplyDynamicPillVisuals(m_PillExpand, expandedHitbox: m_PillExpand > 0.25f);
        }

        void SyncRecordingVisuals()
        {
            m_LastRecSeconds = -1;
            UpdateRecordingPillIndicators(Time.unscaledTime);
            if (m_LookUpBar != null)
                ApplyDynamicPillVisuals(m_PillExpand, expandedHitbox: m_PillExpand > 0.25f);
        }

        void OnQuickToggleChanged(bool _)
        {
            SyncQuickToggleStates();
            RefreshLookDownLayout();
            if (m_LookUpShown)
                RefreshLookUpLayout();
        }

        void OnUnreadCountChanged(int _) => SyncUnreadBadges();

        void SyncQuickToggleStates()
        {
            SyncPalmQuickToggles();
            if (m_LookUpEnvBtn != null)
                m_LookUpEnvBtn.Selected = EnvironmentManager.IsIsolated || SettingsPanelHub.IsEnvironmentsOpen;
            if (m_LookUpTorchBtn != null)
                m_LookUpTorchBtn.Selected = TorchManager.IsTorchOn;
            if (m_LookUpCleanBtn != null)
                m_LookUpCleanBtn.Selected = SettingsPanelHub.IsCleanConfirmOpen;
            if (m_ToolbarCleanBtn != null)
                m_ToolbarCleanBtn.Selected = SettingsPanelHub.IsCleanConfirmOpen;
            if (m_LookUpControlCenterBtn != null)
                m_LookUpControlCenterBtn.Selected = SettingsPanelHub.IsControlCenterOpen;
            if (m_ToolbarControlCenterBtn != null)
                m_ToolbarControlCenterBtn.Selected = SettingsPanelHub.IsControlCenterOpen;
            SyncUnreadBadges();
            UpdateClock(force: true);
        }

        void SyncUnreadBadges()
        {
            var count = SettingsPanelHub.UnreadNotificationCount;
            var hasUnread = count > 0;
            var badgeLabel = count > 9 ? "9+" : count.ToString();
            if (m_PalmNotifBtn != null)
                m_PalmNotifBtn.Selected = SettingsPanelHub.IsNotificationCenterOpen || hasUnread;
            if (m_PalmNotifBadge != null)
                m_PalmNotifBadge.SetActive(hasUnread);
            if (m_PalmNotifBadgeText != null)
                m_PalmNotifBadgeText.text = badgeLabel;
            if (m_LookUpNotifBtn != null)
                m_LookUpNotifBtn.Selected = SettingsPanelHub.IsNotificationCenterOpen || hasUnread;
            if (m_LookUpNotifBadge != null)
                m_LookUpNotifBadge.SetActive(hasUnread);
            if (m_LookUpNotifBadgeText != null)
                m_LookUpNotifBadgeText.text = badgeLabel;
            if (m_ToolbarNotifBadge != null)
                m_ToolbarNotifBadge.SetActive(hasUnread);
            if (m_ToolbarNotifBadgeText != null)
                m_ToolbarNotifBadgeText.text = badgeLabel;
            if (m_LookUpNotifDot != null)
                m_LookUpNotifDot.gameObject.SetActive(hasUnread);
            if (m_LookUpRestNotifDot != null)
                m_LookUpRestNotifDot.gameObject.SetActive(hasUnread && !ScreenRecorderController.IsActive && m_PillExpand < 0.25f);
        }

        public static string FormatBatteryText(float batteryLevel01, BatteryStatus status)
        {
            if (batteryLevel01 < 0f)
                return "";
            var pct = Mathf.RoundToInt(Mathf.Clamp01(batteryLevel01) * 100f);
            return $"{pct}%";
        }

        public static Color GetBatteryColor(float batteryLevel01, BatteryStatus status)
        {
            if (status == BatteryStatus.Charging || status == BatteryStatus.Full)
                return new Color(0.42f, 0.90f, 0.60f, 1f);
            if (batteryLevel01 >= 0f && batteryLevel01 <= 0.20f)
                return M3Theme.Error;
            return M3Theme.OnSurfaceVariant;
        }

        void UpdateClock(bool force = false)
        {
            var now = DateTime.Now;
            var minuteKey = now.Hour * 60 + now.Minute;
            if (force || minuteKey != m_LastClockMinute)
            {
                m_LastClockMinute = minuteKey;
                var formatted = now.ToString("HH:mm");
                if (m_LookUpClockText != null)
                    m_LookUpClockText.text = formatted;
                if (m_ToolbarClockText != null)
                    m_ToolbarClockText.text = formatted;
            }

            if ((m_LookUpBatteryText != null || m_ToolbarBatteryText != null) && (force || Time.unscaledTime >= m_NextBatteryPollAt))
            {
                m_NextBatteryPollAt = Time.unscaledTime + 10f;
                var level = SystemInfo.batteryLevel;
                var status = SystemInfo.batteryStatus;
                var pct = level < 0f ? -1 : Mathf.RoundToInt(Mathf.Clamp01(level) * 100f);
                var charging = status == BatteryStatus.Charging || status == BatteryStatus.Full;
                if (force || pct != m_LastBatteryPercent || charging != m_LastBatteryCharging)
                {
                    m_LastBatteryPercent = pct;
                    m_LastBatteryLevel = level;
                    m_LastBatteryCharging = charging;
                    var batText = FormatBatteryText(level, status);
                    var hasBat = !string.IsNullOrEmpty(batText);
                    var batColor = GetBatteryColor(level, status);
                    if (m_LookUpBatteryText != null)
                    {
                        m_LookUpBatteryText.gameObject.SetActive(hasBat);
                        m_LookUpBatteryText.text = batText;
                        m_LookUpBatteryText.color = batColor;
                    }
                    if (m_LookUpBatteryIcon != null)
                    {
                        m_LookUpBatteryIcon.text = M3Icons.Glyph(charging ? "battery_charging_full" : "battery_std");
                        m_LookUpBatteryIcon.color = batColor;
                    }
                    if (m_ToolbarBatteryText != null)
                    {
                        m_ToolbarBatteryText.gameObject.SetActive(hasBat);
                        m_ToolbarBatteryText.text = batText;
                        m_ToolbarBatteryText.color = batColor;
                    }
                    if (m_ToolbarBatteryIcon != null)
                    {
                        m_ToolbarBatteryIcon.gameObject.SetActive(hasBat);
                        m_ToolbarBatteryIcon.text = M3Icons.Glyph(charging ? "battery_charging_full" : "battery_std");
                        m_ToolbarBatteryIcon.color = batColor;
                    }
                }
            }
        }

        void SyncPalmQuickToggles()
        {
            if (m_PalmTorchButton != null)
                m_PalmTorchButton.Selected = TorchManager.IsTorchOn;
            if (m_PalmReorderButton != null)
                m_PalmReorderButton.Selected = SettingsPanelHub.IsReorderMode;
            if (m_PalmEnvBtn != null)
                m_PalmEnvBtn.Selected = EnvironmentManager.IsIsolated || SettingsPanelHub.IsEnvironmentsOpen;
            if (m_PalmControlCenterBtn != null)
                m_PalmControlCenterBtn.Selected = SettingsPanelHub.IsControlCenterOpen;
        }

        void OnDestroy()
        {
            SubscribeOutsideClose(false);
            if (m_LookDownButton != null)
                Destroy(m_LookDownButton.gameObject);
            if (m_LookUpBar != null)
                Destroy(m_LookUpBar.gameObject);
            if (m_PalmMenu != null)
            {
                if (Application.isPlaying)
                    Destroy(m_PalmMenu.gameObject);
                else
                    DestroyImmediate(m_PalmMenu.gameObject);
            }
            if (s_Instance == this)
                s_Instance = null;
        }

        // Opening the palm now displays the 2x2 quick launcher (Apps, Notifiche, Controllo, Ambienti)
        // directly on the palm, so pinches click its icons directly.
        public static bool TryConsumePinch() => false;

        // Opens the Home / Settings panel in floating mode (always following the user, never anchored).
        public void Open()
        {
            CaptureNormalScales();
            ClosePalmMenu();
            PalmModeChanged?.Invoke(false);
            ApplyScaleMode(palmMode: false);
            m_PanelYaw = HeadYaw();
            m_PanelPitchOffset = 0f;
            m_Following = false;
            m_WatchGrabbed = false;
            m_YawSpeed = 0f;
            m_Center = m_Fusion.transform.position;
            m_CenterVelocity = Vector3.zero;
            m_OpenedAt = Time.unscaledTime;
            if (m_TrashBarRoot != null)
            {
                m_TrashBarScale = 1f;
                m_TrashBarRoot.localScale = Vector3.one;
                m_TrashBarRoot.gameObject.SetActive(false);
            }
            SettingsPanelHub.NotifyTrashHovered(false);
            m_BottomBarExpand = 0f;
            m_BottomBarExpandVel = 0f;
            m_LastBottomBarHoverAt = float.NegativeInfinity;
            ApplyBottomBarVisuals(0f);
            PlacePanel();
            var wasOpen = IsOpen;
            M3Fade.Show(m_Panel.gameObject);
            UiRenderQueue.ApplyRecursive(m_Panel, UiRenderQueue.k_PalmOverlayQueue);
            SyncQuickToggleStates();
            SubscribeOutsideClose(true);
            if (!wasOpen)
            {
                Debug.Log("[Settings] Opened (floating follow mode)");
                OpenChanged?.Invoke(true);
            }
            ShowButton(false);
            ShowLookDown(false);
            ShowLookUpBar(false);
            m_Palm.Reset();
        }

        // Opens the compact 2x2 quick launcher (Apps, Notifiche, Controllo, Ambienti) over the user's open palm.
        public void OpenOnPalm(Pose targetPose, float palmWidthMeters)
        {
            BuildPalmMenu();
            m_PalmMode = true;
            m_SmoothPalmWidth = Mathf.Clamp(palmWidthMeters, 0.055f, 0.12f);
            m_WatchGrabbed = false;
            m_Following = false;
            m_HasPalmRot = false;
            m_ButtonFilter.Reset();

            PlacePalmMenu(targetPose, m_SmoothPalmWidth);
            SyncQuickToggleStates();
            M3Fade.Show(m_PalmMenu.gameObject);
            UiRenderQueue.ApplyRecursive(m_PalmMenu, UiRenderQueue.k_PalmOverlayQueue);
            ShowButton(false);
            ShowLookDown(false);
            ShowLookUpBar(false);
            Debug.Log($"[Settings] Opened 2x2 palm quick menu (palmWidth={m_SmoothPalmWidth * 100f:F1} cm)");
        }

        public void ClosePalmMenu()
        {
            m_PalmMode = false;
            m_HasPalmRot = false;
            m_Palm.Reset();
            if (m_PalmMenu != null)
            {
                if (Application.isPlaying)
                    M3Fade.Hide(m_PalmMenu.gameObject);
                else
                    m_PalmMenu.gameObject.SetActive(false);
            }
        }

        void PlacePalmMenu(Pose targetPose, float palmWidthMeters)
        {
            if (m_PalmMenu == null)
                return;
            var dt = Mathf.Max(0f, Time.unscaledDeltaTime);
            var clampedWidth = Mathf.Clamp(palmWidthMeters, 0.055f, 0.12f);
            m_SmoothPalmWidth = dt > 0f
                ? Mathf.Lerp(m_SmoothPalmWidth, clampedWidth, 1f - Mathf.Exp(-dt * 8f))
                : clampedWidth;

            var targetWorldWidth = Mathf.Clamp(m_SmoothPalmWidth * k_PalmWidthScale, k_MinPalmMenuWidth, k_MaxPalmMenuWidth);
            var unit = targetWorldWidth / k_PalmMenuWidth;
            m_PalmMenu.localScale = Vector3.one * unit;
            M3Fade.SyncBaseScale(m_PalmMenu.gameObject);

            var menuCenter = dt > 0f
                ? m_ButtonFilter.Filter(targetPose.position, Time.unscaledTimeAsDouble)
                : targetPose.position;
            m_PalmRot = (dt > 0f && m_HasPalmRot)
                ? Quaternion.Slerp(m_PalmRot, targetPose.rotation, 1f - Mathf.Exp(-dt * 14f))
                : targetPose.rotation;
            m_HasPalmRot = true;
            m_PalmMenu.SetPositionAndRotation(menuCenter, m_PalmRot);
        }

        // Transfers the vertical smartphone App Library off the palm into a full horizontal floating
        // window + toolbar that continuously follows the user until closed back to the hand.
        public void DetachToFloating()
        {
            if (!IsOpen)
                return;
            m_PalmMode = false;
            PalmModeChanged?.Invoke(false);
            ApplyScaleMode(palmMode: false);
            m_PanelYaw = HeadYaw();
            m_PanelPitchOffset = 0f;
            m_Following = false;
            m_WatchGrabbed = false;
            m_YawSpeed = 0f;
            m_Center = m_Fusion.transform.position;
            m_CenterVelocity = Vector3.zero;
            PlacePanel();
            m_Palm.Reset();
            Debug.Log("[Settings] Detached Home / App Library from palm to floating follow mode");
        }

        void ApplyScaleMode(bool palmMode)
        {
            CaptureNormalScales();
            if (m_Panel != null)
            {
                if (palmMode)
                    ApplyPalmHandScale(m_SmoothPalmWidth);
                else
                    m_Panel.localScale = m_NormalPanelScale;
                M3Fade.SyncBaseScale(m_Panel.gameObject);
            }
            // m_Above (App Library) is a child of m_Panel, so its localScale must stay 1.0
            // (it inherits m_Panel's scale automatically).
            if (m_Above != null)
            {
                m_Above.localScale = Vector3.one;
                M3Fade.SyncBaseScale(m_Above.gameObject);
            }
            // Hide the wide horizontal settings bar while on the palm so only the sleek vertical
            // smartphone App Library + centered "Fluttuante" pill hover above the hand.
            var showTrash = !palmMode && SettingsPanelHub.IsTrashBarActive;
            if (m_TrashBarRoot != null)
                m_TrashBarRoot.gameObject.SetActive(showTrash);
            if (m_PanelBackground != null)
                m_PanelBackground.enabled = !palmMode && !showTrash;
            SetToolbarHiddenForPalm(palmMode || showTrash);
            if (m_Toolbar != null)
            {
                m_Toolbar.enabled = !palmMode && !showTrash;
                if (!palmMode && !showTrash)
                    m_Toolbar.Layout();
            }
            if (m_DetachButton != null)
                m_DetachButton.gameObject.SetActive(palmMode);
            if (m_PalmTorchButton != null)
                m_PalmTorchButton.gameObject.SetActive(palmMode);
            if (m_PalmReorderButton != null)
                m_PalmReorderButton.gameObject.SetActive(palmMode);
            if (palmMode)
                SyncPalmQuickToggles();
            if (m_CloseButton != null)
                m_CloseButton.SetActive(false);
            if (showTrash && m_Panel != null)
            {
                m_Panel.sizeDelta = new Vector2(232f, 68f);
                ApplyTrashHoverVisuals(SettingsPanelHub.IsTrashHovered, immediate: true);
            }
            else if (!palmMode)
            {
                ApplyBottomBarVisuals(m_BottomBarExpand);
            }
        }

        void SetToolbarHiddenForPalm(bool hide)
        {
            if (hide)
            {
                if (m_HiddenForPalm.Count > 0)
                    return;
                for (var i = 0; i < m_ToolbarChildren.Count; i++)
                {
                    var child = m_ToolbarChildren[i];
                    if (child != null && child.activeSelf)
                    {
                        m_HiddenForPalm.Add(child);
                        child.SetActive(false);
                    }
                }
                return;
            }
            for (var i = 0; i < m_HiddenForPalm.Count; i++)
            {
                if (m_HiddenForPalm[i] != null)
                    m_HiddenForPalm[i].SetActive(true);
            }
            m_HiddenForPalm.Clear();
        }

        void ApplyPalmHandScale(float palmWidthMeters)
        {
            if (m_Panel == null)
                return;
            var targetWidth = Mathf.Clamp(palmWidthMeters * k_PalmWidthScale, k_MinPalmPhoneWidth, k_MaxPalmPhoneWidth);
            var dpWidth = m_Above != null && m_Above.rect.width > 100f ? m_Above.rect.width : 288f;
            var unit = targetWidth / dpWidth;
            m_Panel.localScale = Vector3.one * unit;
            M3Fade.SyncBaseScale(m_Panel.gameObject);
        }

        // The panel's X button (returns it to the hand), turning the palm away, or switching scenes.
        public void Close()
        {
            if (!IsOpen)
                return;
            SubscribeOutsideClose(false);
            var wasPalm = m_PalmMode;
            m_PalmMode = false;
            m_HasPalmRot = false;
            if (m_PanelBackground != null)
                m_PanelBackground.enabled = true;
            SetToolbarHiddenForPalm(false);
            if (m_Toolbar != null)
            {
                m_Toolbar.enabled = true;
                m_Toolbar.Layout();
            }
            if (m_DetachButton != null)
                m_DetachButton.gameObject.SetActive(false);
            if (m_PalmTorchButton != null)
                m_PalmTorchButton.gameObject.SetActive(false);
            if (m_PalmReorderButton != null)
                m_PalmReorderButton.gameObject.SetActive(false);
            if (m_CloseButton != null)
                m_CloseButton.SetActive(false);
            if (m_TrashBarRoot != null)
            {
                m_TrashBarScale = 1f;
                m_TrashBarRoot.localScale = Vector3.one;
                m_TrashBarRoot.gameObject.SetActive(false);
            }
            SettingsPanelHub.NotifyTrashHovered(false);
            m_BottomBarExpand = 0f;
            m_BottomBarExpandVel = 0f;
            ApplyBottomBarVisuals(0f);
            M3Fade.Hide(m_Panel.gameObject);
            if (!wasPalm)
                m_Palm.Reset();
            Debug.Log($"[Settings] Closed (returned to hand, wasPalm={wasPalm})");
            OpenChanged?.Invoke(false);
        }

        // Which way the head faces around the vertical, in degrees.
        float HeadYaw()
        {
            var flat = Vector3.ProjectOnPlane(m_Fusion.transform.forward, Vector3.up);
            return flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized).eulerAngles.y : m_PanelYaw;
        }

        // How far the head can turn from the panel before it follows: past its edge, as seen from the
        // head, by k_FollowMargin. It narrows in the lobby, where the toolbar has fewer items.
        float DeadZone()
        {
            var halfWidth = m_Panel.rect.width / 2f * m_Panel.lossyScale.x;
            return Mathf.Atan2(halfWidth, M3Theme.k_OverlayDistance) * Mathf.Rad2Deg + k_FollowMargin;
        }

        // Where the panel's heading should be next: unchanged while the head is within the dead zone,
        // then springing toward the head until it's nearly there and nearly still. Pure, for testing.
        public static float FollowYaw(float panelYaw, float headYaw, float deadZone, ref bool following, ref float speed,
            float deltaTime)
        {
            var off = Mathf.Abs(Mathf.DeltaAngle(panelYaw, headYaw));
            if (!following && off > deadZone)
                following = true;
            if (following && off < k_FollowSettled && Mathf.Abs(speed) < 5f)
            {
                following = false;
                speed = 0f;
            }
            if (!following)
                return panelYaw;
            return Mathf.SmoothDampAngle(panelYaw, headYaw, ref speed, k_FollowSmoothTime, k_FollowMaxSpeed, deltaTime);
        }

        // Optional scroll handler for the panel above (AppLibrary): returns true if it scrolled pages.
        public static System.Func<GameObject, float, bool> AboveScrollHandler { get; set; }

        // Handles Watch crown on AppLibrary (page turn only when looking at multi-page AppLibrary).
        public static bool TryHandleRotary(GameObject gazeTarget, float rotarySteps)
        {
            if (s_Instance == null || !s_Instance.IsOpen || gazeTarget == null)
                return false;
            return AboveScrollHandler != null && AboveScrollHandler(gazeTarget, rotarySteps * 0.16f);
        }

        // M3Theme.k_OverlayDistance from the head along the panel's heading, a little below eye level, facing it.
        void PlacePanel() => Place(m_Panel, m_Above, m_Center, m_PanelYaw, m_Distance, m_PanelPitchOffset);

        public void RefreshPlacement()
        {
            if (IsOpen && !m_PalmMode && m_Panel != null)
                PlacePanel();
        }

        // How far below the line of sight the panel goes, in degrees, for a panel and the one above it
        // of these heights in dp: k_MinPanelDrop, or enough that they clear each other by k_PanelGap.
        public static float PanelDrop(float panelHeight, float aboveHeight)
        {
            var dpDegrees = Mathf.Atan(M3Theme.DpToMeters(1f, M3Theme.k_OverlayDistance) / M3Theme.k_OverlayDistance) * Mathf.Rad2Deg;
            return Mathf.Max(k_MinPanelDrop, (aboveHeight / 2f + panelHeight / 2f) * dpDegrees + k_PanelGap);
        }

        // The panel below the line of sight from a head at center, facing it, and what's above it at
        // eye level, strictly upright (0 deg roll).
        public static void Place(RectTransform panel, RectTransform above, Vector3 center, float yaw,
            float distance = M3Theme.k_OverlayDistance, float pitchOffset = 0f)
        {
            var drop = PanelDrop(panel.rect.height, above != null ? above.rect.height : 0f);
            var direction = Quaternion.Euler(drop - pitchOffset, yaw, 0f) * Vector3.forward;
            var panelPos = center + direction * distance;
            panel.SetPositionAndRotation(panelPos, M3Theme.FacingRotation(panelPos, center, 16f));
            if (above == null)
                return;
            var ahead = Quaternion.Euler(-pitchOffset, yaw, 0f) * Vector3.forward;
            var abovePos = center + ahead * distance;
            above.SetPositionAndRotation(abovePos, M3Theme.FacingRotation(abovePos, center, 10f));
        }

        // Computes a user-facing rotation anchored upright in eye/head space so the palm panel's
        // bottom (-Y) always points toward the user regardless of how the hand is twisted or rolled.
        public static Quaternion ComputePalmFacingRotation(Vector3 palmPos, Vector3 eyes, Quaternion? headRot = null)
        {
            var fromEyes = palmPos - eyes;
            var viewForward = fromEyes.sqrMagnitude > 1e-6f
                ? fromEyes.normalized
                : (headRot.HasValue ? headRot.Value * Vector3.forward : Vector3.forward);

            var worldUpProj = Vector3.ProjectOnPlane(Vector3.up, viewForward);
            var headUpProj = Vector3.ProjectOnPlane(headRot.HasValue ? headRot.Value * Vector3.up : Vector3.forward, viewForward);

            Vector3 up;
            var verticalness = Mathf.Abs(viewForward.y);
            if (headRot.HasValue && headUpProj.sqrMagnitude > 1e-5f && verticalness > 0.75f)
            {
                var headUpNorm = headUpProj.normalized;
                if (worldUpProj.sqrMagnitude > 1e-5f)
                {
                    var worldUpNorm = worldUpProj.normalized;
                    var blend = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.75f, 0.90f, verticalness));
                    up = Vector3.Dot(worldUpNorm, headUpNorm) >= 0f
                        ? Vector3.Slerp(worldUpNorm, headUpNorm, blend).normalized
                        : headUpNorm;
                }
                else
                {
                    up = headUpNorm;
                }
            }
            else if (worldUpProj.sqrMagnitude > 1e-5f)
            {
                up = worldUpProj.normalized;
            }
            else if (headUpProj.sqrMagnitude > 1e-5f)
            {
                up = headUpProj.normalized;
            }
            else
            {
                up = Vector3.up;
            }

            return Quaternion.LookRotation(viewForward, up);
        }

        // Computes a handheld panel pose anchored over the palm in 3D, always facing the eyes with
        // its bottom edge oriented toward the user even when the hand turns. Pure, for testing.
        public static Pose ComputePalmPhonePose3D(IReadOnlyList<Vector3> joints, bool rightHand, Vector3 eyes, Quaternion? headRot = null)
        {
            if (joints == null || joints.Count < HandGeometry.JointCount)
                return new Pose(eyes + Vector3.forward * 0.4f, Quaternion.identity);

            var wrist = joints[PalmGesture.k_Wrist];
            var indexMcp = joints[PalmGesture.k_IndexKnuckle];
            var middleMcp = joints[k_MiddleKnuckle];
            var pinkyMcp = joints[PalmGesture.k_PinkyKnuckle];
            var indexPip = joints[6];
            var middlePip = joints[10];
            var ringPip = joints[14];

            var palmMid = wrist * 0.30f + indexMcp * 0.25f + middleMcp * 0.25f + pinkyMcp * 0.20f;
            var fingerBase = (indexPip + middlePip + ringPip) / 3f;
            var surfacePoint = Vector3.Lerp(palmMid, fingerBase, 0.45f);

            var toEyes = (eyes - surfacePoint).sqrMagnitude > 1e-6f ? (eyes - surfacePoint).normalized : -Vector3.forward;
            var pos = surfacePoint + toEyes * k_PalmHoverForward;

            return new Pose(pos, ComputePalmFacingRotation(pos, eyes, headRot));
        }

        // Computes the palm panel pose from 2D image landmarks (3DoF / Ultrawide), anchored to the
        // user's perspective so its bottom edge always faces the user when the hand turns. Pure, for testing.
        public static Pose ComputePalmPhonePose2D(IReadOnlyList<Vector2> landmarks, Vector2 imageSize,
            float horizontalFovDeg, float verticalFovDeg, float estimatedDistanceMeters,
            Vector3 headPos, Quaternion headRot, bool flipImage)
        {
            if (landmarks == null || landmarks.Count < HandGeometry.JointCount || imageSize.x <= 1f || imageSize.y <= 1f)
                return new Pose(headPos + headRot * (Vector3.forward * estimatedDistanceMeters), headRot);

            var wrist = landmarks[PalmGesture.k_Wrist];
            var indexMcp = landmarks[PalmGesture.k_IndexKnuckle];
            var middleMcp = landmarks[k_MiddleKnuckle];
            var pinkyMcp = landmarks[PalmGesture.k_PinkyKnuckle];
            var indexPip = landmarks[6];
            var middlePip = landmarks[10];
            var ringPip = jointsOrFallback2D(landmarks, 14);

            var palmMidPx = wrist * 0.30f + indexMcp * 0.25f + middleMcp * 0.25f + pinkyMcp * 0.20f;
            var fingerBasePx = (indexPip + middlePip + ringPip) / 3f;
            var centerPx = Vector2.Lerp(palmMidPx, fingerBasePx, 0.45f);

            var frac = new Vector2(centerPx.x / imageSize.x, centerPx.y / imageSize.y);
            if (flipImage)
                frac = Vector2.one - frac;

            var ray = PalmGesture.Ray(frac, horizontalFovDeg, verticalFovDeg);
            var surfacePoint = headPos + headRot * ray * estimatedDistanceMeters;
            var toEyes = (headPos - surfacePoint).sqrMagnitude > 1e-6f
                ? (headPos - surfacePoint).normalized
                : -(headRot * Vector3.forward);
            var pos = surfacePoint + toEyes * k_PalmHoverForward;

            return new Pose(pos, ComputePalmFacingRotation(pos, headPos, headRot));
        }

        static Vector2 jointsOrFallback2D(IReadOnlyList<Vector2> lm, int idx) =>
            idx < lm.Count ? lm[idx] : lm[9];

        void PlaceOnPalm(Pose targetPose, float palmWidthMeters)
        {
            if (m_Fusion == null || m_Panel == null)
                return;
            var dt = Time.unscaledDeltaTime;
            var clampedWidth = Mathf.Clamp(palmWidthMeters, 0.055f, 0.12f);
            m_SmoothPalmWidth = Mathf.Lerp(m_SmoothPalmWidth, clampedWidth, 1f - Mathf.Exp(-dt * 8f));
            ApplyPalmHandScale(m_SmoothPalmWidth);

            var phoneCenter = m_ButtonFilter.Filter(targetPose.position, Time.unscaledTimeAsDouble);
            m_PalmRot = m_HasPalmRot
                ? Quaternion.Slerp(m_PalmRot, targetPose.rotation, 1f - Mathf.Exp(-dt * 14f))
                : targetPose.rotation;
            m_HasPalmRot = true;
            var rot = m_PalmRot;

            var worldUnit = m_Panel.lossyScale.y;
            var detachHalfH = M3.k_ButtonHeight * 0.5f * worldUnit;
            var aboveHalfH = m_Above != null ? m_Above.rect.height * 0.5f * worldUnit : 0f;
            var up = rot * Vector3.up;
            var panelPos = phoneCenter - up * (aboveHalfH + detachHalfH + k_PalmDetachGap);

            m_Panel.SetPositionAndRotation(panelPos, rot);
            if (m_Above != null)
                m_Above.SetPositionAndRotation(phoneCenter, rot);
        }

        void LateUpdate()
        {
            // Floating Home / App Library ALWAYS follows the user smoothly (never anchored in room space).
            if (!IsOpen || m_PalmMode || m_WatchGrabbed || m_Fusion == null)
                return;
            var dt = Time.unscaledDeltaTime;
            if (m_CachedGaze == null)
                m_CachedGaze = m_Fusion.GetComponentInChildren<GazePointer>();
            var bottomHovered = IsGazeOnBottomBar(m_CachedGaze != null ? m_CachedGaze.Target : null);
            var now = Time.unscaledTime;
            if (bottomHovered)
                m_LastBottomBarHoverAt = now;
            if (IsTrashBarShown && m_TrashBarRoot != null)
            {
                var targetTrashScale = SettingsPanelHub.IsTrashHovered ? 1.14f : 1f;
                m_TrashBarScale = Mathf.Lerp(m_TrashBarScale, targetTrashScale, 1f - Mathf.Exp(-dt * 16f));
                m_TrashBarRoot.localScale = Vector3.one * m_TrashBarScale;
            }
            else
            {
                var wantExpanded = bottomHovered || (now - m_LastBottomBarHoverAt <= k_PillCollapseGraceSeconds);
                StepDynamicPillSpring(ref m_BottomBarExpand, ref m_BottomBarExpandVel, wantExpanded ? 1f : 0f, dt);
                ApplyBottomBarVisuals(m_BottomBarExpand);
            }

            m_Center = Vector3.SmoothDamp(m_Center, m_Fusion.transform.position, ref m_CenterVelocity, k_PositionSmoothTime,
                Mathf.Infinity, dt);
            m_PanelYaw = FollowYaw(m_PanelYaw, HeadYaw(), DeadZone(), ref m_Following, ref m_YawSpeed, dt);
            PlacePanel();
        }

        public static bool ShouldShowLookUpBar(bool currentlyShown, float pitchUpDeg) =>
            currentlyShown ? pitchUpDeg >= k_LookUpHideDeg : pitchUpDeg >= k_LookUpShowDeg;

        void Update()
        {
            if (SuppressForFullscreen)
            {
                if (IsOpen)
                    Close();
                if (m_PalmMode)
                    ClosePalmMenu();
                if (m_ButtonShown)
                    ShowButton(false);
                if (m_LookDownShown)
                    ShowLookDown(false);
                if (m_LookUpShown)
                    ShowLookUpBar(false);
                return;
            }
            UpdateClock();
            var modalOpen = SettingsPanelHub.IsControlCenterOpen ||
                            SettingsPanelHub.IsNotificationCenterOpen ||
                            SettingsPanelHub.IsCleanConfirmOpen ||
                            SettingsPanelHub.IsCoolingConfirmOpen;
            if (m_PalmMode && (IsOpen || modalOpen || SettingsPanelHub.IsCameraPausedForExternalApp))
                ClosePalmMenu();

            var sixDof = m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof;
            var seen = false;
            var facing = 0f;
            var palmPose = new Pose(Vector3.zero, Quaternion.identity);
            var palmWidth = k_DefaultPalmWidth;
            if (!SettingsPanelHub.IsCameraPausedForExternalApp)
            {
                if (sixDof && m_Tracker != null && m_Tracker.isActiveAndEnabled && m_Tracker.IsTracking)
            {
                seen = TryFacing(m_Tracker.ImageLandmarks, m_Tracker.HandednessScore, out facing);
                var joints = m_Tracker.Joints;
                palmPose = ComputePalmPhonePose3D(joints, m_Tracker.HandednessScore >= 0.5f, m_Fusion.transform.position, m_Fusion.transform.rotation);
                var span = Vector3.Distance(joints[PalmGesture.k_IndexKnuckle], joints[PalmGesture.k_PinkyKnuckle]);
                if (span > 0.03f && span < 0.16f)
                    palmWidth = span;
            }
            else if (!sixDof && m_Sensor.isActiveAndEnabled && m_Sensor.SeesHand)
            {
                seen = TryFacing(m_Sensor.SmoothedImageLandmarks, m_Sensor.RightHandScore, out facing);
                var size = m_Sensor.ImageSize;
                var landmarks = m_Sensor.SmoothedImageLandmarks;
                var isUltrawide = PassthroughController.IsUltrawideActive;
                var flipImage = false;
                if (!isUltrawide)
                {
                    if (seen && facing > PalmFacingState.k_Hide)
                        VoteUpright(landmarks);
                    flipImage = m_UprightVote < 0f;
                }
                var hFov = m_Sensor.HorizontalFovDeg;
                var vFov = m_Sensor.VerticalFovDeg;
                var head = m_Fusion.transform;
                var estDist = Mathf.Clamp(m_Sensor.EstimatedHandDistance, 0.30f, 0.55f);
                palmPose = ComputePalmPhonePose2D(landmarks, size, hFov, vFov, estDist, head.position, head.rotation, flipImage);
                if (size.x > 1f)
                {
                    var pxSpan = Vector2.Distance(landmarks[PalmGesture.k_IndexKnuckle], landmarks[PalmGesture.k_PinkyKnuckle]);
                    var worldFullWidth = 2f * estDist * Mathf.Tan(hFov * 0.5f * Mathf.Deg2Rad);
                    var estWidth = (pxSpan / size.x) * worldFullWidth;
                    if (estWidth > 0.03f && estWidth < 0.16f)
                        palmWidth = estWidth;
                }
            }
            }

            // Detect palm opening/closing whenever floating Apps/Settings and focus modals are closed.
            var watchPalm = (!IsOpen && !modalOpen) || m_PalmMode;
            if (m_Palm.Update(seen && watchPalm, facing, Time.unscaledDeltaTime))
            {
                Debug.Log($"[Settings] Palm {(m_Palm.IsFacing ? "toward" : "away from")} the user " +
                          $"(facing {facing:F2}, {(sixDof ? "hand tracking" : "pinch sensor")})");
                if (m_Palm.IsFacing && !IsOpen && !modalOpen && !m_PalmMode)
                    OpenOnPalm(palmPose, palmWidth);
                else if (!m_Palm.IsFacing && m_PalmMode)
                    ClosePalmMenu();
            }

            if (m_PalmMode && seen)
                PlacePalmMenu(palmPose, palmWidth);

            UpdateLookDownButton();
            UpdateLookUpBar();
        }

        void UpdateLookUpBar()
        {
            if (m_LookUpBar == null || m_Fusion == null)
                return;

            // Hide only during full-screen SBS phone view or while the full floating Settings/Apps panel is open.
            if (SuppressForFullscreen || IsOpen)
            {
                if (m_LookUpShown)
                    ShowLookUpBar(false);
                return;
            }

            var head = m_Fusion.transform;
            var now = Time.unscaledTime;
            var dt = Time.unscaledDeltaTime;
            var modalOpen = SettingsPanelHub.IsControlCenterOpen || SettingsPanelHub.IsNotificationCenterOpen;

            var targetLayer = modalOpen ? StereoRig.FocusOverlayLayer : 0;
            if (m_LookUpLayer != targetLayer)
            {
                m_LookUpLayer = targetLayer;
                SetLayerRecursive(m_LookUpBar, targetLayer);
            }

            if (!m_LookUpShown)
            {
                m_LookUpYaw = SettingsPanelHub.HasFocusOverlayYaw && modalOpen
                    ? SettingsPanelHub.FocusOverlayYaw
                    : (PreferredLookUpYawProvider?.Invoke() ?? HeadYaw());
                m_LookUpFollowing = false;
                m_LookUpYawSpeed = 0f;
                m_PillExpand = modalOpen ? 1f : 0f;
                m_PillExpandVel = 0f;
                m_TargetLookUpPitchDeg = modalOpen ? k_LookUpBarPitchDeg : ComputeLookUpAvoidancePitchForActiveWindows(head.position, m_LookUpYaw);
                m_CurrentLookUpPitchDeg = m_TargetLookUpPitchDeg;
                RefreshLookUpLayout();
                ApplyDynamicPillVisuals(m_PillExpand, expandedHitbox: modalOpen);
                PlaceLookUpBar(head.position);
                ShowLookUpBar(true);
                return;
            }

            if (m_CachedGaze == null)
                m_CachedGaze = m_Fusion.GetComponentInChildren<GazePointer>();
            var hovered = m_CachedGaze != null && m_CachedGaze.Target != null && IsLookUpTarget(m_CachedGaze.Target);
            if (hovered)
                m_LastPillHoverAt = now;

            var wantExpanded = hovered || (now - m_LastPillHoverAt <= k_PillCollapseGraceSeconds) || modalOpen;
            StepDynamicPillSpring(ref m_PillExpand, ref m_PillExpandVel, wantExpanded ? 1f : 0f, dt);
            ApplyDynamicPillVisuals(m_PillExpand, expandedHitbox: wantExpanded || m_PillExpand > 0.25f);
            UpdateRecordingPillIndicators(now);
            UpdateLowBatteryAlert(now);
            UpdateLuminousNotifDotPulse(now);

            if (modalOpen)
                m_TargetLookUpPitchDeg = k_LookUpBarPitchDeg;
            else if (!hovered)
                m_TargetLookUpPitchDeg = ComputeLookUpAvoidancePitchForActiveWindows(head.position, m_LookUpYaw);
            m_CurrentLookUpPitchDeg = dt > 0f
                ? Mathf.Lerp(m_CurrentLookUpPitchDeg, m_TargetLookUpPitchDeg, 1f - Mathf.Exp(-dt * 8f))
                : m_TargetLookUpPitchDeg;

            if (modalOpen && SettingsPanelHub.HasFocusOverlayYaw)
            {
                m_LookUpYaw = Mathf.LerpAngle(m_LookUpYaw, SettingsPanelHub.FocusOverlayYaw, 1f - Mathf.Exp(-dt * 10f));
                m_LookUpFollowing = false;
                m_LookUpYawSpeed = 0f;
            }
            else if (!wantExpanded && m_PillExpand <= 0.15f)
            {
                var preferredYaw = PreferredLookUpYawProvider?.Invoke();
                if (preferredYaw.HasValue)
                {
                    m_LookUpYaw = Mathf.LerpAngle(m_LookUpYaw, preferredYaw.Value, 1f - Mathf.Exp(-dt * 12f));
                    m_LookUpFollowing = false;
                    m_LookUpYawSpeed = 0f;
                }
                else
                {
                    m_LookUpYaw = FollowYaw(m_LookUpYaw, HeadYaw(), k_PillRestFollowDeadzoneDeg,
                        ref m_LookUpFollowing, ref m_LookUpYawSpeed, dt);
                }
            }

            PlaceLookUpBar(head.position);
        }

        public void ApplyLowBatteryPulseForTesting(float level01, bool charging, float unscaledTime)
        {
            m_LastBatteryLevel = level01;
            m_LastBatteryCharging = charging;
            UpdateLowBatteryAlert(unscaledTime);
        }

        public void RefreshLookUpVisualsForTesting(float expand01)
        {
            m_PillExpand = expand01;
            ApplyDynamicPillVisuals(expand01, expandedHitbox: expand01 > 0.25f);
            UpdateRecordingPillIndicators(Time.unscaledTime);
        }

        void UpdateRecordingPillIndicators(float now)
        {
            var recActive = ScreenRecorderController.IsActive;
            if (m_LookUpRecGroup != null && m_LookUpRecGroup.gameObject.activeSelf != recActive)
                m_LookUpRecGroup.gameObject.SetActive(recActive);

            if (!recActive)
                return;

            var paused = ScreenRecorderController.IsPaused;
            if (m_LookUpRecTimeText != null)
            {
                var wholeSec = Mathf.FloorToInt(Mathf.Max(0f, ScreenRecorderController.ElapsedSeconds));
                if (wholeSec != m_LastRecSeconds)
                {
                    m_LastRecSeconds = wholeSec;
                    m_LookUpRecTimeText.text = ScreenRecorderController.FormatElapsed(ScreenRecorderController.ElapsedSeconds);
                }
            }
            if (m_LookUpRecDot != null)
            {
                var alpha = ComputeRecordingDotAlpha(paused, now);
                m_LookUpRecDot.color = paused
                    ? new Color(1f, 0.72f, 0.22f, alpha)
                    : new Color(1f, 0.20f, 0.20f, alpha);
            }
            if (m_LookUpRecPauseBtn != null)
                m_LookUpRecPauseBtn.Icon = paused ? "play_arrow" : "pause";
        }

        void UpdateLuminousNotifDotPulse(float now)
        {
            var hasUnread = SettingsPanelHub.UnreadNotificationCount > 0;
            var pulse = 0.5f + 0.5f * Mathf.Sin(now * 3.8f);
            if (m_LookUpNotifDot != null)
            {
                if (m_LookUpNotifDot.gameObject.activeSelf != hasUnread)
                    m_LookUpNotifDot.gameObject.SetActive(hasUnread);
                if (hasUnread)
                {
                    m_LookUpNotifDot.localScale = Vector3.one * Mathf.Lerp(0.92f, 1.18f, pulse);
                    if (m_LookUpNotifDotGlow != null)
                        m_LookUpNotifDotGlow.color = new Color(0.28f, 0.84f, 1f, Mathf.Lerp(0.28f, 0.65f, pulse));
                }
            }
            if (m_LookUpRestNotifDot != null)
            {
                var showRestDot = hasUnread && !ScreenRecorderController.IsActive && m_PillExpand < 0.25f;
                if (m_LookUpRestNotifDot.gameObject.activeSelf != showRestDot)
                    m_LookUpRestNotifDot.gameObject.SetActive(showRestDot);
                if (showRestDot)
                {
                    m_LookUpRestNotifDot.localScale = Vector3.one * Mathf.Lerp(0.92f, 1.20f, pulse);
                    if (m_LookUpRestNotifDotGlow != null)
                        m_LookUpRestNotifDotGlow.color = new Color(0.28f, 0.84f, 1f, Mathf.Lerp(0.30f, 0.68f, pulse));
                }
            }
        }

        void UpdateLowBatteryAlert(float now)
        {
            var isCritical = m_LastBatteryLevel >= 0f && m_LastBatteryLevel < k_LowBatteryThreshold && !m_LastBatteryCharging;
            var pulse = ComputeLowBatteryPulse(m_LastBatteryLevel, m_LastBatteryCharging, now);
            if (isCritical)
            {
                var tint = Color.Lerp(new Color(0.84f, 0.22f, 0.22f, 0.62f), new Color(1f, 0.14f, 0.14f, 1f), pulse);
                if (m_LookUpBatteryIcon != null)
                    m_LookUpBatteryIcon.color = tint;
                if (m_LookUpBatteryText != null)
                    m_LookUpBatteryText.color = tint;
                if (m_ToolbarBatteryIcon != null)
                    m_ToolbarBatteryIcon.color = tint;
                if (m_ToolbarBatteryText != null)
                    m_ToolbarBatteryText.color = tint;
                if (m_LookUpBatteryGroup != null)
                    m_LookUpBatteryGroup.localScale = Vector3.one * Mathf.Lerp(1f, 1.16f, pulse);
                if (m_LookUpCanvasGroup != null && m_PillExpand < 0.2f && pulse > 0.01f)
                {
                    var restAlpha = SettingsPanelHub.IsCinemaMode ? k_PillCinemaRestOpacity : k_PillRestOpacity;
                    m_LookUpCanvasGroup.alpha = Mathf.Max(m_LookUpCanvasGroup.alpha, Mathf.Lerp(restAlpha, k_PillExpandedOpacity, pulse));
                }
            }
            else if (m_LookUpBatteryGroup != null && m_LookUpBatteryGroup.localScale != Vector3.one)
            {
                m_LookUpBatteryGroup.localScale = Vector3.one;
            }
        }

        void ApplyDynamicPillVisuals(float expand01, bool expandedHitbox)
        {
            if (m_LookUpBar == null)
                return;
            var clamped = Mathf.Clamp01(expand01);
            var recActive = ScreenRecorderController.IsActive;
            var restW = ComputePillRestWidth(recActive);
            var curW = Mathf.Max(restW, Mathf.LerpUnclamped(restW, m_LookUpExpandedWidth, expand01));
            var curH = Mathf.Clamp(Mathf.LerpUnclamped(k_PillRestHeight, k_PillExpandedHeight, expand01), 46f, 82f);
            m_LookUpBar.sizeDelta = new Vector2(curW, curH);

            if (m_LookUpCanvasGroup != null)
                m_LookUpCanvasGroup.alpha = ComputeDynamicPillOpacity(clamped, SettingsPanelHub.IsCinemaMode);

            if (m_LookUpGlassEffect != null)
            {
                m_LookUpGlassEffect.RimStrength = Mathf.Lerp(0.48f, 1.55f, clamped);
                m_LookUpGlassEffect.SheenStrength = Mathf.Lerp(0.45f, 1.15f, clamped);
            }

            if (m_LookUpClockGroup != null)
                m_LookUpClockGroup.anchoredPosition = new Vector2(-curW * 0.5f + 46f, 0f);
            if (m_LookUpBatteryGroup != null)
                m_LookUpBatteryGroup.anchoredPosition = new Vector2(curW * 0.5f - 50f, 0f);

            if (m_LookUpRecGroup != null)
            {
                if (m_LookUpRecGroup.gameObject.activeSelf != recActive)
                    m_LookUpRecGroup.gameObject.SetActive(recActive);
                if (m_LookUpRecCanvasGroup != null)
                    m_LookUpRecCanvasGroup.alpha = recActive ? Mathf.Clamp01(1f - expand01 * 2.8f) : 0f;
            }

            var iconT = Mathf.Clamp01((expand01 - 0.14f) / 0.86f);
            if (m_LookUpIconsGroup != null)
                m_LookUpIconsGroup.localScale = Vector3.one * Mathf.Lerp(0.45f, 1f, iconT);
            if (m_LookUpIconsCanvasGroup != null)
            {
                m_LookUpIconsCanvasGroup.alpha = iconT;
                var interactive = clamped > 0.35f;
                m_LookUpIconsCanvasGroup.interactable = interactive;
                m_LookUpIconsCanvasGroup.blocksRaycasts = interactive;
            }

            if (m_LookUpRecControlsPill != null)
            {
                var showControlsPill = recActive && iconT > 0.02f;
                if (m_LookUpRecControlsPill.gameObject.activeSelf != showControlsPill)
                    m_LookUpRecControlsPill.gameObject.SetActive(showControlsPill);
                if (m_LookUpRecControlsGroup != null)
                {
                    m_LookUpRecControlsGroup.alpha = showControlsPill ? iconT : 0f;
                    var interactive = showControlsPill && clamped > 0.35f;
                    m_LookUpRecControlsGroup.interactable = interactive;
                    m_LookUpRecControlsGroup.blocksRaycasts = interactive;
                }
                m_LookUpRecControlsPill.localScale = Vector3.one * Mathf.Lerp(0.75f, 1f, iconT);
            }

            if (m_LookUpHitbox != null)
            {
                ComputeDynamicPillHitbox(new Vector2(curW, curH), expandedHitbox, out var hitSize, out var hitOffset, recActive);
                m_LookUpHitbox.sizeDelta = hitSize;
                m_LookUpHitbox.anchoredPosition = hitOffset;
            }
        }

        static void SetLayerRecursive(Transform root, int layer)
        {
            if (root == null)
                return;
            root.gameObject.layer = layer;
            for (var i = 0; i < root.childCount; i++)
                SetLayerRecursive(root.GetChild(i), layer);
        }

        void ShowLookUpBar(bool show)
        {
            m_LookUpShown = show;
            if (m_LookUpBar != null)
                m_LookUpBar.gameObject.SetActive(show);
        }

        float ComputeLookUpAvoidancePitchForActiveWindows(Vector3 eyes, float barYawDeg)
        {
            s_AvoidancePanels.Clear();
            var handles = FloatingWindowHandle.All;
            for (var i = 0; i < handles.Count; i++)
            {
                var h = handles[i];
                if (h == null || h.IsSettingsPanel)
                    continue;
                var panel = h.Panel;
                if (panel == null || !panel.gameObject.activeInHierarchy || SpatialWindowAnchor.IsStowed(panel))
                    continue;
                s_AvoidancePanels.Add(panel);
            }
            var unit = m_LookUpBar != null ? Mathf.Max(1e-5f, m_LookUpBar.lossyScale.x) : M3Theme.DpToMeters(1f, k_LookUpBarDistance);
            var size = m_LookUpBar != null ? m_LookUpBar.sizeDelta : new Vector2(k_PillRestWidth, k_PillRestHeight);
            var halfW = Mathf.Atan2(size.x * 0.5f * unit, k_LookUpBarDistance) * Mathf.Rad2Deg;
            var halfH = Mathf.Atan2(size.y * 0.5f * unit, k_LookUpBarDistance) * Mathf.Rad2Deg;
            return ComputeLookUpAvoidancePitch(eyes, barYawDeg, k_LookUpBarPitchDeg, k_LookUpBarMaxPitchDeg,
                halfW, halfH, s_AvoidancePanels);
        }

        public static float ComputeLookUpAvoidancePitch(Vector3 eyes, float barYawDeg, float basePitchDeg,
            float maxPitchDeg, float barHalfWidthDeg, float barHalfHeightDeg, IReadOnlyList<RectTransform> activePanels)
        {
            var required = basePitchDeg;
            if (activePanels == null || activePanels.Count == 0)
                return Mathf.Clamp(required, basePitchDeg, maxPitchDeg);

            for (var i = 0; i < activePanels.Count; i++)
            {
                var panel = activePanels[i];
                if (panel == null || !panel.gameObject.activeInHierarchy)
                    continue;
                var r = panel.rect;
                var topLocalY = r.yMax;
                if (panel.Find("Top Ornament") is RectTransform orn && orn.gameObject.activeSelf)
                    topLocalY = Mathf.Max(topLocalY, orn.anchoredPosition.y + orn.rect.height * 0.5f);

                var wpTL = panel.TransformPoint(new Vector3(r.xMin, topLocalY, 0f));
                var wpTC = panel.TransformPoint(new Vector3(0f, topLocalY, 0f));
                var wpTR = panel.TransformPoint(new Vector3(r.xMax, topLocalY, 0f));
                var wpBC = panel.TransformPoint(new Vector3(0f, r.yMin, 0f));

                var yawL = YawOffsetFrom(barYawDeg, wpTL - eyes);
                var yawC = YawOffsetFrom(barYawDeg, wpTC - eyes);
                var yawR = YawOffsetFrom(barYawDeg, wpTR - eyes);
                var minYaw = Mathf.Min(yawL, Mathf.Min(yawC, yawR));
                var maxYaw = Mathf.Max(yawL, Mathf.Max(yawC, yawR));
                if (maxYaw < -barHalfWidthDeg || minYaw > barHalfWidthDeg)
                    continue;

                var topPitch = Mathf.Max(ElevationPitchDeg(wpTL - eyes),
                    Mathf.Max(ElevationPitchDeg(wpTC - eyes), ElevationPitchDeg(wpTR - eyes)));
                var botPitch = ElevationPitchDeg(wpBC - eyes);
                if (botPitch > required + barHalfHeightDeg + k_LookUpBarClearanceDeg)
                    continue;

                var clearTop = topPitch + barHalfHeightDeg + k_LookUpBarClearanceDeg;
                if (clearTop > required && topPitch >= (required - barHalfHeightDeg - k_LookUpBarClearanceDeg))
                    required = Mathf.Max(required, clearTop);
            }
            return Mathf.Clamp(required, basePitchDeg, maxPitchDeg);
        }

        static float YawOffsetFrom(float refYawDeg, Vector3 delta)
        {
            var flat = new Vector2(delta.x, delta.z);
            if (flat.sqrMagnitude < 1e-6f)
                return 0f;
            var yaw = Mathf.Atan2(flat.x, flat.y) * Mathf.Rad2Deg;
            return Mathf.DeltaAngle(refYawDeg, yaw);
        }

        static float ElevationPitchDeg(Vector3 delta)
        {
            var len = delta.magnitude;
            return len > 1e-5f ? Mathf.Asin(Mathf.Clamp(delta.y / len, -1f, 1f)) * Mathf.Rad2Deg : 0f;
        }

        void PlaceLookUpBar(Vector3 eyes)
        {
            var direction = Quaternion.Euler(-m_CurrentLookUpPitchDeg, m_LookUpYaw, 0f) * Vector3.forward;
            var pos = eyes + direction * k_LookUpBarDistance;
            m_LookUpBar.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - eyes, Vector3.up));
        }

        void UpdateLookDownButton()
        {
            if (m_LookDownButton == null || m_Fusion == null)
                return;
            if (IsOpen || SettingsPanelHub.IsNotificationCenterOpen)
            {
                if (m_LookDownShown)
                    ShowLookDown(false);
                return;
            }
            var head = m_Fusion.transform;
            var pitchDown = Mathf.Asin(Mathf.Clamp(-head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            if (!m_LookDownShown && pitchDown >= k_LookDownShowDeg)
            {
                m_LookDownYaw = HeadYaw();
                RefreshLookDownLayout();
                PlaceLookDownButton(head.position);
                ShowLookDown(true);
            }
            else if (m_LookDownShown)
            {
                if (pitchDown < k_LookDownHideDeg)
                {
                    ShowLookDown(false);
                }
                else
                {
                    // Follow head translation while keeping the horizontal heading fixed so it's easy to aim at.
                    PlaceLookDownButton(head.position);
                }
            }
        }

        void ShowLookDown(bool show)
        {
            m_LookDownShown = show;
            if (m_LookDownButton != null)
                M3Fade.SetShown(m_LookDownButton.gameObject, show);
        }

        void PlaceLookDownButton(Vector3 eyes)
        {
            var direction = Quaternion.Euler(k_LookDownButtonPitchDeg, m_LookDownYaw, 0f) * Vector3.forward;
            var pos = eyes + direction * k_LookDownButtonDistance;
            m_LookDownButton.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - eyes, Vector3.up));
        }

        // A palm held up to look at has its fingers above its wrist, so in an upright image (y down) the
        // wrist is lower than the middle knuckle. The vote follows that, and settles which way up the
        // image is.
        void VoteUpright(System.Collections.Generic.IReadOnlyList<Vector2> landmarks)
        {
            var fingersUp = landmarks[PalmGesture.k_Wrist].y > landmarks[k_MiddleKnuckle].y ? 1f : -1f;
            m_UprightVote = Mathf.Clamp(m_UprightVote + fingersUp * k_VoteRate, -1f, 1f);
            if (!m_LoggedUpright && Mathf.Abs(m_UprightVote) >= 1f)
            {
                m_LoggedUpright = true;
                Debug.Log($"[Settings] The pinch sensor's image is {(m_UprightVote > 0f ? "upright" : "upside down")}, " +
                          "by where the wrist is when a palm is held up");
            }
        }

        static bool TryFacing(System.Collections.Generic.IReadOnlyList<Vector2> landmarks, float rightScore, out float facing)
        {
            facing = 0f;
            if (landmarks == null || landmarks.Count < 21)
                return false;
            facing = PalmGesture.Facing(landmarks[PalmGesture.k_Wrist], landmarks[PalmGesture.k_IndexKnuckle],
                landmarks[PalmGesture.k_PinkyKnuckle], rightScore >= 0.5f);
            return true;
        }

        void ShowButton(bool show)
        {
            m_ButtonShown = show;
            if (m_Button != null)
                M3Fade.SetShown(m_Button.gameObject, show);
            if (show)
                m_ButtonFilter.Reset();
        }

        // Between the thumb and index finger, a little toward the eyes, facing them.
        void PlaceButton(Vector3 hand)
        {
            var eyes = m_Fusion.transform.position;
            var toEyes = (eyes - hand).normalized;
            var position = m_ButtonFilter.Filter(hand + toEyes * k_InFront, Time.unscaledTimeAsDouble);
            m_Button.SetPositionAndRotation(position, Quaternion.LookRotation(position - eyes, Vector3.up));
        }
    }
}
