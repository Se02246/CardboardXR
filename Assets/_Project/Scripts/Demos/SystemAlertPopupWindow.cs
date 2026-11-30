using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos
{
    // Pure head-follow placement rules for ringing alarms, timers, incoming calls, and system events:
    // follows smoothly with gaze across the room so the user never loses the dismiss button,
    // and locks rock-steady while hovering the popup to click cleanly.
    public static class SystemAlertFollowRules
    {
        public const float k_Distance = 1.22f;
        public const float k_VerticalPitchOffsetDeg = -3f;
        public const float k_FollowSpeed = 6.5f;

        public static void StepFollow(float headYawDeg, float headPitchDeg, bool isHovered, float dt,
            ref float curYawDeg, ref float curPitchDeg)
        {
            if (isHovered || dt <= 0f)
                return;
            var targetPitch = Mathf.Clamp(headPitchDeg + k_VerticalPitchOffsetDeg, -45f, 45f);
            var t = 1f - Mathf.Exp(-dt * k_FollowSpeed);
            curYawDeg = Mathf.LerpAngle(curYawDeg, headYawDeg, t);
            curPitchDeg = Mathf.Lerp(curPitchDeg, targetPitch, t);
        }
    }

    // Gaze-following VisionOS popup shown whenever a phone alarm, timer, call, or fullscreen
    // system event rings so the user can snooze/stop/dismiss it right from VR.
    public class SystemAlertPopupWindow : MonoBehaviour
    {
        public const float k_Width = 436f;
        public const float k_Height = 248f;

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] GazePointer m_Gaze;

        RectTransform m_Panel;
        Image m_BadgeBg;
        TMP_Text m_BadgeIcon;
        TMP_Text m_HeaderText;
        TMP_Text m_TitleText;
        TMP_Text m_BodyText;
        M3Button m_PrimaryBtn;
        M3Button m_SecondaryBtn;

        SystemBridge.SystemAlertInfo m_Current;
        bool m_Shown;
        bool m_Subscribed;
        int m_Layer = -1;
        float m_CurrentYaw;
        float m_CurrentPitch;

        public bool IsShown => m_Shown;
        public SystemBridge.SystemAlertInfo CurrentAlert => m_Current;
        public RectTransform Panel => m_Panel;
        public M3Button PrimaryButton => m_PrimaryBtn;
        public M3Button SecondaryButton => m_SecondaryBtn;

        void Start() => TrySubscribeBridge();

        void OnDestroy()
        {
            if (m_Subscribed && SystemBridge.Instance != null)
                SystemBridge.Instance.SystemAlertChanged -= OnSystemAlertChanged;
            m_Subscribed = false;
            if (m_Panel != null)
            {
                if (Application.isPlaying)
                    Destroy(m_Panel.gameObject);
                else
                    DestroyImmediate(m_Panel.gameObject);
                m_Panel = null;
            }
        }

        void Update() => TrySubscribeBridge();

        void TrySubscribeBridge()
        {
            if (m_Subscribed || SystemBridge.Instance == null)
                return;
            SystemBridge.Instance.SystemAlertChanged += OnSystemAlertChanged;
            m_Subscribed = true;
            if (SystemBridge.Instance.ActiveSystemAlert.HasAlert)
                OnSystemAlertChanged(SystemBridge.Instance.ActiveSystemAlert);
        }

        void OnSystemAlertChanged(SystemBridge.SystemAlertInfo alert)
        {
            if (this == null)
                return;
            // Incoming calls are handled in the top 3-phase notification banner with Answer / Mute / Decline.
            if (alert.HasAlert && alert.Kind != SystemBridge.SystemAlertKind.Call)
                ShowAlert(alert);
            else
                HidePopup();
        }

        public void ShowAlert(SystemBridge.SystemAlertInfo alert)
        {
            EnsureBuilt();
            m_Current = alert;

            var (kindLabel, iconName, badgeColor) = DescribeKind(alert.Kind, alert.AppName);
            m_BadgeBg.color = badgeColor;
            m_BadgeIcon.text = M3Icons.Glyph(iconName);
            m_HeaderText.text = AppLocalization.Translate(kindLabel);
            m_HeaderText.color = badgeColor;
            m_TitleText.text = AppLocalization.Translate(string.IsNullOrEmpty(alert.Title) ? kindLabel : alert.Title);
            m_BodyText.text = string.IsNullOrEmpty(alert.Text) ? AppLocalization.Translate("Tocca per gestire sul telefono") : alert.Text;

            var primaryLbl = string.IsNullOrWhiteSpace(alert.PrimaryActionLabel) ? "Disattiva" : alert.PrimaryActionLabel;
            var secondaryLbl = alert.SecondaryActionLabel ?? "";
            var hasSecondary = !string.IsNullOrWhiteSpace(secondaryLbl);

            SetButtonLabel(m_PrimaryBtn, primaryLbl);
            m_SecondaryBtn.gameObject.SetActive(hasSecondary);
            if (hasSecondary)
            {
                SetButtonLabel(m_SecondaryBtn, secondaryLbl);
                ((RectTransform)m_SecondaryBtn.transform).anchoredPosition = new Vector2(-94f, -80f);
                ((RectTransform)m_PrimaryBtn.transform).anchoredPosition = new Vector2(94f, -80f);
            }
            else
            {
                ((RectTransform)m_PrimaryBtn.transform).anchoredPosition = new Vector2(0f, -80f);
            }

            if (m_Fusion == null)
                m_Fusion = FindAnyObjectByType<HeadPoseFusion>();
            if (m_Fusion != null)
            {
                var head = m_Fusion.transform;
                m_CurrentYaw = HeadYaw(head);
                m_CurrentPitch = Mathf.Clamp(HeadPitch(head) + SystemAlertFollowRules.k_VerticalPitchOffsetDeg, -45f, 45f);
                PlacePanel(head.position);
            }

            SyncLayer();
            m_Shown = true;
            M3Fade.Show(m_Panel.gameObject);
        }

        public void TriggerPrimaryAction() => OnPrimaryClicked();

        public void TriggerSecondaryAction() => OnSecondaryClicked();

        public void Dismiss() => OnDismissClicked();

        void LateUpdate()
        {
            if (!m_Shown || m_Panel == null)
                return;

            SyncLayer();

            if (m_BadgeBg != null)
            {
                var pulse = 1f + 0.08f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.PI * 3.5f));
                m_BadgeBg.rectTransform.localScale = Vector3.one * pulse;
            }

            if (m_Fusion == null)
                return;

            var head = m_Fusion.transform;
            SystemAlertFollowRules.StepFollow(
                HeadYaw(head),
                HeadPitch(head),
                IsPointerOnPopup(),
                Time.unscaledDeltaTime,
                ref m_CurrentYaw,
                ref m_CurrentPitch);
            PlacePanel(head.position);
        }

        void SyncLayer()
        {
            if (m_Panel == null)
                return;
            int targetLayer;
            if (SettingsSummoner.SuppressForFullscreen)
                targetLayer = StereoRig.FullscreenOverlayLayer;
            else if (SettingsPanelHub.IsControlCenterOpen || SettingsPanelHub.IsNotificationCenterOpen ||
                     SettingsPanelHub.IsCleanConfirmOpen || SettingsPanelHub.IsCoolingConfirmOpen)
                targetLayer = StereoRig.FocusOverlayLayer;
            else
                targetLayer = 0;

            if (m_Layer != targetLayer)
            {
                m_Layer = targetLayer;
                SetLayerRecursive(m_Panel, targetLayer);
            }
        }

        void PlacePanel(Vector3 eyes)
        {
            var dir = Quaternion.Euler(-m_CurrentPitch, m_CurrentYaw, 0f) * Vector3.forward;
            var pos = eyes + dir * SystemAlertFollowRules.k_Distance;
            m_Panel.SetPositionAndRotation(pos, M3Theme.FacingRotation(pos, eyes));
        }

        bool IsPointerOnPopup()
        {
            if (m_Gaze == null)
                m_Gaze = m_Fusion != null ? m_Fusion.GetComponentInChildren<GazePointer>() : FindAnyObjectByType<GazePointer>();
            return m_Gaze != null && m_Gaze.Target != null && m_Panel != null && m_Gaze.Target.transform.IsChildOf(m_Panel);
        }

        void OnPrimaryClicked()
        {
            var key = m_Current.Key;
            HidePopup();
            if (!string.IsNullOrEmpty(key))
                SystemBridge.Instance?.TriggerSystemAlertAction(key, 0);
        }

        void OnSecondaryClicked()
        {
            var key = m_Current.Key;
            HidePopup();
            if (!string.IsNullOrEmpty(key))
                SystemBridge.Instance?.TriggerSystemAlertAction(key, 1);
        }

        void OnDismissClicked()
        {
            var key = m_Current.Key;
            HidePopup();
            if (!string.IsNullOrEmpty(key))
                SystemBridge.Instance?.DismissSystemAlert(key);
        }

        void HidePopup()
        {
            m_Shown = false;
            if (m_Panel != null)
                M3Fade.Hide(m_Panel.gameObject);
        }

        void EnsureBuilt()
        {
            if (m_Panel != null)
                return;

            m_Panel = M3.Canvas("System Alert Popup", null, new Vector2(k_Width, k_Height),
                SystemAlertFollowRules.k_Distance, M3Theme.SurfaceContainerHigh, M3Theme.k_ShapePanel,
                style: VisionSurfaceStyle.Frosted);
            m_Panel.gameObject.AddComponent<GazeCanvas>();
            FloatingWindowHandle.Exclude(m_Panel);
            WorldUi.MoveToOwnerScene(m_Panel.gameObject, this);

            m_BadgeBg = M3.Surface("Badge", m_Panel, new Vector2(-152f, 56f), new Vector2(54f, 54f),
                M3Theme.Error, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy);
            m_BadgeIcon = M3.Icon("BadgeIcon", m_BadgeBg.rectTransform, "schedule", 26f, Vector2.zero, Color.white);

            m_HeaderText = M3.Text("Header", m_Panel, "SVEGLIA", M3Theme.Type.LabelLarge,
                new Vector2(20f, 70f), new Vector2(246f, 22f), M3Theme.Error, TextAlignmentOptions.Left);
            m_HeaderText.textWrappingMode = TextWrappingModes.NoWrap;

            m_TitleText = M3.Text("Title", m_Panel, "Sveglia", M3Theme.Type.TitleMedium,
                new Vector2(20f, 42f), new Vector2(246f, 28f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            m_TitleText.textWrappingMode = TextWrappingModes.NoWrap;

            m_BodyText = M3.Text("Body", m_Panel, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -8f), new Vector2(364f, 54f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);

            M3.IconButton("Dismiss", m_Panel, "close", M3Button.Variant.Tonal,
                new Vector2(180f, 76f), OnDismissClicked, 36f);

            m_SecondaryBtn = M3.Button("SecondaryAction", m_Panel, "Posticipa", M3Button.Variant.Tonal,
                new Vector2(-94f, -80f), OnSecondaryClicked, width: 162f);
            m_PrimaryBtn = M3.Button("PrimaryAction", m_Panel, "Disattiva", M3Button.Variant.Filled,
                new Vector2(94f, -80f), OnPrimaryClicked, width: 162f);

            UiRenderQueue.ApplyRecursive(m_Panel, UiRenderQueue.k_PalmOverlayQueue);
            m_Panel.gameObject.SetActive(false);
        }

        static (string label, string icon, Color color) DescribeKind(SystemBridge.SystemAlertKind kind, string appName) =>
            kind switch
            {
                SystemBridge.SystemAlertKind.Alarm => ("Sveglia in corso", "schedule", new Color(0.95f, 0.28f, 0.26f, 1f)),
                SystemBridge.SystemAlertKind.Timer => ("Timer scaduto", "timer", new Color(0.96f, 0.62f, 0.14f, 1f)),
                SystemBridge.SystemAlertKind.Call => ("Chiamata in arrivo", "smartphone", new Color(0.24f, 0.80f, 0.48f, 1f)),
                _ => (string.IsNullOrEmpty(appName) ? "Evento di sistema" : appName, "notifications_active", M3Theme.GlassAccent),
            };

        static void SetButtonLabel(M3Button btn, string label)
        {
            if (btn != null && btn.Label != null)
                btn.Label.text = label;
        }

        static float HeadPitch(Transform head) =>
            Mathf.Asin(Mathf.Clamp(head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

        static float HeadYaw(Transform head)
        {
            var flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            return flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized).eulerAngles.y : 0f;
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
