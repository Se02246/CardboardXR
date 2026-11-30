using System;
using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos
{
    public enum NotificationBannerPhase
    {
        Hidden = 0,
        HudFollow = 1,
        Frozen = 2,
        AbsorbingToPill = 3,
    }

    // Pure 3-phase state machine & spring kinematics for incoming spatial notifications:
    //   Phase 1 (HudFollow): Glued to the upper FOV edge like a rearview mirror (follows yaw/pitch).
    //     - If ignored for 4s, silently re-absorbs into the top Dynamic Pill with a luminous unread dot.
    //   Phase 2 (Frozen): Looking up >= 25 deg nails the banner in 3D space at 30 deg & 1.40 m,
    //     spring-expands it, reveals full text, and shows "Rispondi" / "Chiudi".
    //   Phase 3 (AbsorbingToPill): Lowering gaze below 15 deg keeps the banner fixed overhead for 1s,
    //     then dissolves it smoothly into the top Dynamic Pill.
    public static class NotificationBannerRules
    {
        public const float k_TopFovOffsetDeg = 17f;
        public const float k_HudDistanceMeters = 1.28f;
        public const float k_FreezePitchUpDeg = 25f;
        public const float k_FreezeAnchorPitchDeg = 30f;
        public const float k_FreezeAnchorDistanceMeters = 1.40f;
        public const float k_LookDownDismissPitchDeg = 15f;
        public const float k_LookAwayDismissSeconds = 1.0f;
        public const float k_IgnoreTimeoutSeconds = 4.0f;
        public const float k_AbsorbDurationSeconds = 0.34f;

        public struct State
        {
            public NotificationBannerPhase Phase;
            public float ElapsedSeconds;
            public float LookAwaySeconds;
            public float AbsorbProgress;
            public float PitchDeg;
            public float YawDeg;
            public float DistanceMeters;
            public Vector3 FrozenAnchorOrigin;
            public float FrozenYawDeg;
            public bool IgnoredIntoPill;
            public bool ShouldMarkUnreadDot;
        }

        public static State CreateInitial(float headPitchUpDeg, float headYawDeg, Vector3 headPosition) => new()
        {
            Phase = NotificationBannerPhase.HudFollow,
            ElapsedSeconds = 0f,
            LookAwaySeconds = 0f,
            AbsorbProgress = 0f,
            PitchDeg = Mathf.Clamp(headPitchUpDeg + k_TopFovOffsetDeg, -72f, 72f),
            YawDeg = headYawDeg,
            DistanceMeters = k_HudDistanceMeters,
            FrozenAnchorOrigin = headPosition,
            FrozenYawDeg = headYawDeg,
            IgnoredIntoPill = false,
            ShouldMarkUnreadDot = false,
        };

        public static void Step(ref State state, float headPitchUpDeg, float headYawDeg, Vector3 headPosition,
            float dt, bool isHovered, float ignoreTimeoutSeconds = k_IgnoreTimeoutSeconds)
        {
            var safeDt = Mathf.Max(0f, dt);

            switch (state.Phase)
            {
                case NotificationBannerPhase.HudFollow:
                {
                    state.ElapsedSeconds += safeDt;
                    if (headPitchUpDeg >= k_FreezePitchUpDeg)
                    {
                        state.Phase = NotificationBannerPhase.Frozen;
                        state.LookAwaySeconds = 0f;
                        state.PitchDeg = k_FreezeAnchorPitchDeg;
                        state.YawDeg = headYawDeg;
                        state.FrozenYawDeg = headYawDeg;
                        state.FrozenAnchorOrigin = headPosition;
                        state.DistanceMeters = k_FreezeAnchorDistanceMeters;
                        return;
                    }

                    state.PitchDeg = Mathf.Clamp(headPitchUpDeg + k_TopFovOffsetDeg, -72f, 72f);
                    state.YawDeg = headYawDeg;
                    state.DistanceMeters = k_HudDistanceMeters;

                    if (!isHovered && state.ElapsedSeconds >= ignoreTimeoutSeconds)
                    {
                        state.Phase = NotificationBannerPhase.AbsorbingToPill;
                        state.AbsorbProgress = 0f;
                        state.IgnoredIntoPill = true;
                        state.ShouldMarkUnreadDot = true;
                    }
                    break;
                }

                case NotificationBannerPhase.Frozen:
                {
                    state.PitchDeg = k_FreezeAnchorPitchDeg;
                    state.YawDeg = state.FrozenYawDeg;
                    state.DistanceMeters = k_FreezeAnchorDistanceMeters;

                    if (headPitchUpDeg < k_LookDownDismissPitchDeg && !isHovered)
                    {
                        state.LookAwaySeconds += safeDt;
                        if (state.LookAwaySeconds >= k_LookAwayDismissSeconds)
                        {
                            state.Phase = NotificationBannerPhase.AbsorbingToPill;
                            state.AbsorbProgress = 0f;
                            state.IgnoredIntoPill = false;
                            state.ShouldMarkUnreadDot = true;
                        }
                    }
                    else
                    {
                        state.LookAwaySeconds = 0f;
                    }
                    break;
                }

                case NotificationBannerPhase.AbsorbingToPill:
                {
                    state.AbsorbProgress = Mathf.Clamp01(state.AbsorbProgress +
                                                         safeDt / Mathf.Max(0.05f, k_AbsorbDurationSeconds));
                    if (state.AbsorbProgress >= 1f)
                        state.Phase = NotificationBannerPhase.Hidden;
                    break;
                }
            }
        }

        public static void StepExpandSpring(ref float value, ref float velocity, float target, float dt,
            float stiffness = 260f, float damping = 16f)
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

        public static Vector3 ComputeWorldPosition(Vector3 origin, float pitchUpDeg, float yawDeg, float distanceMeters)
        {
            var dir = Quaternion.Euler(-pitchUpDeg, yawDeg, 0f) * Vector3.forward;
            return origin + dir * distanceMeters;
        }
    }

    // Renders live incoming phone notifications with 3-phase HUD/Look-Up-Freeze/Absorb kinematics.
    public class NotificationOverlayController : MonoBehaviour
    {
        public const float k_CompactWidth = 480f;
        public const float k_CompactHeight = 96f;
        public const float k_ExpandedWidth = 524f;
        public const float k_ExpandedHeight = 196f;
        const float k_ThermalAutoDismissSeconds = 14.0f;
        const float k_CallRingTimeoutSeconds = 35.0f;

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] DemoManager m_Demos;
        [SerializeField] GazePointer m_Gaze;

        RectTransform m_Panel;
        CanvasGroup m_CanvasGroup;
        Image m_HitSurface;
        RawImage m_AppIcon;
        Image m_BadgeBg;
        TMP_Text m_BadgeInitial;
        TMP_Text m_HeaderText;
        TMP_Text m_TitleText;
        TMP_Text m_BodyText;
        M3Button m_ThermalActivateBtn;
        M3Button m_TopDismissBtn;
        RectTransform m_ActionsRow;
        CanvasGroup m_ActionsGroup;
        M3Button m_ReplyBtn;
        M3Button m_CloseBtn;
        RectTransform m_CallActionsRow;
        CanvasGroup m_CallActionsGroup;
        M3Button m_CallAnswerBtn;
        M3Button m_CallSilenceBtn;
        M3Button m_CallDeclineBtn;

        SystemBridge.NotificationItem m_Current;
        SystemBridge.IncomingCallInfo m_IncomingCall;
        NotificationBannerRules.State m_State;
        bool m_IsThermalAlert;
        bool m_IsIncomingCall;
        bool m_CallSilenced;
        bool m_IsShown;
        bool m_Subscribed;
        float m_CurrentPitch;
        float m_CurrentYaw;
        float m_CurrentDistance = NotificationBannerRules.k_HudDistanceMeters;
        Vector3 m_CurrentOrigin;
        float m_BaseUnitScale = 1f;
        float m_FadeAlpha;
        float m_Expand;
        float m_ExpandVel;
        bool m_HasExpandedText;
        bool m_AbsorbSnapshotTaken;
        Vector3 m_AbsorbStartPos;
        Vector3 m_AbsorbStartScale = Vector3.one;

        public bool IsShown => m_IsShown;
        public bool IsThermalAlertShown => m_IsShown && m_IsThermalAlert;
        public bool IsIncomingCallShown => m_IsShown && m_IsIncomingCall;
        public bool IsIncomingVideoCall => m_IsShown && m_IsIncomingCall && m_IncomingCall.IsVideoCall;
        public bool IsCallSilenced => m_CallSilenced;
        public NotificationBannerPhase CurrentPhase => m_State.Phase;
        public M3Button ThermalActivateButton => m_ThermalActivateBtn;
        public M3Button ReplyButton => m_ReplyBtn;
        public M3Button CloseActionButton => m_CloseBtn;
        public RectTransform ActionsRow => m_ActionsRow;
        public RectTransform CallActionsRow => m_CallActionsRow;
        public M3Button CallAnswerButton => m_CallAnswerBtn;
        public M3Button CallSilenceButton => m_CallSilenceBtn;
        public M3Button CallDeclineButton => m_CallDeclineBtn;
        public TMP_Text BodyText => m_BodyText;

        void OnEnable()
        {
            SettingsSummoner.PreferredLookUpYawProvider = GetPreferredLookUpYaw;
            SettingsPanelHub.ThermalAlertRequested += ShowThermalAlert;
        }

        void OnDisable()
        {
            SettingsPanelHub.ThermalAlertRequested -= ShowThermalAlert;
            if (SettingsSummoner.PreferredLookUpYawProvider == GetPreferredLookUpYaw)
                SettingsSummoner.PreferredLookUpYawProvider = null;
        }

        void Start()
        {
            EnsureBridgeSubscribed();
            if (FindAnyObjectByType<SystemAlertPopupWindow>() == null)
                gameObject.AddComponent<SystemAlertPopupWindow>();
        }

        void OnDestroy()
        {
            if (m_Subscribed && SystemBridge.Instance != null)
            {
                SystemBridge.Instance.IncomingNotification -= OnIncomingNotification;
                SystemBridge.Instance.IncomingCallChanged -= OnIncomingCallChanged;
            }
            m_Subscribed = false;
        }

        float? GetPreferredLookUpYaw() =>
            m_IsShown && m_State.Phase == NotificationBannerPhase.Frozen
                ? m_State.FrozenYawDeg
                : (float?)null;

        void EnsureBridgeSubscribed()
        {
            if (m_Subscribed || SystemBridge.Instance == null)
                return;
            SystemBridge.Instance.IncomingNotification += OnIncomingNotification;
            SystemBridge.Instance.IncomingCallChanged += OnIncomingCallChanged;
            m_Subscribed = true;
            if (SystemBridge.Instance.ActiveIncomingCall.HasIncomingCall)
                OnIncomingCallChanged(SystemBridge.Instance.ActiveIncomingCall);
        }

        public void ShowIncomingCallForTesting(SystemBridge.IncomingCallInfo call) => OnIncomingCallChanged(call);

        void OnIncomingCallChanged(SystemBridge.IncomingCallInfo call)
        {
            if (!call.HasIncomingCall)
            {
                if (m_IsIncomingCall)
                    DismissBanner();
                return;
            }
            if (SettingsSummoner.SuppressForFullscreen || SettingsPanelHub.IsNotificationCenterOpen)
                return;

            EnsureBuilt();
            m_IsThermalAlert = false;
            m_IsIncomingCall = true;
            m_CallSilenced = false;
            m_IncomingCall = call;
            m_Current = default;
            ApplyStandardCompactLayout();

            var appLabel = string.IsNullOrEmpty(call.AppName) ? call.PackageName : call.AppName;
            m_HeaderText.color = call.IsVideoCall ? new Color(0.32f, 0.88f, 0.96f, 1f) : new Color(0.34f, 0.88f, 0.56f, 1f);
            m_HeaderText.text = AppLocalization.Translate(call.IsVideoCall ? $"Videochiamata • {appLabel}" : $"Chiamata • {appLabel}");
            m_TitleText.text = string.IsNullOrEmpty(call.CallerName) ? appLabel : call.CallerName;
            m_BodyText.text = string.IsNullOrEmpty(call.Text)
                ? AppLocalization.Translate(call.IsVideoCall ? "Videochiamata in arrivo (camera esterna)" : "Chiamata in arrivo")
                : call.Text;
            if (m_CallSilenceBtn != null)
                m_CallSilenceBtn.Selected = false;

            var iconTex = SystemBridge.Instance != null ? SystemBridge.Instance.GetAppIcon(call.PackageName) : null;
            if (iconTex != null)
            {
                m_AppIcon.texture = iconTex;
                m_AppIcon.gameObject.SetActive(true);
                m_BadgeBg.gameObject.SetActive(false);
            }
            else
            {
                m_AppIcon.gameObject.SetActive(false);
                m_BadgeBg.gameObject.SetActive(true);
                m_BadgeBg.color = call.IsVideoCall ? new Color(0.12f, 0.56f, 0.72f, 1f) : new Color(0.14f, 0.62f, 0.34f, 1f);
                m_BadgeInitial.text = string.IsNullOrEmpty(appLabel) ? "C" : appLabel.Substring(0, 1).ToUpperInvariant();
            }

            StartPresentation();
        }

        public void ShowNotificationForTesting(SystemBridge.NotificationItem item) => OnIncomingNotification(item);

        void OnIncomingNotification(SystemBridge.NotificationItem item)
        {
            if (SystemBridge.Instance != null && SystemBridge.Instance.DoNotDisturbEnabled)
                return;

            if (SettingsSummoner.SuppressForFullscreen || SettingsPanelHub.IsNotificationCenterOpen)
                return;

            EnsureBuilt();
            m_IsThermalAlert = false;
            m_IsIncomingCall = false;
            m_CallSilenced = false;
            m_Current = item;
            ApplyStandardCompactLayout();

            var appLabel = string.IsNullOrEmpty(item.AppName) ? item.PackageName : item.AppName;
            var timeStr = SystemBridge.FormatTimestamp(item.PostTimeMs);
            m_HeaderText.text = string.IsNullOrEmpty(timeStr) ? appLabel : $"{appLabel} • {timeStr}";
            m_TitleText.text = string.IsNullOrEmpty(item.Title) ? appLabel : item.Title;
            m_BodyText.text = string.IsNullOrEmpty(item.Text) ? AppLocalization.Translate("Nuova notifica") : item.Text;

            var iconTex = SystemBridge.Instance != null ? SystemBridge.Instance.GetAppIcon(item.PackageName) : null;
            if (iconTex != null)
            {
                m_AppIcon.texture = iconTex;
                m_AppIcon.gameObject.SetActive(true);
                m_BadgeBg.gameObject.SetActive(false);
            }
            else
            {
                m_AppIcon.gameObject.SetActive(false);
                m_BadgeBg.gameObject.SetActive(true);
                m_BadgeInitial.text = string.IsNullOrEmpty(appLabel) ? "!" : appLabel.Substring(0, 1).ToUpperInvariant();
            }

            StartPresentation();
        }

        void EnsureBuilt()
        {
            if (m_Panel != null)
                return;

            m_Panel = M3.Canvas("Notification Overlay", null, new Vector2(k_CompactWidth, k_CompactHeight),
                NotificationBannerRules.k_HudDistanceMeters, M3Theme.SurfaceContainerHigh, M3Theme.k_ShapePanel);
            if (m_Panel.TryGetComponent<Image>(out var panelBg))
                panelBg.raycastTarget = false;
            if (m_Panel.TryGetComponent<M3Fade>(out var fade))
                fade.enabled = false;
            m_CanvasGroup = m_Panel.GetComponent<CanvasGroup>();
            if (m_CanvasGroup == null)
                m_CanvasGroup = m_Panel.gameObject.AddComponent<CanvasGroup>();
            m_BaseUnitScale = M3Theme.DpToMeters(1f, NotificationBannerRules.k_HudDistanceMeters);
            m_Panel.gameObject.AddComponent<GazeCanvas>();
            FloatingWindowHandle.Exclude(m_Panel);
            WorldUi.MoveToOwnerScene(m_Panel.gameObject, this);

            m_HitSurface = M3.Surface("Open Hitbox", m_Panel, new Vector2(-24f, 0f),
                new Vector2(k_CompactWidth - 64f, k_CompactHeight),
                Color.clear, M3Theme.k_ShapePanel, raycastTarget: true, style: VisionSurfaceStyle.Pure);
            var openBtn = m_HitSurface.gameObject.AddComponent<Button>();
            openBtn.transition = Selectable.Transition.None;
            openBtn.targetGraphic = m_HitSurface;
            openBtn.onClick.AddListener(OnBannerClicked);

            m_BadgeBg = M3.Surface("Badge", m_Panel, new Vector2(-192f, 0f), new Vector2(52f, 52f),
                M3Theme.PrimaryContainer, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy);
            m_BadgeInitial = M3.Text("Initial", m_BadgeBg.rectTransform, "!", M3Theme.Type.HeadlineSmall,
                Vector2.zero, new Vector2(44f, 44f), Color.white, TextAlignmentOptions.Center);

            m_AppIcon = M3.RoundedScreen("App Icon", m_Panel, new Vector2(-192f, 0f), new Vector2(52f, 52f),
                M3Theme.k_ShapeFull, raycastTarget: false, rimStrength: 0.65f, sheenStrength: 0.35f);
            m_AppIcon.gameObject.SetActive(false);

            m_HeaderText = M3.Text("Header", m_Panel, "", M3Theme.Type.LabelLarge,
                new Vector2(14f, 26f), new Vector2(326f, 22f), M3Theme.GlassAccent, TextAlignmentOptions.Left);
            m_HeaderText.textWrappingMode = TextWrappingModes.NoWrap;
            m_HeaderText.overflowMode = TextOverflowModes.Ellipsis;

            m_TitleText = M3.Text("Title", m_Panel, "", M3Theme.Type.TitleMedium,
                new Vector2(14f, 2f), new Vector2(326f, 24f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_TitleText.textWrappingMode = TextWrappingModes.NoWrap;
            m_TitleText.overflowMode = TextOverflowModes.Ellipsis;

            m_BodyText = M3.Text("Body", m_Panel, "", M3Theme.Type.BodyMedium,
                new Vector2(14f, -24f), new Vector2(326f, 26f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_BodyText.textWrappingMode = TextWrappingModes.NoWrap;
            m_BodyText.overflowMode = TextOverflowModes.Ellipsis;

            m_ThermalActivateBtn = M3.Button("Attiva Cooling", m_Panel, "Attiva", M3Button.Variant.Filled,
                new Vector2(138f, 0f), OnThermalActivateClicked, width: 88f);
            m_ThermalActivateBtn.gameObject.SetActive(false);

            m_TopDismissBtn = M3.IconButton("Dismiss", m_Panel, "close", M3Button.Variant.Tonal,
                new Vector2(204f, 0f), OnDismissClicked, 36f);

            m_ActionsRow = M3.Group("Banner Actions", m_Panel, new Vector2(0f, -66f), new Vector2(460f, 44f));
            m_ActionsGroup = m_ActionsRow.gameObject.AddComponent<CanvasGroup>();
            m_ReplyBtn = M3.Button("Rispondi", m_ActionsRow, "Rispondi", M3Button.Variant.Filled,
                new Vector2(-84f, 0f), OnReplyClicked, "open_in_new", 156f);
            m_CloseBtn = M3.Button("Chiudi", m_ActionsRow, "Chiudi", M3Button.Variant.Tonal,
                new Vector2(84f, 0f), OnDismissClicked, "close", 140f);
            m_ActionsRow.gameObject.SetActive(false);

            m_CallActionsRow = M3.Group("Call Actions", m_Panel, new Vector2(0f, -66f), new Vector2(488f, 44f));
            m_CallActionsGroup = m_CallActionsRow.gameObject.AddComponent<CanvasGroup>();
            m_CallDeclineBtn = M3.Button("Rifiuta Chiamata", m_CallActionsRow, "Rifiuta", M3Button.Variant.Filled,
                new Vector2(-152f, 0f), OnCallDeclineClicked, "close", 144f);
            if (m_CallDeclineBtn.Container != null)
                m_CallDeclineBtn.Container.color = new Color(0.84f, 0.22f, 0.24f, 1f);
            m_CallSilenceBtn = M3.Button("Silenzia Chiamata", m_CallActionsRow, "Silenzia", M3Button.Variant.Tonal,
                new Vector2(0f, 0f), OnCallSilenceClicked, "volume_off", 136f);
            m_CallAnswerBtn = M3.Button("Rispondi Chiamata", m_CallActionsRow, "Rispondi", M3Button.Variant.Filled,
                new Vector2(152f, 0f), OnCallAnswerClicked, "smartphone", 144f);
            if (m_CallAnswerBtn.Container != null)
                m_CallAnswerBtn.Container.color = new Color(0.16f, 0.72f, 0.38f, 1f);
            m_CallActionsRow.gameObject.SetActive(false);

            UiRenderQueue.ApplyRecursive(m_Panel, UiRenderQueue.k_PalmOverlayQueue);
            m_Panel.gameObject.SetActive(false);
        }

        public void ShowThermalAlert(float tempCelsius)
        {
            if (SettingsSummoner.SuppressForFullscreen || SettingsPanelHub.CoolingMode)
                return;

            EnsureBuilt();
            m_IsThermalAlert = true;
            m_IsIncomingCall = false;
            m_CallSilenced = false;
            m_Current = default;

            m_Panel.sizeDelta = new Vector2(k_CompactWidth, k_CompactHeight);
            m_AppIcon.gameObject.SetActive(false);
            m_BadgeBg.gameObject.SetActive(true);
            m_BadgeBg.color = M3Theme.Error;
            m_BadgeBg.rectTransform.anchoredPosition = new Vector2(-192f, 0f);
            m_BadgeInitial.text = "!";

            m_HeaderText.rectTransform.anchoredPosition = new Vector2(-33f, 26f);
            m_HeaderText.rectTransform.sizeDelta = new Vector2(232f, 22f);
            m_HeaderText.color = M3Theme.Error;
            m_HeaderText.text = AppLocalization.Translate($"Visore caldo • {tempCelsius:F1} °C");

            m_TitleText.rectTransform.anchoredPosition = new Vector2(-33f, 2f);
            m_TitleText.rectTransform.sizeDelta = new Vector2(232f, 24f);
            m_TitleText.text = AppLocalization.Translate("Visore troppo caldo");

            m_BodyText.textWrappingMode = TextWrappingModes.NoWrap;
            m_BodyText.overflowMode = TextOverflowModes.Ellipsis;
            m_BodyText.rectTransform.anchoredPosition = new Vector2(-33f, -24f);
            m_BodyText.rectTransform.sizeDelta = new Vector2(232f, 26f);
            m_BodyText.text = AppLocalization.Translate("Attiva modalità raffreddamento");

            if (m_HitSurface != null)
            {
                m_HitSurface.raycastTarget = true;
                m_HitSurface.rectTransform.anchoredPosition = new Vector2(-75f, 0f);
                m_HitSurface.rectTransform.sizeDelta = new Vector2(k_CompactWidth - 166f, k_CompactHeight);
            }
            if (m_ThermalActivateBtn != null)
                m_ThermalActivateBtn.gameObject.SetActive(true);
            if (m_TopDismissBtn != null)
                m_TopDismissBtn.gameObject.SetActive(true);
            if (m_ActionsRow != null)
                m_ActionsRow.gameObject.SetActive(false);
            if (m_CallActionsRow != null)
                m_CallActionsRow.gameObject.SetActive(false);

            StartPresentation();
        }

        void ApplyStandardCompactLayout()
        {
            m_Panel.sizeDelta = new Vector2(k_CompactWidth, k_CompactHeight);
            if (m_ThermalActivateBtn != null)
                m_ThermalActivateBtn.gameObject.SetActive(false);
            if (m_TopDismissBtn != null)
                m_TopDismissBtn.gameObject.SetActive(true);
            if (m_ActionsRow != null)
                m_ActionsRow.gameObject.SetActive(false);
            if (m_CallActionsRow != null)
                m_CallActionsRow.gameObject.SetActive(false);
            if (m_BadgeBg != null)
                m_BadgeBg.color = M3Theme.PrimaryContainer;
            if (m_HeaderText != null)
                m_HeaderText.color = M3Theme.GlassAccent;

            m_BodyText.textWrappingMode = TextWrappingModes.NoWrap;
            m_BodyText.overflowMode = TextOverflowModes.Ellipsis;
            if (m_HitSurface != null)
                m_HitSurface.raycastTarget = true;
            ApplyDynamicSizeLayout(0f);
        }

        void ApplyDynamicSizeLayout(float expandValue)
        {
            if (m_IsThermalAlert || m_Panel == null)
                return;

            var t = Mathf.Max(0f, expandValue);
            var w = Mathf.LerpUnclamped(k_CompactWidth, k_ExpandedWidth, t);
            var h = Mathf.LerpUnclamped(k_CompactHeight, k_ExpandedHeight, t);
            m_Panel.sizeDelta = new Vector2(w, h);

            var iconPos = Vector2.LerpUnclamped(new Vector2(-192f, 0f), new Vector2(-214f, 44f), t);
            if (m_BadgeBg != null)
                m_BadgeBg.rectTransform.anchoredPosition = iconPos;
            if (m_AppIcon != null)
                m_AppIcon.rectTransform.anchoredPosition = iconPos;

            var textW = Mathf.LerpUnclamped(326f, 388f, t);
            var textX = Mathf.LerpUnclamped(14f, 26f, t);
            m_HeaderText.rectTransform.anchoredPosition = new Vector2(textX, Mathf.LerpUnclamped(26f, 68f, t));
            m_HeaderText.rectTransform.sizeDelta = new Vector2(textW, 22f);

            m_TitleText.rectTransform.anchoredPosition = new Vector2(textX, Mathf.LerpUnclamped(2f, 42f, t));
            m_TitleText.rectTransform.sizeDelta = new Vector2(textW, 26f);

            m_BodyText.rectTransform.anchoredPosition = new Vector2(textX, Mathf.LerpUnclamped(-24f, -4f, t));
            m_BodyText.rectTransform.sizeDelta = new Vector2(textW, Mathf.LerpUnclamped(26f, 64f, t));

            if (m_TopDismissBtn != null)
                ((RectTransform)m_TopDismissBtn.transform).anchoredPosition =
                    Vector2.LerpUnclamped(new Vector2(204f, 0f), new Vector2(226f, 64f), t);

            if (m_HitSurface != null)
            {
                var hitY = Mathf.LerpUnclamped(0f, 22f, t);
                var hitH = Mathf.LerpUnclamped(k_CompactHeight, h - 58f, t);
                m_HitSurface.rectTransform.anchoredPosition = new Vector2(-24f, hitY);
                m_HitSurface.rectTransform.sizeDelta = new Vector2(w - 70f, Mathf.Max(60f, hitH));
                m_HitSurface.raycastTarget = !(m_IsIncomingCall && m_State.Phase == NotificationBannerPhase.Frozen);
            }

            if (m_ActionsRow != null && m_ActionsRow.gameObject.activeSelf)
            {
                m_ActionsRow.anchoredPosition = new Vector2(0f, -h * 0.5f + 32f);
                if (m_ActionsGroup != null)
                {
                    var btnAlpha = Mathf.Clamp01((expandValue - 0.20f) / 0.65f);
                    m_ActionsGroup.alpha = btnAlpha;
                    var clickable = btnAlpha > 0.45f && m_State.Phase == NotificationBannerPhase.Frozen;
                    m_ActionsGroup.interactable = clickable;
                    m_ActionsGroup.blocksRaycasts = clickable;
                }
            }
            if (m_CallActionsRow != null && m_CallActionsRow.gameObject.activeSelf)
            {
                m_CallActionsRow.anchoredPosition = new Vector2(0f, -h * 0.5f + 32f);
                if (m_CallActionsGroup != null)
                {
                    var btnAlpha = Mathf.Clamp01((expandValue - 0.20f) / 0.65f);
                    m_CallActionsGroup.alpha = btnAlpha;
                    var clickable = btnAlpha > 0.25f && m_State.Phase == NotificationBannerPhase.Frozen;
                    m_CallActionsGroup.interactable = clickable;
                    m_CallActionsGroup.blocksRaycasts = clickable;
                }
            }
        }

        void StartPresentation()
        {
            var head = m_Fusion != null ? m_Fusion.transform : null;
            var headPitch = head != null ? HeadPitchUp(head) : 0f;
            var headYaw = head != null ? HeadYaw(head) : 0f;
            var headPos = head != null ? head.position : Vector3.zero;

            m_State = NotificationBannerRules.CreateInitial(headPitch, headYaw, headPos);
            m_CurrentPitch = m_State.PitchDeg;
            m_CurrentYaw = m_State.YawDeg;
            m_CurrentDistance = m_State.DistanceMeters;
            m_CurrentOrigin = headPos;
            m_Expand = 0f;
            m_ExpandVel = 0f;
            m_HasExpandedText = false;
            m_AbsorbSnapshotTaken = false;
            m_FadeAlpha = 0f;

            m_Panel.localScale = Vector3.one * m_BaseUnitScale;
            if (m_CanvasGroup != null)
            {
                m_CanvasGroup.alpha = 0f;
                m_CanvasGroup.interactable = true;
                m_CanvasGroup.blocksRaycasts = true;
            }

            PlaceBanner(m_CurrentOrigin, m_CurrentPitch, m_CurrentYaw, m_CurrentDistance);
            m_IsShown = true;
            m_Panel.gameObject.SetActive(true);
        }

        void Update() => EnsureBridgeSubscribed();

        void LateUpdate() => StepBanner(Time.unscaledDeltaTime);

        public void StepBannerForTesting(float dt) => StepBanner(dt);

        void StepBanner(float dt)
        {
            if (!m_IsShown || m_Panel == null)
                return;
            if (SettingsSummoner.SuppressForFullscreen)
            {
                DismissBanner();
                return;
            }
            if (m_Fusion == null)
                return;

            var safeDt = Mathf.Max(0f, dt);
            var head = m_Fusion.transform;
            var headPitchUp = HeadPitchUp(head);
            var headYaw = HeadYaw(head);
            var hovered = IsPointerOnBanner();
            var timeout = m_IsThermalAlert
                ? k_ThermalAutoDismissSeconds
                : (m_IsIncomingCall ? k_CallRingTimeoutSeconds : NotificationBannerRules.k_IgnoreTimeoutSeconds);

            NotificationBannerRules.Step(ref m_State, headPitchUp, headYaw, head.position, safeDt, hovered, timeout);

            if (m_State.Phase == NotificationBannerPhase.Hidden)
            {
                if (m_State.ShouldMarkUnreadDot && !m_IsThermalAlert && !m_IsIncomingCall)
                    SettingsPanelHub.NotifyUnreadNotifications(Mathf.Max(1, SettingsPanelHub.UnreadNotificationCount));
                DismissBanner();
                return;
            }

            if (m_State.Phase == NotificationBannerPhase.HudFollow)
            {
                m_FadeAlpha = Mathf.MoveTowards(m_FadeAlpha, 1f, safeDt / 0.18f);
                var followT = safeDt > 0f ? 1f - Mathf.Exp(-safeDt * 24f) : 1f;
                m_CurrentPitch = Mathf.Lerp(m_CurrentPitch, m_State.PitchDeg, followT);
                m_CurrentYaw = Mathf.LerpAngle(m_CurrentYaw, m_State.YawDeg, followT);
                m_CurrentDistance = Mathf.Lerp(m_CurrentDistance, m_State.DistanceMeters, followT);
                m_CurrentOrigin = head.position;

                PlaceBanner(m_CurrentOrigin, m_CurrentPitch, m_CurrentYaw, m_CurrentDistance);
                m_Panel.localScale = Vector3.one * m_BaseUnitScale;
                if (m_CanvasGroup != null)
                {
                    m_CanvasGroup.alpha = m_FadeAlpha;
                    m_CanvasGroup.interactable = true;
                    m_CanvasGroup.blocksRaycasts = true;
                }
                return;
            }

            if (m_State.Phase == NotificationBannerPhase.Frozen)
            {
                m_FadeAlpha = Mathf.MoveTowards(m_FadeAlpha, 1f, safeDt / 0.12f);
                if (!m_HasExpandedText)
                {
                    m_HasExpandedText = true;
                    if (!m_IsThermalAlert)
                    {
                        m_BodyText.textWrappingMode = TextWrappingModes.Normal;
                        m_BodyText.overflowMode = TextOverflowModes.Overflow;
                        if (m_IsIncomingCall)
                        {
                            if (m_ActionsRow != null)
                                m_ActionsRow.gameObject.SetActive(false);
                            if (m_CallActionsRow != null)
                                m_CallActionsRow.gameObject.SetActive(true);
                        }
                        else
                        {
                            if (m_CallActionsRow != null)
                                m_CallActionsRow.gameObject.SetActive(false);
                            if (m_ActionsRow != null)
                                m_ActionsRow.gameObject.SetActive(true);
                        }
                    }
                }

                NotificationBannerRules.StepExpandSpring(ref m_Expand, ref m_ExpandVel, 1f, safeDt);
                var lockT = safeDt > 0f ? 1f - Mathf.Exp(-safeDt * 18f) : 1f;
                m_CurrentPitch = Mathf.Lerp(m_CurrentPitch, m_State.PitchDeg, lockT);
                m_CurrentYaw = Mathf.LerpAngle(m_CurrentYaw, m_State.FrozenYawDeg, lockT);
                m_CurrentDistance = Mathf.Lerp(m_CurrentDistance, m_State.DistanceMeters, lockT);
                m_CurrentOrigin = Vector3.Lerp(m_CurrentOrigin, m_State.FrozenAnchorOrigin, lockT);

                PlaceBanner(m_CurrentOrigin, m_CurrentPitch, m_CurrentYaw, m_CurrentDistance);
                ApplyDynamicSizeLayout(m_Expand);
                m_Panel.localScale = Vector3.one * (m_BaseUnitScale * (1f + 0.08f * m_Expand));
                if (m_CanvasGroup != null)
                {
                    m_CanvasGroup.alpha = m_FadeAlpha;
                    m_CanvasGroup.interactable = true;
                    m_CanvasGroup.blocksRaycasts = true;
                }
                return;
            }

            if (m_State.Phase == NotificationBannerPhase.AbsorbingToPill)
            {
                if (!m_AbsorbSnapshotTaken)
                {
                    m_AbsorbSnapshotTaken = true;
                    m_AbsorbStartPos = m_Panel.position;
                    m_AbsorbStartScale = m_Panel.localScale;
                }

                var targetPos = SettingsSummoner.HasLookUpBar
                    ? SettingsSummoner.LookUpBarWorldPosition
                    : NotificationBannerRules.ComputeWorldPosition(
                        head.position,
                        SettingsSummoner.k_LookUpBarPitchDeg,
                        SettingsSummoner.IsLookUpBarShown ? SettingsSummoner.LookUpBarYaw : headYaw,
                        SettingsSummoner.k_LookUpBarDistance);

                var p = m_State.AbsorbProgress;
                var eased = p * p * (3f - 2f * p);
                var pos = Vector3.Lerp(m_AbsorbStartPos, targetPos, eased);
                m_Panel.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - head.position, Vector3.up));
                m_Panel.localScale = Vector3.Lerp(m_AbsorbStartScale, Vector3.one * (m_BaseUnitScale * 0.20f), eased);
                if (m_CanvasGroup != null)
                {
                    m_CanvasGroup.alpha = Mathf.Clamp01((1f - eased) * m_FadeAlpha);
                    m_CanvasGroup.interactable = false;
                    m_CanvasGroup.blocksRaycasts = false;
                }
            }
        }

        void PlaceBanner(Vector3 origin, float pitchDeg, float yawDeg, float distance)
        {
            var pos = NotificationBannerRules.ComputeWorldPosition(origin, pitchDeg, yawDeg, distance);
            m_Panel.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - origin, Vector3.up));
        }

        bool IsPointerOnBanner()
        {
            if (m_Gaze == null || m_Gaze.Target == null || m_Panel == null)
                return false;
            return m_Gaze.Target.transform.IsChildOf(m_Panel);
        }

        public void SimulateBannerClickForTesting() => OnBannerClicked();
        public void SimulateReplyClickForTesting() => OnReplyClicked();
        public void SimulateCloseActionClickForTesting() => OnDismissClicked();
        public void SimulateCallAnswerForTesting() => OnCallAnswerClicked();
        public void SimulateCallSilenceForTesting() => OnCallSilenceClicked();
        public void SimulateCallDeclineForTesting() => OnCallDeclineClicked();

        public void OnThermalActivateClicked()
        {
            DismissBanner();
            ThermalCoolingController.EnsureInstance();
            CoolingConfirmWindow.EnsureInstance(this);
            SettingsPanelHub.SetCoolingMode(true);
        }

        void OnReplyClicked() => OnBannerClicked();

        void OnCallAnswerClicked()
        {
            if (!m_IsIncomingCall)
                return;
            var call = m_IncomingCall;
            var appLabel = string.IsNullOrEmpty(call.AppName) ? call.PackageName : call.AppName;
            DismissBanner();

            if (call.IsVideoCall)
            {
                // Release the headset camera & switch to VR Environment BEFORE launching the app so
                // the external/rear camera is immediately free for WhatsApp/Phone/Meet video streaming.
                VideoCallCameraController.EnsureInstance().BeginVideoCall(call.PackageName, appLabel, call.Key);
            }

            SystemBridge.Instance?.AnswerIncomingCall(call.Key, call.IsVideoCall);

            if (call.IsVideoCall && !string.IsNullOrEmpty(call.PackageName))
                PhoneAppShortcutStore.LaunchNotification(m_Demos, call.PackageName, appLabel, call.Key);
        }

        void OnCallSilenceClicked()
        {
            if (!m_IsIncomingCall)
                return;
            m_CallSilenced = true;
            if (m_CallSilenceBtn != null)
                m_CallSilenceBtn.Selected = true;
            SystemBridge.Instance?.SilenceIncomingCall(m_IncomingCall.Key);
        }

        void OnCallDeclineClicked()
        {
            if (!m_IsIncomingCall)
            {
                OnDismissClicked();
                return;
            }
            var key = m_IncomingCall.Key;
            DismissBanner();
            SystemBridge.Instance?.DeclineIncomingCall(key);
        }

        void OnBannerClicked()
        {
            if (m_IsIncomingCall)
            {
                OnCallAnswerClicked();
                return;
            }
            if (m_IsThermalAlert)
            {
                DismissBanner();
                SettingsPanelHub.OpenControlCenter();
                return;
            }
            var pkg = m_Current.PackageName;
            var lbl = string.IsNullOrEmpty(m_Current.AppName) ? pkg : m_Current.AppName;
            var key = m_Current.Key;
            DismissBanner();
            PhoneAppShortcutStore.LaunchNotification(m_Demos, pkg, lbl, key);
        }

        void OnDismissClicked()
        {
            if (m_IsIncomingCall)
            {
                OnCallDeclineClicked();
                return;
            }
            if (!m_IsThermalAlert && !string.IsNullOrEmpty(m_Current.Key))
                SystemBridge.Instance?.DismissNotification(m_Current.Key);
            DismissBanner();
        }

        void DismissBanner()
        {
            m_IsShown = false;
            m_IsThermalAlert = false;
            m_IsIncomingCall = false;
            m_CallSilenced = false;
            m_IncomingCall = default;
            m_State.Phase = NotificationBannerPhase.Hidden;
            m_AbsorbSnapshotTaken = false;
            m_Expand = 0f;
            m_ExpandVel = 0f;
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(false);
        }

        static float HeadPitchUp(Transform head) =>
            Mathf.Asin(Mathf.Clamp(head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

        static float HeadYaw(Transform head)
        {
            var flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            return flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized).eulerAngles.y : 0f;
        }
    }
}
