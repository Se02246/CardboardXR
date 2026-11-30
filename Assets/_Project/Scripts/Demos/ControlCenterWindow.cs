using System;
using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CardboardXR.Demos
{
    // Spatial 3-window curved visionOS Control Center descending from the top Dynamic Pill to 1.40 m
    // in front of the user along a circular arc facing the head:
    //   - Left window (-25 deg): vertical Volume & Shizuku Brightness sliders (tap, pinch-drag, or watch crown).
    //   - Center window (0 deg): 2x3 quick-toggle tiles (Wi-Fi, Bluetooth, Non Disturbare, Passthrough/Buio, Recenter, Torcia).
    //   - Right window (+26.5 deg): Media Controller widget with album art backdrop, title, and Prev/Play-Pause/Next.
    // Closes immediately either by clicking the highlighted Control Center pill icon again OR by
    // clicking anywhere outside the 3 panels on the dimmed background.
    public class ControlCenterWindow : MonoBehaviour
    {
        public const float k_Width = 1320f;
        public const float k_Height = 412f;
        public const float k_LeftPanelWidth = 446f;
        public const float k_CenterPanelWidth = 446f;
        public const float k_RightPanelWidth = 432f;
        public const float k_PanelHeight = 396f;
        public const float k_RightPanelHeight = 236f;
        public const float k_Distance = 1.40f;
        public const float k_LeftYawOffsetDeg = -39.0f;
        public const float k_RightYawOffsetDeg = 38.5f;
        const float k_TriptychHalfSpanDeg = 56.5f;
        const float k_OriginSpreadMeters = 0.18f;
        const float k_OpenDuration = 0.24f;
        const float k_CloseDuration = 0.18f;
        const float k_PositionSmoothTime = 0.22f;
        const float k_OutsideCloseGuardSeconds = 0.25f;
        static readonly Color s_NoArtColor = new(0.11f, 0.14f, 0.24f, 0.90f);

        public sealed class VerticalControlSlider : MonoBehaviour,
            IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler,
            IVisualScrollTarget, IWatchScrollable
        {
            RectTransform m_Track;
            RectTransform m_Fill;
            TMP_Text m_PercentText;
            TMP_Text m_IconText;
            float m_Value = 0.7f;
            float m_MaxHeight = 204f;
            bool m_Hovered;

            public event Action<float> Changed;

            public float Value
            {
                get => m_Value;
                set
                {
                    var next = Mathf.Clamp01(value);
                    if (Mathf.Approximately(m_Value, next))
                        return;
                    m_Value = next;
                    RefreshVisual();
                    Changed?.Invoke(m_Value);
                }
            }

            public RectTransform ScrollRectTransform => m_Track;
            public bool CanVisualScroll => m_Track != null;

            public void Initialize(RectTransform track, RectTransform fill, TMP_Text iconText, TMP_Text percentText, float maxHeight)
            {
                m_Track = track;
                m_Fill = fill;
                m_IconText = iconText;
                m_PercentText = percentText;
                m_MaxHeight = Mathf.Max(40f, maxHeight);
                RefreshVisual();
            }

            public void SetValueWithoutNotify(float value)
            {
                m_Value = Mathf.Clamp01(value);
                RefreshVisual();
            }

            public void SetIcon(string iconName)
            {
                if (m_IconText != null)
                    m_IconText.text = M3Icons.Glyph(iconName);
            }

            void RefreshVisual()
            {
                if (m_Fill != null)
                    m_Fill.sizeDelta = new Vector2(0f, Mathf.Max(22f, m_MaxHeight * m_Value));
                if (m_PercentText != null)
                    m_PercentText.text = $"{Mathf.RoundToInt(m_Value * 100f)}%";
                if (m_Track != null)
                {
                    var targetScale = m_Hovered ? 1.035f : 1f;
                    m_Track.localScale = new Vector3(targetScale, targetScale, 1f);
                }
            }

            public void OnPointerClick(PointerEventData eventData)
            {
                if (m_Track == null)
                    return;
                var local = m_Track.InverseTransformPoint(eventData.pointerCurrentRaycast.worldPosition);
                var rect = m_Track.rect;
                if (rect.height <= 1e-3f)
                    return;
                Value = Mathf.Clamp01((local.y - rect.yMin) / rect.height);
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                m_Hovered = true;
                RefreshVisual();
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                m_Hovered = false;
                RefreshVisual();
            }

            public void OnVisualTouchBegin(Vector2 localPoint)
            {
            }

            public void OnVisualTouchMove(Vector2 localPoint, Vector2 localDelta)
            {
                if (m_Track == null)
                    return;
                var rect = m_Track.rect;
                if (rect.height <= 1e-3f)
                    return;
                Value = m_Value + (localDelta.y / rect.height);
            }

            public void OnVisualTouchEnd(Vector2 localPoint, bool cancelled)
            {
            }

            public bool TryHandleWatchScroll(float rotarySteps)
            {
                if (Mathf.Abs(rotarySteps) < 1e-4f)
                    return false;
                Value = m_Value + rotarySteps * 0.05f;
                return true;
            }
        }

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] StereoRig m_Rig;
        [SerializeField] PassthroughController m_Passthrough;
        [SerializeField] DemoManager m_Demos;

        RectTransform m_LeftPanel;
        RectTransform m_CenterPanel;
        RectTransform m_RightPanel;
        CanvasGroup m_LeftGroup;
        CanvasGroup m_CenterGroup;
        CanvasGroup m_RightGroup;
        float m_BaseUnitScale = 1f;

        VerticalControlSlider m_VolumeSlider;
        VerticalControlSlider m_CallVolumeSlider;
        VerticalControlSlider m_AlarmVolumeSlider;
        VerticalControlSlider m_NotificationVolumeSlider;
        VerticalControlSlider m_RingVolumeSlider;
        VerticalControlSlider m_BrightnessSlider;
        M3Button m_WifiBtn;
        M3Button m_BluetoothBtn;
        M3Button m_DndBtn;
        M3Button m_NightLightBtn;
        M3Button m_RecordBtn;
        M3Button m_AirplaneModeBtn;
        M3Button m_PassthroughBtn;
        M3Button m_TravelModeBtn;
        M3Button m_RecenterBtn;
        M3Button m_TorchBtn;
        M3Button m_CoolingBtn;
        M3Button m_BatterySaverBtn;
        M3Button m_PreferencesBtn;
        M3Button m_PhoneSettingsBtn;
        M3Button m_ChromaticBtn;

        RawImage m_MediaArt;
        GameObject m_MediaPlaceholderIcon;
        TMP_Text m_MediaAppText;
        TMP_Text m_MediaTitleText;
        TMP_Text m_MediaArtistText;
        M3Button m_PrevMediaBtn;
        M3Button m_PlayPauseMediaBtn;
        M3Button m_NextMediaBtn;

        bool m_Shown;
        bool m_Subscribed;
        bool m_HubSubscribed;
        bool m_EmptyClickSubscribed;
        bool m_HoldsFocusLock;
        float m_OpenedAt;
        float m_AnimProgress;
        float m_Yaw;
        bool m_Following;
        float m_YawSpeed;
        Vector3 m_Center;
        Vector3 m_CenterVel;
        Vector3 m_OriginPillPos;

        public bool IsShown => m_Shown;
        public RectTransform Panel => m_CenterPanel;
        public RectTransform LeftPanel => m_LeftPanel;
        public RectTransform RightPanel => m_RightPanel;
        public VerticalControlSlider VolumeSlider => m_VolumeSlider;
        public VerticalControlSlider CallVolumeSlider => m_CallVolumeSlider;
        public VerticalControlSlider AlarmVolumeSlider => m_AlarmVolumeSlider;
        public VerticalControlSlider NotificationVolumeSlider => m_NotificationVolumeSlider;
        public VerticalControlSlider RingVolumeSlider => m_RingVolumeSlider;
        public VerticalControlSlider BrightnessSlider => m_BrightnessSlider;
        public M3Button WifiButton => m_WifiBtn;
        public M3Button BluetoothButton => m_BluetoothBtn;
        public M3Button DndButton => m_DndBtn;
        public M3Button NightLightButton => m_NightLightBtn;
        public M3Button RecordButton => m_RecordBtn;
        public M3Button AirplaneModeButton => m_AirplaneModeBtn;
        public M3Button PassthroughButton => m_PassthroughBtn;
        public M3Button TravelModeButton => m_TravelModeBtn;
        public M3Button RecenterButton => m_RecenterBtn;
        public M3Button TorchButton => m_TorchBtn;
        public M3Button CoolingButton => m_CoolingBtn;
        public M3Button BatterySaverButton => m_BatterySaverBtn;
        public M3Button PreferencesButton => m_PreferencesBtn;
        public M3Button PhoneSettingsButton => m_PhoneSettingsBtn;
        public M3Button ChromaticAberrationButton => m_ChromaticBtn;
        public RectTransform MediaArtRect => m_MediaArt != null ? m_MediaArt.rectTransform : null;
        public M3Button PrevMediaButton => m_PrevMediaBtn;
        public M3Button PlayPauseMediaButton => m_PlayPauseMediaBtn;
        public M3Button NextMediaButton => m_NextMediaBtn;

        public static void EvaluateDropTransition(float progress01, Vector3 pillWorldPos, Vector3 targetWorldPos,
            out Vector3 position, out float scale, out float alpha)
        {
            var t = Mathf.Clamp01(progress01);
            var eased = 1f - Mathf.Pow(1f - t, 3f);
            position = Vector3.Lerp(pillWorldPos, targetWorldPos, eased);
            scale = Mathf.Lerp(0.24f, 1f, eased);
            alpha = Mathf.Clamp01(t * 1.35f);
        }

        // Places each window on a circular arc at k_Distance facing directly back toward headCenter,
        // so looking at any window leaves the other two angled naturally toward the user.
        public static void EvaluateArcPanelPose(Vector3 headCenter, float centerYawDeg, float yawOffsetDeg,
            out Vector3 worldPos, out Quaternion worldRot)
        {
            var dir = Quaternion.Euler(2f, centerYawDeg + yawOffsetDeg, 0f) * Vector3.forward;
            worldPos = headCenter + dir * k_Distance;
            worldRot = M3Theme.FacingRotation(worldPos, headCenter);
        }

        void OnEnable() => EnsureHubSubscribed();

        void OnDisable()
        {
            UnsubscribeHub();
            ForceClearFocusState();
        }

        void Start() => EnsureBridgeSubscribed();

        void OnDestroy()
        {
            UnsubscribeHub();
            ForceClearFocusState();
            if (m_Subscribed && SystemBridge.Instance != null)
            {
                SystemBridge.Instance.MediaChanged -= RefreshMediaUi;
                SystemBridge.Instance.QuickSettingsChanged -= RefreshQuickTogglesUi;
            }
            m_Subscribed = false;
            DestroyPanelSafe(ref m_LeftPanel, ref m_LeftGroup);
            DestroyPanelSafe(ref m_CenterPanel, ref m_CenterGroup);
            DestroyPanelSafe(ref m_RightPanel, ref m_RightGroup);
        }

        static void DestroyPanelSafe(ref RectTransform panel, ref CanvasGroup group)
        {
            if (panel != null)
            {
                if (Application.isPlaying)
                    Destroy(panel.gameObject);
                else
                    DestroyImmediate(panel.gameObject);
                panel = null;
            }
            group = null;
        }

        void EnsureHubSubscribed()
        {
            if (m_HubSubscribed)
                return;
            m_HubSubscribed = true;
            SettingsPanelHub.ControlCenterRequested += OpenOrBringToFront;
            SettingsPanelHub.ControlCenterToggleRequested += Toggle;
            SettingsPanelHub.OpenRequested += OnOtherOverlayRequested;
            SettingsPanelHub.AppsRequested += OnOtherOverlayRequested;
            SettingsPanelHub.EnvironmentsRequested += OnOtherOverlayRequested;
            SettingsPanelHub.EnvironmentsToggleRequested += OnOtherOverlayRequested;
            SettingsPanelHub.MediaPanelRequested += OnOtherOverlayRequested;
            SettingsPanelHub.ShizukuSetupRequested += OnOtherOverlayRequested;
            SettingsPanelHub.CleanSpaceRequested += OnOtherOverlayRequested;
            SettingsPanelHub.NotificationCenterOpenChanged += OnNotificationCenterOpenChanged;
            SettingsPanelHub.TravelModeChanged += OnTravelOrNightChanged;
            SettingsPanelHub.NightLightChanged += OnTravelOrNightChanged;
            SettingsPanelHub.ChromaticAberrationChanged += OnTravelOrNightChanged;
            SettingsPanelHub.CoolingModeChanged += OnCoolingStateChanged;
            ScreenRecorderController.StateChanged += OnRecordingStateChanged;
            TorchManager.TorchChanged += OnTorchChanged;
            EnvironmentManager.IsolationChanged += OnIsolationChanged;
        }

        void UnsubscribeHub()
        {
            if (!m_HubSubscribed)
                return;
            m_HubSubscribed = false;
            SettingsPanelHub.ControlCenterRequested -= OpenOrBringToFront;
            SettingsPanelHub.ControlCenterToggleRequested -= Toggle;
            SettingsPanelHub.OpenRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.AppsRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.EnvironmentsRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.EnvironmentsToggleRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.MediaPanelRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.ShizukuSetupRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.CleanSpaceRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.NotificationCenterOpenChanged -= OnNotificationCenterOpenChanged;
            SettingsPanelHub.TravelModeChanged -= OnTravelOrNightChanged;
            SettingsPanelHub.NightLightChanged -= OnTravelOrNightChanged;
            SettingsPanelHub.ChromaticAberrationChanged -= OnTravelOrNightChanged;
            SettingsPanelHub.CoolingModeChanged -= OnCoolingStateChanged;
            ScreenRecorderController.StateChanged -= OnRecordingStateChanged;
            TorchManager.TorchChanged -= OnTorchChanged;
            EnvironmentManager.IsolationChanged -= OnIsolationChanged;
        }

        public void Toggle()
        {
            if (this == null)
            {
                UnsubscribeHub();
                return;
            }
            if (m_Shown)
                Hide();
            else
                OpenOrBringToFront();
        }

        public void OpenOrBringToFront()
        {
            if (this == null)
            {
                UnsubscribeHub();
                return;
            }
            AppLibrary.DismissGlobal();
            EnsureHubSubscribed();
            EnsureBuilt();
            EnsureBridgeSubscribed();

            m_Shown = true;
            m_OpenedAt = Time.unscaledTime;
            SettingsPanelHub.NotifyControlCenterOpen(true);
            AcquireFocusInputLock();
            SubscribeEmptyClick(true);
            SystemBridge.Instance?.SetFastPoll(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), true);

            if (m_Fusion != null)
            {
                m_Center = m_Fusion.transform.position;
                m_CenterVel = Vector3.zero;
                m_Yaw = SettingsSummoner.IsLookUpBarShown ? SettingsSummoner.LookUpBarYaw : HeadYaw();
                m_Following = false;
                m_YawSpeed = 0f;
            }
            SettingsPanelHub.FocusOverlayYaw = m_Yaw;
            SettingsPanelHub.HasFocusOverlayYaw = true;

            EvaluateArcPanelPose(m_Center, m_Yaw, 0f, out var centerPos, out _);
            m_OriginPillPos = SettingsSummoner.HasLookUpBar
                ? SettingsSummoner.LookUpBarWorldPosition
                : centerPos + Vector3.up * 0.45f;

            if (!m_CenterPanel.gameObject.activeSelf)
                m_AnimProgress = 0.01f;

            PreparePanelForShow(m_LeftPanel);
            PreparePanelForShow(m_CenterPanel);
            PreparePanelForShow(m_RightPanel);
            ApplyPanelTransform();
            RefreshQuickTogglesUi();
            RefreshMediaUi();
        }

        static void PreparePanelForShow(RectTransform panel)
        {
            if (panel == null)
                return;
            SetLayerRecursive(panel, StereoRig.FocusOverlayLayer);
            panel.gameObject.SetActive(true);
        }

        public void Hide()
        {
            var wasShown = m_Shown;
            m_Shown = false;
            SettingsPanelHub.NotifyControlCenterOpen(false);
            if (!SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen && !SettingsPanelHub.IsCoolingConfirmOpen)
                SettingsPanelHub.HasFocusOverlayYaw = false;
            ReleaseFocusInputLock();
            SubscribeEmptyClick(false);
            SystemBridge.Instance?.SetFastPoll(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), false);

            if (m_CenterPanel != null && wasShown)
            {
                m_OriginPillPos = SettingsSummoner.HasLookUpBar
                    ? SettingsSummoner.LookUpBarWorldPosition
                    : m_CenterPanel.position + Vector3.up * 0.45f;
            }
        }

        void OnOtherOverlayRequested()
        {
            if (this == null) { UnsubscribeHub(); return; }
            if (m_Shown)
                Hide();
        }

        void OnNotificationCenterOpenChanged(bool open)
        {
            if (this == null) { UnsubscribeHub(); return; }
            if (open && m_Shown)
                Hide();
        }

        void OnTorchChanged(bool _)
        {
            if (this == null) { UnsubscribeHub(); return; }
            RefreshQuickTogglesUi();
        }

        void OnIsolationChanged(bool _)
        {
            if (this == null) { UnsubscribeHub(); return; }
            RefreshQuickTogglesUi();
        }

        void OnTravelOrNightChanged(bool _)
        {
            if (this == null) { UnsubscribeHub(); return; }
            RefreshQuickTogglesUi();
        }

        void OnCoolingStateChanged(bool _)
        {
            if (this == null) { UnsubscribeHub(); return; }
            RefreshQuickTogglesUi();
        }

        void OnRecordingStateChanged(RecordingState _)
        {
            if (this == null) { UnsubscribeHub(); return; }
            RefreshQuickTogglesUi();
        }

        void OnEmptySpaceClicked()
        {
            if (!m_Shown)
                return;
            if (Time.unscaledTime - m_OpenedAt < k_OutsideCloseGuardSeconds)
                return;
            Hide();
        }

        void SubscribeEmptyClick(bool sub)
        {
            if (m_EmptyClickSubscribed == sub)
                return;
            m_EmptyClickSubscribed = sub;
            if (sub)
                GazePointer.EmptySpaceClicked += OnEmptySpaceClicked;
            else
                GazePointer.EmptySpaceClicked -= OnEmptySpaceClicked;
        }

        StereoRig ResolveRig() => m_Rig != null ? m_Rig : StereoRig.Instance;

        DemoManager ResolveDemos() => m_Demos != null ? m_Demos : GetComponent<DemoManager>() ?? FindAnyObjectByType<DemoManager>();

        PassthroughController ResolvePassthrough()
        {
            if (m_Passthrough != null)
                return m_Passthrough;
            m_Passthrough = FindAnyObjectByType<PassthroughController>();
            return m_Passthrough;
        }

        void AcquireFocusInputLock()
        {
            if (SettingsSummoner.SuppressForFullscreen)
                return;
            GazeCanvas.AllowedLayerMask = (1 << StereoRig.FocusOverlayLayer) | (1 << StereoRig.FullscreenOverlayLayer);
            GazePointer.OverlayCanvasesOnly = true;
            m_HoldsFocusLock = true;
        }

        void ReleaseFocusInputLock()
        {
            if (!m_HoldsFocusLock)
                return;
            m_HoldsFocusLock = false;
            if (!SettingsSummoner.SuppressForFullscreen && !SettingsPanelHub.IsNotificationCenterOpen &&
                !SettingsPanelHub.IsCleanConfirmOpen && !SettingsPanelHub.IsCoolingConfirmOpen)
            {
                GazeCanvas.AllowedLayerMask = ~0;
                GazePointer.OverlayCanvasesOnly = false;
            }
        }

        void ForceClearFocusState()
        {
            m_Shown = false;
            m_AnimProgress = 0f;
            SettingsPanelHub.NotifyControlCenterOpen(false);
            if (!SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen && !SettingsPanelHub.IsCoolingConfirmOpen)
                SettingsPanelHub.HasFocusOverlayYaw = false;
            SubscribeEmptyClick(false);
            ReleaseFocusInputLock();
            SpatialFocusBackdrop.SetOwnerAmount(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), 0f);
            if (!SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen && !SettingsPanelHub.IsCoolingConfirmOpen)
                ResolveRig()?.SetBackgroundBlur(0f);
            SetPanelsActive(false);
        }

        void SetPanelsActive(bool active)
        {
            if (m_LeftPanel != null)
                m_LeftPanel.gameObject.SetActive(active);
            if (m_CenterPanel != null)
                m_CenterPanel.gameObject.SetActive(active);
            if (m_RightPanel != null)
                m_RightPanel.gameObject.SetActive(active);
        }

        void EnsureBridgeSubscribed()
        {
            if (m_Subscribed || SystemBridge.Instance == null)
                return;
            SystemBridge.Instance.MediaChanged += RefreshMediaUi;
            SystemBridge.Instance.QuickSettingsChanged += RefreshQuickTogglesUi;
            m_Subscribed = true;
        }

        void EnsureBuilt()
        {
            if (m_CenterPanel != null)
                return;

            m_BaseUnitScale = M3Theme.DpToMeters(1f, k_Distance);

            // Window 1 (Left): Volume & Shizuku Brightness vertical sliders.
            m_LeftPanel = CreateArcPanel("Control Center - Sliders", k_LeftPanelWidth, k_PanelHeight,
                M3Theme.SurfaceContainerHigh, VisionSurfaceStyle.Frosted, out m_LeftGroup);
            BuildLeftSlidersPanel(m_LeftPanel);
            FinalizeArcPanel(m_LeftPanel);

            // Window 2 (Center): 2x5 quick-toggle grid (Wi-Fi, BT, DND, Luce Notte, Registra / Passthrough, Viaggio, Centra, Torcia, Raffredda).
            m_CenterPanel = CreateArcPanel("Control Center - Quick Controls", k_CenterPanelWidth, k_PanelHeight,
                M3Theme.SurfaceContainerHigh, VisionSurfaceStyle.Frosted, out m_CenterGroup);
            BuildCenterTogglesPanel(m_CenterPanel);
            FinalizeArcPanel(m_CenterPanel);

            // Window 3 (Right): Horizontal rectangular frosted media card with 1:1 album cover.
            m_RightPanel = CreateArcPanel("Control Center - Media", k_RightPanelWidth, k_RightPanelHeight,
                M3Theme.SurfaceContainerHigh, VisionSurfaceStyle.Frosted, out m_RightGroup);
            BuildRightMediaPanel(m_RightPanel);
            FinalizeArcPanel(m_RightPanel);
        }

        RectTransform CreateArcPanel(string name, float width, float height, Color? surface, VisionSurfaceStyle style, out CanvasGroup group)
        {
            var panel = M3.Canvas(name, null, new Vector2(width, height), k_Distance,
                surface, M3Theme.k_ShapePanel, style: style);
            if (panel.TryGetComponent<M3Fade>(out var fade))
                fade.enabled = false;
            group = panel.GetComponent<CanvasGroup>();
            if (group == null)
                group = panel.gameObject.AddComponent<CanvasGroup>();
            panel.gameObject.AddComponent<GazeCanvas>();
            FloatingWindowHandle.Exclude(panel);
            WorldUi.MoveToOwnerScene(panel.gameObject, this);
            return panel;
        }

        static void FinalizeArcPanel(RectTransform panel)
        {
            UiRenderQueue.ApplyRecursive(panel, UiRenderQueue.k_PalmOverlayQueue);
            SetLayerRecursive(panel, StereoRig.FocusOverlayLayer);
            panel.gameObject.SetActive(false);
        }

        void BuildLeftSlidersPanel(RectTransform parent)
        {
            var title = M3.Text("Title", parent, "Volumi e Luce", M3Theme.Type.TitleMedium,
                new Vector2(0f, 162f), new Vector2(360f, 30f), M3Theme.OnSurface, TextAlignmentOptions.Center);
            title.textWrappingMode = TextWrappingModes.NoWrap;

            const float sliderW = 54f;
            const float sliderH = 228f;
            const float y = -18f;
            m_VolumeSlider = BuildVerticalSlider(parent, "Volume Slider", new Vector2(-170f, y), "volume_up", "Media",
                0.70f, val =>
                {
                    SystemBridge.Instance?.SetMediaVolume(val);
                    m_VolumeSlider?.SetIcon(val <= 0.01f ? "volume_off" : "volume_up");
                }, sliderW, sliderH);
            m_CallVolumeSlider = BuildVerticalSlider(parent, "Call Slider", new Vector2(-102f, y), "smartphone", "Chiamate",
                0.75f, val => SystemBridge.Instance?.SetCallVolume(val), sliderW, sliderH);
            m_AlarmVolumeSlider = BuildVerticalSlider(parent, "Alarm Slider", new Vector2(-34f, y), "schedule", "Sveglie",
                0.80f, val => SystemBridge.Instance?.SetAlarmVolume(val), sliderW, sliderH);
            m_NotificationVolumeSlider = BuildVerticalSlider(parent, "Notification Slider", new Vector2(34f, y), "notifications", "Notifiche",
                0.70f, val => SystemBridge.Instance?.SetNotificationVolume(val), sliderW, sliderH);
            m_RingVolumeSlider = BuildVerticalSlider(parent, "Ring Slider", new Vector2(102f, y), "notifications_active", "Suoneria",
                0.75f, val => SystemBridge.Instance?.SetRingVolume(val), sliderW, sliderH);
            m_BrightnessSlider = BuildVerticalSlider(parent, "Brightness Slider", new Vector2(170f, y), "brightness_6", "Luce",
                0.90f, val => SystemBridge.Instance?.SetScreenBrightness(val), sliderW, sliderH);
        }

        void BuildCenterTogglesPanel(RectTransform parent)
        {
            M3.SpriteIcon("HeaderIcon", parent, M3Shapes.ControlCenterSwitches, 20f, new Vector2(-56f, 162f), M3Theme.GlassAccent);
            var title = M3.Text("Title", parent, "Controlli", M3Theme.Type.TitleMedium,
                new Vector2(14f, 162f), new Vector2(124f, 30f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            title.textWrappingMode = TextWrappingModes.NoWrap;

            const float tileSize = 54f;
            m_WifiBtn = BuildQuickTile(parent, "Wifi", new Vector2(-164f, 94f), "wifi", "Wi-Fi", OnWifiClicked, tileSize);
            m_BluetoothBtn = BuildQuickTile(parent, "Bluetooth", new Vector2(-82f, 94f), "bluetooth", "Bluetooth", OnBluetoothClicked, tileSize);
            m_DndBtn = BuildQuickTile(parent, "DND", new Vector2(0f, 94f), "do_not_disturb_on", "Non Disturb.", OnDndClicked, tileSize);
            m_NightLightBtn = BuildQuickTile(parent, "NightLight", new Vector2(82f, 94f), "dark_mode", "Luce Notte", OnNightLightClicked, tileSize);
            m_ChromaticBtn = BuildQuickSpriteTile(parent, "ChromaticFix", new Vector2(164f, 94f), M3Shapes.ChromaticFix, "Ottica CA", OnChromaticAberrationClicked, tileSize);

            m_AirplaneModeBtn = BuildQuickSpriteTile(parent, "AirplaneMode", new Vector2(-164f, -12f), M3Shapes.TravelPlane, "Aereo", OnAirplaneModeClicked, tileSize);
            m_PassthroughBtn = BuildQuickTile(parent, "Passthrough", new Vector2(-82f, -12f), "view_in_ar", "Passthrough", OnPassthroughDarkClicked, tileSize);
            m_TravelModeBtn = BuildQuickSpriteTile(parent, "TravelMode", new Vector2(0f, -12f), M3Shapes.TravelCar, "Viaggio", OnTravelModeClicked, tileSize);
            m_RecenterBtn = BuildQuickTile(parent, "Recenter", new Vector2(82f, -12f), "my_location", "Centra", OnRecenterClicked, tileSize);
            m_TorchBtn = BuildQuickTile(parent, "Torch", new Vector2(164f, -12f), "flashlight_on", "Torcia", OnTorchClicked, tileSize);

            m_RecordBtn = BuildQuickSpriteTile(parent, "Record", new Vector2(-164f, -118f), M3Shapes.ScreenRecord, "Registra", OnRecordClicked, tileSize);
            m_CoolingBtn = BuildQuickSpriteTile(parent, "Cooling", new Vector2(-82f, -118f), M3Shapes.Snowflake, "Raffredda", OnCoolingClicked, tileSize);
            m_BatterySaverBtn = BuildQuickSpriteTile(parent, "BatterySaver", new Vector2(0f, -118f), M3Shapes.BatterySaver, "Risparmio", OnBatterySaverClicked, tileSize);
            m_PreferencesBtn = BuildQuickTile(parent, "Preferences", new Vector2(82f, -118f), "tune", "Preferenze", OnPreferencesClicked, tileSize);
            m_PhoneSettingsBtn = BuildQuickTile(parent, "PhoneSettings", new Vector2(164f, -118f), "settings", "Imp. Tel.", OnPhoneSettingsClicked, tileSize);
        }

        void BuildRightMediaPanel(RectTransform parent)
        {
            // Left square 1:1 album artwork card inside the horizontal rectangular media panel.
            var artPos = new Vector2(-104f, 0f);
            var artSize = new Vector2(184f, 184f);
            var backing = M3.Surface("Album Art Backing", parent, artPos, artSize, s_NoArtColor,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Recessed,
                rimStrength: 0.72f, sheenStrength: 0.35f);
            var placeholder = M3.Icon("Album Art Placeholder", backing.rectTransform, "music_note", 44f,
                Vector2.zero, M3Theme.OnSurfaceVariant);
            m_MediaPlaceholderIcon = placeholder.gameObject;

            m_MediaArt = M3.RoundedScreen("Album Art", parent, artPos, artSize,
                M3Theme.k_ShapeLarge, raycastTarget: true, rimStrength: 0.72f, sheenStrength: 0.35f);
            m_MediaArt.color = Color.white;
            m_MediaArt.gameObject.SetActive(false);

            // Right half: app source, track title, artist/album, and prev/play-pause/next controls.
            M3.Icon("MusicIcon", parent, "music_note", 18f, new Vector2(6f, 68f), M3Theme.GlassAccent);
            m_MediaAppText = M3.Text("AppName", parent, "Multimedia", M3Theme.Type.LabelLarge,
                new Vector2(110f, 68f), new Vector2(178f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_MediaAppText.fontSize = 12f;
            m_MediaAppText.textWrappingMode = TextWrappingModes.NoWrap;
            m_MediaAppText.overflowMode = TextOverflowModes.Ellipsis;

            m_MediaTitleText = M3.Text("TrackTitle", parent, "Nessun brano", M3Theme.Type.TitleMedium,
                new Vector2(98f, 30f), new Vector2(204f, 32f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_MediaTitleText.fontSize = 17f;
            m_MediaTitleText.textWrappingMode = TextWrappingModes.NoWrap;
            m_MediaTitleText.overflowMode = TextOverflowModes.Ellipsis;

            m_MediaArtistText = M3.Text("TrackArtist", parent, "Avvia audio o video", M3Theme.Type.BodyMedium,
                new Vector2(98f, 0f), new Vector2(204f, 24f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_MediaArtistText.textWrappingMode = TextWrappingModes.NoWrap;
            m_MediaArtistText.overflowMode = TextOverflowModes.Ellipsis;

            m_PrevMediaBtn = M3.IconButton("Previous", parent, "skip_previous", M3Button.Variant.Tonal,
                new Vector2(34f, -58f), () => SystemBridge.Instance?.MediaPrevious(), 46f);
            m_PlayPauseMediaBtn = M3.IconButton("PlayPause", parent, "play_arrow", M3Button.Variant.Filled,
                new Vector2(98f, -58f), () => SystemBridge.Instance?.MediaTogglePlayPause(), 56f);
            m_NextMediaBtn = M3.IconButton("Next", parent, "skip_next", M3Button.Variant.Tonal,
                new Vector2(162f, -58f), () => SystemBridge.Instance?.MediaNext(), 46f);
        }

        VerticalControlSlider BuildVerticalSlider(RectTransform parent, string name, Vector2 pos, string icon, string label,
            float initialValue, Action<float> onChanged, float sliderW = 54f, float sliderH = 228f)
        {
            var root = M3.Group(name, parent, pos, new Vector2(sliderW, sliderH + 34f));
            var track = M3.Surface("Track", root, new Vector2(0f, 14f), new Vector2(sliderW, sliderH),
                M3Theme.GlassRecessed, 22f, raycastTarget: true, style: VisionSurfaceStyle.Recessed,
                rimStrength: 0.72f, sheenStrength: 0.55f);

            var fill = M3.Surface("Fill", track.rectTransform, Vector2.zero, new Vector2(0f, sliderH * initialValue),
                M3Theme.Primary, 20f, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                rimStrength: 0.55f, sheenStrength: 0.70f);
            var fillRect = fill.rectTransform;
            fillRect.anchorMin = new Vector2(0f, 0f);
            fillRect.anchorMax = new Vector2(1f, 0f);
            fillRect.pivot = new Vector2(0.5f, 0f);
            fillRect.anchoredPosition = Vector2.zero;

            var percentText = M3.Text("Percent", track.rectTransform, $"{Mathf.RoundToInt(initialValue * 100f)}%",
                M3Theme.Type.LabelLarge, new Vector2(0f, sliderH * 0.5f - 20f), new Vector2(sliderW - 4f, 20f),
                M3Theme.OnSurface, TextAlignmentOptions.Center);
            percentText.fontSize = 11f;

            var iconText = M3.Icon("Icon", track.rectTransform, icon, 21f, new Vector2(0f, -sliderH * 0.5f + 22f),
                M3Theme.OnPrimary);

            var caption = M3.Text("Label", root, label, M3Theme.Type.LabelLarge,
                new Vector2(0f, -sliderH * 0.5f - 2f), new Vector2(sliderW + 14f, 20f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            caption.fontSize = 10.5f;
            caption.textWrappingMode = TextWrappingModes.NoWrap;

            var slider = track.gameObject.AddComponent<VerticalControlSlider>();
            slider.Initialize(track.rectTransform, fillRect, iconText, percentText, sliderH);
            slider.SetValueWithoutNotify(initialValue);
            if (onChanged != null)
                slider.Changed += onChanged;
            return slider;
        }

        M3Button BuildQuickTile(RectTransform parent, string name, Vector2 pos, string icon, string label,
            UnityEngine.Events.UnityAction onClick, float btnSize = 58f)
        {
            var group = M3.Group($"{name} Tile", parent, pos, new Vector2(78f, 92f));
            var btn = M3.IconButton(name, group, icon, M3Button.Variant.Tonal, new Vector2(0f, 12f), onClick, btnSize);
            var txt = M3.Text("Caption", group, label, M3Theme.Type.LabelLarge,
                new Vector2(0f, -33f), new Vector2(80f, 20f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            txt.fontSize = 10.5f;
            txt.textWrappingMode = TextWrappingModes.NoWrap;
            return btn;
        }

        M3Button BuildQuickSpriteTile(RectTransform parent, string name, Vector2 pos, Sprite sprite, string label,
            UnityEngine.Events.UnityAction onClick, float btnSize = 58f)
        {
            var group = M3.Group($"{name} Tile", parent, pos, new Vector2(78f, 92f));
            var btn = M3.SpriteIconButton(name, group, sprite, M3Button.Variant.Tonal, new Vector2(0f, 12f), onClick, btnSize);
            var txt = M3.Text("Caption", group, label, M3Theme.Type.LabelLarge,
                new Vector2(0f, -33f), new Vector2(80f, 20f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
            txt.fontSize = 10.5f;
            txt.textWrappingMode = TextWrappingModes.NoWrap;
            return btn;
        }

        void RefreshQuickTogglesUi()
        {
            if (m_CenterPanel == null)
                return;
            var bridge = SystemBridge.Instance;
            var vol = bridge != null ? bridge.MediaVolume01 : 0.7f;
            var callVol = bridge != null ? bridge.CallVolume01 : 0.75f;
            var alarmVol = bridge != null ? bridge.AlarmVolume01 : 0.80f;
            var notifVol = bridge != null ? bridge.NotificationVolume01 : 0.70f;
            var ringVol = bridge != null ? bridge.RingVolume01 : 0.75f;
            var bri = bridge != null ? bridge.ScreenBrightness01 : 0.9f;

            if (m_VolumeSlider != null)
            {
                m_VolumeSlider.SetValueWithoutNotify(vol);
                m_VolumeSlider.SetIcon(vol <= 0.01f ? "volume_off" : "volume_up");
            }
            if (m_CallVolumeSlider != null)
                m_CallVolumeSlider.SetValueWithoutNotify(callVol);
            if (m_AlarmVolumeSlider != null)
                m_AlarmVolumeSlider.SetValueWithoutNotify(alarmVol);
            if (m_NotificationVolumeSlider != null)
                m_NotificationVolumeSlider.SetValueWithoutNotify(notifVol);
            if (m_RingVolumeSlider != null)
                m_RingVolumeSlider.SetValueWithoutNotify(ringVol);
            if (m_BrightnessSlider != null)
                m_BrightnessSlider.SetValueWithoutNotify(bri);

            if (m_WifiBtn != null)
                m_WifiBtn.Selected = bridge == null || bridge.WifiEnabled;
            if (m_BluetoothBtn != null)
                m_BluetoothBtn.Selected = bridge == null || bridge.BluetoothEnabled;
            if (m_DndBtn != null)
                m_DndBtn.Selected = bridge != null && bridge.DoNotDisturbEnabled;
            if (m_NightLightBtn != null)
                m_NightLightBtn.Selected = SettingsPanelHub.NightLightEnabled;
            if (m_ChromaticBtn != null)
                m_ChromaticBtn.Selected = SettingsPanelHub.ChromaticAberrationFix;
            if (m_RecordBtn != null)
                m_RecordBtn.Selected = ScreenRecorderController.IsActive;
            if (m_AirplaneModeBtn != null)
                m_AirplaneModeBtn.Selected = bridge != null && bridge.AirplaneModeEnabled;

            var pt = ResolvePassthrough();
            var passthroughVisible = pt != null && pt.IsOn && !EnvironmentManager.IsIsolated;
            if (m_PassthroughBtn != null)
            {
                m_PassthroughBtn.Selected = passthroughVisible;
                m_PassthroughBtn.Icon = passthroughVisible ? "view_in_ar" : "visibility_off";
            }
            if (m_TravelModeBtn != null)
                m_TravelModeBtn.Selected = SettingsPanelHub.TravelMode;
            if (m_TorchBtn != null)
                m_TorchBtn.Selected = TorchManager.IsTorchOn;
            if (m_CoolingBtn != null)
                m_CoolingBtn.Selected = SettingsPanelHub.CoolingMode;
            if (m_BatterySaverBtn != null)
                m_BatterySaverBtn.Selected = bridge != null && bridge.BatterySaverEnabled;
            if (m_PreferencesBtn != null)
                m_PreferencesBtn.Selected = ResolveDemos()?.IsRunningId("settings") ?? false;
        }

        void RefreshMediaUi()
        {
            if (m_RightPanel == null)
                return;
            var bridge = SystemBridge.Instance;
            var media = bridge != null ? bridge.CurrentMedia : default;
            var art = bridge != null ? bridge.MediaArtTexture : null;

            if (m_MediaArt != null)
            {
                if (art != null)
                {
                    m_MediaArt.texture = art;
                    m_MediaArt.uvRect = AppLibrary.ComputeSquareCoverUvRect(art.width, art.height);
                    m_MediaArt.color = Color.white;
                    m_MediaArt.gameObject.SetActive(true);
                    if (m_MediaPlaceholderIcon != null)
                        m_MediaPlaceholderIcon.SetActive(false);
                }
                else
                {
                    m_MediaArt.texture = null;
                    m_MediaArt.gameObject.SetActive(false);
                    if (m_MediaPlaceholderIcon != null)
                        m_MediaPlaceholderIcon.SetActive(true);
                }
            }

            if (media.HasSession)
            {
                m_MediaAppText.text = string.IsNullOrEmpty(media.PackageName) ? AppLocalization.Translate("In riproduzione") : media.PackageName;
                m_MediaTitleText.text = string.IsNullOrEmpty(media.Title) ? AppLocalization.Translate("Senza titolo") : media.Title;
                m_MediaArtistText.text = string.IsNullOrEmpty(media.Artist)
                    ? (media.Album ?? "")
                    : (string.IsNullOrEmpty(media.Album) ? media.Artist : $"{media.Artist} • {media.Album}");
            }
            else
            {
                m_MediaAppText.text = AppLocalization.Translate("Multimedia");
                m_MediaTitleText.text = AppLocalization.Translate("Nessun brano");
                m_MediaArtistText.text = AppLocalization.Translate("Avvia audio o video");
            }

            if (m_PlayPauseMediaBtn != null)
                m_PlayPauseMediaBtn.Icon = media.HasSession && media.IsPlaying ? "pause" : "play_arrow";
        }

        void OnWifiClicked() => SystemBridge.Instance?.ToggleWifi();

        void OnBluetoothClicked() => SystemBridge.Instance?.ToggleBluetooth();

        void OnDndClicked() => SystemBridge.Instance?.ToggleDoNotDisturb();

        void OnPassthroughDarkClicked()
        {
            var pt = ResolvePassthrough();
            if (EnvironmentManager.IsIsolated)
            {
                if (SettingsPanelHub.CoolingMode)
                {
                    var confirm = CoolingConfirmWindow.EnsureInstance(this);
                    Hide();
                    if (SettingsPanelHub.HasCoolingExitConfirmHandler)
                        SettingsPanelHub.RequestCoolingExitConfirm(RefreshQuickTogglesUi);
                    else
                        confirm?.OpenExitConfirm(RefreshQuickTogglesUi);
                    return;
                }
                EnvironmentManager.SetIsolatedGlobal(false);
                pt?.Choose(true);
            }
            else
            {
                pt?.Choose(false);
                EnvironmentManager.SelectEnvironmentByIdGlobal("dark_cinema");
                EnvironmentManager.SetIsolatedGlobal(true);
            }
            RefreshQuickTogglesUi();
        }

        void OnRecenterClicked()
        {
            SettingsSummoner.RecenterAllGlobal();
            if (m_Fusion != null)
            {
                m_Center = m_Fusion.transform.position;
                m_Yaw = HeadYaw();
                m_Following = false;
                m_YawSpeed = 0f;
                SettingsPanelHub.FocusOverlayYaw = m_Yaw;
                SettingsPanelHub.HasFocusOverlayYaw = true;
                ApplyPanelTransform();
            }
        }

        void OnTorchClicked()
        {
            TorchManager.ToggleGlobal();
            RefreshQuickTogglesUi();
        }

        public void ToggleTravelMode() => OnTravelModeClicked();

        public void ToggleNightLight() => OnNightLightClicked();

        public void ToggleChromaticAberration() => OnChromaticAberrationClicked();

        public void ToggleScreenRecording() => OnRecordClicked();

        public void ToggleCoolingMode() => OnCoolingClicked();

        public void ToggleBatterySaver() => OnBatterySaverClicked();

        public void ToggleAirplaneMode() => OnAirplaneModeClicked();

        public void OpenPreferences() => OnPreferencesClicked();

        public void OpenPhoneSettings() => OnPhoneSettingsClicked();

        void OnTravelModeClicked()
        {
            SettingsPanelHub.SetTravelMode(!SettingsPanelHub.TravelMode);
            RefreshQuickTogglesUi();
        }

        void OnNightLightClicked()
        {
            SettingsPanelHub.SetNightLightEnabled(!SettingsPanelHub.NightLightEnabled);
            RefreshQuickTogglesUi();
        }

        void OnChromaticAberrationClicked()
        {
            SettingsPanelHub.SetChromaticAberrationFix(!SettingsPanelHub.ChromaticAberrationFix);
            RefreshQuickTogglesUi();
        }

        void OnRecordClicked()
        {
            ScreenRecorderController.ToggleStartStopGlobal();
            RefreshQuickTogglesUi();
        }

        void OnCoolingClicked()
        {
            ThermalCoolingController.EnsureInstance();
            if (SettingsPanelHub.CoolingMode)
            {
                SettingsPanelHub.SetCoolingMode(false);
                RefreshQuickTogglesUi();
                return;
            }
            var confirm = FindAnyObjectByType<CoolingConfirmWindow>();
            if (confirm == null)
                confirm = gameObject.AddComponent<CoolingConfirmWindow>();
            Hide();
            if (SettingsPanelHub.HasCoolingConfirmHandler)
                SettingsPanelHub.RequestCoolingConfirm();
            else
                confirm.Open();
        }

        void OnBatterySaverClicked()
        {
            SystemBridge.Instance?.ToggleBatterySaver();
            RefreshQuickTogglesUi();
        }

        void OnAirplaneModeClicked()
        {
            SystemBridge.Instance?.ToggleAirplaneMode();
            RefreshQuickTogglesUi();
        }

        void OnPreferencesClicked()
        {
            Hide();
            ResolveDemos()?.EnterById("settings");
        }

        void OnPhoneSettingsClicked()
        {
            Hide();
            PhoneAppShortcutStore.LaunchPackage(ResolveDemos(), "com.android.settings", "Impostazioni Telefono");
        }

        void LateUpdate()
        {
            if (m_Shown && (SettingsSummoner.SuppressForFullscreen || SettingsSummoner.IsPanelOpen))
                Hide();

            var dt = Time.unscaledDeltaTime;
            var target = m_Shown ? 1f : 0f;
            var ownerId = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
            if (!Mathf.Approximately(m_AnimProgress, target))
            {
                var dur = m_Shown ? k_OpenDuration : k_CloseDuration;
                m_AnimProgress = Mathf.MoveTowards(m_AnimProgress, target, dt / Mathf.Max(0.01f, dur));
                var eased = m_AnimProgress * m_AnimProgress * (3f - 2f * m_AnimProgress);
                SpatialFocusBackdrop.SetOwnerAmount(ownerId, eased);
                if (!SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen && !SettingsPanelHub.IsCoolingConfirmOpen)
                    ResolveRig()?.SetBackgroundBlur(eased);
                if (!m_Shown && m_AnimProgress <= 0.001f)
                    SetPanelsActive(false);
            }

            if (m_CenterPanel == null || !m_CenterPanel.gameObject.activeInHierarchy || m_Fusion == null)
                return;

            m_Center = Vector3.SmoothDamp(m_Center, m_Fusion.transform.position, ref m_CenterVel,
                k_PositionSmoothTime, Mathf.Infinity, dt);
            var deadZone = k_TriptychHalfSpanDeg + SettingsSummoner.k_FollowMargin;
            m_Yaw = SettingsSummoner.FollowYaw(m_Yaw, HeadYaw(), deadZone, ref m_Following, ref m_YawSpeed, dt);
            if (m_Shown)
                SettingsPanelHub.FocusOverlayYaw = m_Yaw;
            ApplyPanelTransform();
        }

        void ApplyPanelTransform()
        {
            var pillPos = SettingsSummoner.HasLookUpBar ? SettingsSummoner.LookUpBarWorldPosition : m_OriginPillPos;
            var pillRight = Quaternion.Euler(0f, m_Yaw, 0f) * Vector3.right;
            ApplySingleArcPanel(m_LeftPanel, m_LeftGroup, k_LeftYawOffsetDeg, pillPos - pillRight * k_OriginSpreadMeters);
            ApplySingleArcPanel(m_CenterPanel, m_CenterGroup, 0f, pillPos);
            ApplySingleArcPanel(m_RightPanel, m_RightGroup, k_RightYawOffsetDeg, pillPos + pillRight * k_OriginSpreadMeters);
        }

        void ApplySingleArcPanel(RectTransform panel, CanvasGroup group, float yawOffsetDeg, Vector3 originPos)
        {
            if (panel == null)
                return;
            EvaluateArcPanelPose(m_Center, m_Yaw, yawOffsetDeg, out var targetPos, out var targetRot);
            EvaluateDropTransition(m_AnimProgress, originPos, targetPos, out var pos, out var scaleFactor, out var alpha);

            panel.SetPositionAndRotation(pos, targetRot);
            panel.localScale = Vector3.one * (m_BaseUnitScale * scaleFactor);
            if (group != null)
            {
                group.alpha = alpha;
                group.blocksRaycasts = m_Shown;
                group.interactable = m_AnimProgress >= 0.4f;
            }
        }

        float HeadYaw()
        {
            if (m_Fusion == null)
                return 0f;
            var flat = Vector3.ProjectOnPlane(m_Fusion.transform.forward, Vector3.up);
            return flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized).eulerAngles.y : m_Yaw;
        }

        static void SetLayerRecursive(Transform root, int layer)
        {
            if (root == null)
                return;
            root.gameObject.layer = layer;
            for (var i = 0; i < root.childCount; i++)
                SetLayerRecursive(root.GetChild(i), layer);
        }
    }
}
