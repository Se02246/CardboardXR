using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos
{
    // Dimmed visionOS-style confirmation dialog opened from the "Pulisci" quick toggle.
    // Confirming closes all open apps and removes placed paintings and 3D objects.
    public class CleanSpaceConfirmWindow : MonoBehaviour
    {
        const float k_Width = 468f;
        const float k_Height = 276f;
        const float k_Distance = 1.38f;
        const float k_PositionSmoothTime = 0.22f;
        const float k_OutsideCloseGuardSeconds = 0.25f;

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] StereoRig m_Rig;
        [SerializeField] DemoManager m_Demos;

        RectTransform m_Panel;
        M3Button m_CancelButton;
        M3Button m_ConfirmButton;

        bool m_Shown;
        bool m_HubSubscribed;
        bool m_HoldsFocusLock;
        bool m_EmptyClickSubscribed;
        float m_OpenedAt;
        float m_BlurAmount;
        float m_Yaw;
        bool m_Following;
        float m_YawSpeed;
        Vector3 m_Center;
        Vector3 m_CenterVel;

        public bool IsShown => m_Shown;
        public RectTransform Panel => m_Panel;
        public M3Button CancelButton => m_CancelButton;
        public M3Button ConfirmButton => m_ConfirmButton;

        void OnEnable() => EnsureHubSubscribed();

        void OnDisable()
        {
            UnsubscribeHub();
            ForceClearBlurAndLock();
        }

        void OnDestroy()
        {
            UnsubscribeHub();
            ForceClearBlurAndLock();
            if (m_Panel != null)
            {
                if (Application.isPlaying)
                    Destroy(m_Panel.gameObject);
                else
                    DestroyImmediate(m_Panel.gameObject);
                m_Panel = null;
            }
        }

        void EnsureHubSubscribed()
        {
            if (m_HubSubscribed)
                return;
            m_HubSubscribed = true;
            SettingsPanelHub.CleanSpaceRequested += Toggle;
            SettingsPanelHub.OpenRequested += OnOtherOverlayRequested;
            SettingsPanelHub.AppsRequested += OnOtherOverlayRequested;
            SettingsPanelHub.EnvironmentsRequested += OnOtherOverlayRequested;
            SettingsPanelHub.EnvironmentsToggleRequested += OnOtherOverlayRequested;
            SettingsPanelHub.MediaPanelRequested += OnOtherOverlayRequested;
            SettingsPanelHub.ShizukuSetupRequested += OnOtherOverlayRequested;
            SettingsPanelHub.NotificationCenterRequested += OnOtherOverlayRequested;
            SettingsPanelHub.NotificationCenterToggleRequested += OnOtherOverlayRequested;
            SettingsPanelHub.ControlCenterRequested += OnOtherOverlayRequested;
            SettingsPanelHub.ControlCenterToggleRequested += OnOtherOverlayRequested;
        }

        void UnsubscribeHub()
        {
            if (!m_HubSubscribed)
                return;
            m_HubSubscribed = false;
            SettingsPanelHub.CleanSpaceRequested -= Toggle;
            SettingsPanelHub.OpenRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.AppsRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.EnvironmentsRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.EnvironmentsToggleRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.MediaPanelRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.ShizukuSetupRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.NotificationCenterRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.NotificationCenterToggleRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.ControlCenterRequested -= OnOtherOverlayRequested;
            SettingsPanelHub.ControlCenterToggleRequested -= OnOtherOverlayRequested;
        }

        public void Toggle()
        {
            if (m_Shown)
                Hide();
            else
                OpenOrBringToFront();
        }

        public void OpenOrBringToFront()
        {
            AppLibrary.DismissGlobal();
            EnsureHubSubscribed();
            EnsureBuilt();

            m_Shown = true;
            m_OpenedAt = Time.unscaledTime;
            SettingsPanelHub.NotifyCleanConfirmOpen(true);
            AcquireFocusInputLock();
            SubscribeEmptyClick(true);

            if (m_Fusion != null)
            {
                m_Center = m_Fusion.transform.position;
                m_CenterVel = Vector3.zero;
                m_Yaw = HeadYaw();
                m_Following = false;
                m_YawSpeed = 0f;
                SettingsPanelHub.FocusOverlayYaw = m_Yaw;
                SettingsPanelHub.HasFocusOverlayYaw = true;
                PlacePanel();
            }

            SetLayerRecursive(m_Panel, StereoRig.FocusOverlayLayer);
            M3Fade.Show(m_Panel.gameObject);
            if (!Application.isPlaying)
                ApplyImmediateDim(1f);
        }

        public void Hide()
        {
            m_Shown = false;
            SettingsPanelHub.NotifyCleanConfirmOpen(false);
            if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen)
                SettingsPanelHub.HasFocusOverlayYaw = false;
            ReleaseFocusInputLock();
            SubscribeEmptyClick(false);
            if (m_Panel != null)
            {
                if (Application.isPlaying)
                    M3Fade.Hide(m_Panel.gameObject);
                else
                    m_Panel.gameObject.SetActive(false);
            }
            if (!Application.isPlaying)
                ApplyImmediateDim(0f);
        }

        public void ConfirmCleanSpace()
        {
            Hide();
            AppLibrary.DismissGlobal();
            SettingsPanelHub.BroadcastClearSpaceContent();
            AnchorPlacer.Instance?.RemoveAll();
            ResolveDemos()?.CloseAllApps();
            Debug.Log("[CleanSpace] Pulizia spazio confermata: tutte le app chiuse, quadri e oggetti eliminati");
        }

        DemoManager ResolveDemos() => m_Demos != null ? m_Demos : GetComponent<DemoManager>();
        StereoRig ResolveRig() => m_Rig != null ? m_Rig : StereoRig.Instance;

        void OnOtherOverlayRequested()
        {
            if (m_Shown)
                Hide();
        }

        void OnEmptySpaceClicked()
        {
            if (!m_Shown || Time.unscaledTime - m_OpenedAt < k_OutsideCloseGuardSeconds)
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
            if (!SettingsSummoner.SuppressForFullscreen &&
                !SettingsPanelHub.IsControlCenterOpen &&
                !SettingsPanelHub.IsNotificationCenterOpen)
            {
                GazeCanvas.AllowedLayerMask = ~0;
                GazePointer.OverlayCanvasesOnly = false;
            }
        }

        void ForceClearBlurAndLock()
        {
            m_Shown = false;
            SettingsPanelHub.NotifyCleanConfirmOpen(false);
            if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen)
                SettingsPanelHub.HasFocusOverlayYaw = false;
            SubscribeEmptyClick(false);
            ReleaseFocusInputLock();
            ApplyImmediateDim(0f);
        }

        void ApplyImmediateDim(float amount)
        {
            m_BlurAmount = amount;
            SpatialFocusBackdrop.SetOwnerAmount(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), amount);
            if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen)
                ResolveRig()?.SetBackgroundBlur(amount);
        }

        void EnsureBuilt()
        {
            if (m_Panel != null)
                return;

            m_Panel = M3.Canvas("Clean Space Confirm", null, new Vector2(k_Width, k_Height), k_Distance,
                M3Theme.SurfaceContainerHigh, M3Theme.k_ShapePanel, style: VisionSurfaceStyle.Frosted);
            m_Panel.gameObject.AddComponent<GazeCanvas>();
            FloatingWindowHandle.Exclude(m_Panel);
            WorldUi.MoveToOwnerScene(m_Panel.gameObject, this);

            var badgeBg = M3.Surface("Clean Icon Badge", m_Panel, new Vector2(0f, 82f), new Vector2(54f, 54f),
                new Color(0.86f, 0.22f, 0.24f, 0.26f), M3Theme.k_ShapeFull,
                raycastTarget: false, style: VisionSurfaceStyle.Glossy, rimStrength: 0.9f, sheenStrength: 0.5f);
            M3.Icon("Clean Icon", badgeBg.rectTransform, "delete", 28f, Vector2.zero, new Color(1f, 0.54f, 0.54f, 1f));

            var title = M3.Text("Title", m_Panel, "Pulire lo spazio?", M3Theme.Type.HeadlineSmall,
                new Vector2(0f, 24f), new Vector2(k_Width - 48f, 34f), M3Theme.OnSurface, TextAlignmentOptions.Center);
            title.textWrappingMode = TextWrappingModes.NoWrap;

            M3.Text("Subtitle", m_Panel, "Chiude tutte le app aperte ed elimina quadri e oggetti.", M3Theme.Type.BodyMedium,
                new Vector2(0f, -18f), new Vector2(k_Width - 56f, 44f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);

            m_CancelButton = M3.Button("Annulla", m_Panel, "Annulla", M3Button.Variant.Tonal,
                new Vector2(-98f, -86f), Hide, width: 168f);
            m_ConfirmButton = M3.Button("Pulisci", m_Panel, "Pulisci", M3Button.Variant.Filled,
                new Vector2(98f, -86f), ConfirmCleanSpace, "delete", width: 168f);

            if (m_ConfirmButton != null)
            {
                var bg = m_ConfirmButton.GetComponent<Image>();
                if (bg != null)
                    bg.color = new Color(0.86f, 0.22f, 0.24f, 0.96f);
            }

            UiRenderQueue.ApplyRecursive(m_Panel, UiRenderQueue.k_PalmOverlayQueue);
            SetLayerRecursive(m_Panel, StereoRig.FocusOverlayLayer);
            m_Panel.gameObject.SetActive(false);
        }

        void LateUpdate()
        {
            if (m_Shown && (SettingsSummoner.SuppressForFullscreen || SettingsSummoner.IsPanelOpen))
                Hide();

            var dt = Time.unscaledDeltaTime;
            var targetBlur = m_Shown ? 1f : 0f;
            var ownerId = System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
            if (!Mathf.Approximately(m_BlurAmount, targetBlur))
            {
                var duration = m_Shown ? M3Fade.k_InSeconds : M3Fade.k_OutSeconds;
                m_BlurAmount = Mathf.MoveTowards(m_BlurAmount, targetBlur, dt / Mathf.Max(0.01f, duration));
                var eased = m_BlurAmount * m_BlurAmount * (3f - 2f * m_BlurAmount);
                SpatialFocusBackdrop.SetOwnerAmount(ownerId, eased);
                if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen)
                    ResolveRig()?.SetBackgroundBlur(eased);
            }

            if (m_Panel == null || !m_Panel.gameObject.activeInHierarchy || m_Fusion == null)
                return;

            m_Center = Vector3.SmoothDamp(m_Center, m_Fusion.transform.position, ref m_CenterVel,
                k_PositionSmoothTime, Mathf.Infinity, dt);
            var halfWidth = k_Width * 0.5f * M3Theme.DpToMeters(1f, k_Distance);
            var deadZone = Mathf.Atan2(halfWidth, k_Distance) * Mathf.Rad2Deg + SettingsSummoner.k_FollowMargin;
            m_Yaw = SettingsSummoner.FollowYaw(m_Yaw, HeadYaw(), deadZone, ref m_Following, ref m_YawSpeed, dt);
            if (m_Shown)
                SettingsPanelHub.FocusOverlayYaw = m_Yaw;
            PlacePanel();
        }

        void PlacePanel()
        {
            if (m_Panel == null)
                return;
            var dir = Quaternion.Euler(0f, m_Yaw, 0f) * Vector3.forward;
            var pos = m_Center + dir * k_Distance;
            m_Panel.SetPositionAndRotation(pos, M3Theme.FacingRotation(pos, m_Center));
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
