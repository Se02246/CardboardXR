using System;
using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Demos
{
    // Dimmed visionOS confirmation modal before activating Thermal Cooling Mode
    // (because disabling cameras & hand tracking leaves only Watch, Joy-Con, or BT buttons).
    public class CoolingConfirmWindow : MonoBehaviour
    {
        public const float k_Width = 432f;
        public const float k_Height = 292f;
        public const float k_Distance = 1.38f;
        const float k_OutsideCloseGuardSeconds = 0.25f;

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] StereoRig m_Rig;

        RectTransform m_Panel;
        TMP_Text m_TitleText;
        TMP_Text m_MessageText;
        M3Button m_ConfirmButton;
        bool m_Shown;
        bool m_IsExitConfirm;
        Action m_OnExitConfirmed;
        bool m_Subscribed;
        bool m_EmptyClickSubscribed;
        bool m_HoldsFocusLock;
        float m_OpenedAt;

        public bool IsOpen => m_Shown;
        public bool IsExitConfirm => m_Shown && m_IsExitConfirm;
        public string MessageText => m_MessageText != null ? m_MessageText.text : "";
        public RectTransform Panel => m_Panel;

        public static CoolingConfirmWindow EnsureInstance(Component fallbackHost)
        {
            var existing = FindAnyObjectByType<CoolingConfirmWindow>();
            if (existing != null)
                return existing;
            return fallbackHost != null ? fallbackHost.gameObject.AddComponent<CoolingConfirmWindow>() : null;
        }

        void OnEnable() => EnsureSubscribed();

        void OnDisable()
        {
            Unsubscribe();
            ForceClearState();
        }

        void Start() => EnsureSubscribed();

        void OnDestroy()
        {
            Unsubscribe();
            ForceClearState();
            if (m_Panel != null)
            {
                if (Application.isPlaying)
                    Destroy(m_Panel.gameObject);
                else
                    DestroyImmediate(m_Panel.gameObject);
                m_Panel = null;
            }
        }

        void EnsureSubscribed()
        {
            if (m_Subscribed)
                return;
            m_Subscribed = true;
            SettingsPanelHub.CoolingConfirmRequested += ToggleOrOpen;
            SettingsPanelHub.CoolingExitConfirmRequested += OpenExitConfirm;
            SettingsPanelHub.OpenRequested += CloseIfShown;
            SettingsPanelHub.AppsRequested += CloseIfShown;
            SettingsPanelHub.EnvironmentsRequested += CloseIfShown;
            SettingsPanelHub.EnvironmentsToggleRequested += CloseIfShown;
            SettingsPanelHub.NotificationCenterRequested += CloseIfShown;
            SettingsPanelHub.ControlCenterRequested += CloseIfShown;
        }

        void Unsubscribe()
        {
            if (!m_Subscribed)
                return;
            m_Subscribed = false;
            SettingsPanelHub.CoolingConfirmRequested -= ToggleOrOpen;
            SettingsPanelHub.CoolingExitConfirmRequested -= OpenExitConfirm;
            SettingsPanelHub.OpenRequested -= CloseIfShown;
            SettingsPanelHub.AppsRequested -= CloseIfShown;
            SettingsPanelHub.EnvironmentsRequested -= CloseIfShown;
            SettingsPanelHub.EnvironmentsToggleRequested -= CloseIfShown;
            SettingsPanelHub.NotificationCenterRequested -= CloseIfShown;
            SettingsPanelHub.ControlCenterRequested -= CloseIfShown;
        }

        void ToggleOrOpen()
        {
            if (this == null)
            {
                Unsubscribe();
                return;
            }
            if (m_Shown)
                Close();
            else
                Open();
        }

        void CloseIfShown()
        {
            if (this == null)
            {
                Unsubscribe();
                return;
            }
            if (m_Shown)
                Close();
        }

        public void Open()
        {
            EnsureBuilt();
            m_IsExitConfirm = false;
            m_OnExitConfirmed = null;
            if (m_TitleText != null)
                m_TitleText.text = AppLocalization.Translate("Modalità Raffreddamento");
            if (m_MessageText != null)
            {
                m_MessageText.text = AppLocalization.Translate(
                    "Disattiva fotocamera e tracciamento mani impostando un ambiente scuro.\n\n" +
                    "Potrai interagire solo con Pixel Watch, Joy-Con o tasto Bluetooth. Si disattiva da sola quando il telefono si raffredda.");
            }
            if (m_ConfirmButton != null)
                m_ConfirmButton.Text = "Attiva";
            ShowModal();
        }

        public void OpenExitConfirm(Action onConfirmed = null)
        {
            EnsureBuilt();
            m_IsExitConfirm = true;
            m_OnExitConfirmed = onConfirmed;
            if (m_TitleText != null)
                m_TitleText.text = AppLocalization.Translate("Disattiva Raffreddamento");
            if (m_MessageText != null)
            {
                m_MessageText.text = AppLocalization.Translate(
                    "Disattiverai la modalità raffreddamento, vuoi continuare?\n\n" +
                    "La fotocamera e il tracciamento verranno riattivati.");
            }
            if (m_ConfirmButton != null)
                m_ConfirmButton.Text = "Continua";
            ShowModal();
        }

        void ShowModal()
        {
            if (m_Fusion == null)
                m_Fusion = FindAnyObjectByType<HeadPoseFusion>();
            m_Shown = true;
            m_OpenedAt = Time.unscaledTime;
            SettingsPanelHub.NotifyCoolingConfirmOpen(true);
            AcquireFocusLock();
            SubscribeEmptyClick(true);

            var head = m_Fusion != null ? m_Fusion.transform : null;
            var eyes = head != null ? head.position : Vector3.zero;
            var flat = head != null ? Vector3.ProjectOnPlane(head.forward, Vector3.up) : Vector3.forward;
            var yaw = flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized).eulerAngles.y : 0f;
            SettingsPanelHub.FocusOverlayYaw = yaw;
            SettingsPanelHub.HasFocusOverlayYaw = true;

            var pos = eyes + Quaternion.Euler(4f, yaw, 0f) * Vector3.forward * k_Distance;
            m_Panel.SetPositionAndRotation(pos, M3Theme.FacingRotation(pos, eyes));
            SetLayerRecursive(m_Panel, StereoRig.FocusOverlayLayer);
            M3Fade.Show(m_Panel.gameObject);
            SpatialFocusBackdrop.SetOwnerAmount(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), 1f);
            ResolveRig()?.SetBackgroundBlur(1f);
        }

        public void Close()
        {
            if (!m_Shown)
                return;
            m_Shown = false;
            m_IsExitConfirm = false;
            m_OnExitConfirmed = null;
            SettingsPanelHub.NotifyCoolingConfirmOpen(false);
            if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen)
                SettingsPanelHub.HasFocusOverlayYaw = false;
            SubscribeEmptyClick(false);
            ReleaseFocusLock();
            if (m_Panel != null)
                M3Fade.Hide(m_Panel.gameObject);
            SpatialFocusBackdrop.SetOwnerAmount(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), 0f);
            if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen)
                ResolveRig()?.SetBackgroundBlur(0f);
        }

        void OnPrimaryConfirmClicked()
        {
            if (m_IsExitConfirm)
                ConfirmExitCooling();
            else
                ConfirmActivate();
        }

        public void ConfirmActivate()
        {
            Close();
            ThermalCoolingController.EnsureInstance();
            SettingsPanelHub.SetCoolingMode(true);
        }

        public void ConfirmExitCooling()
        {
            var cb = m_OnExitConfirmed;
            m_OnExitConfirmed = null;
            m_IsExitConfirm = false;
            Close();
            ThermalCoolingController.EnsureInstance();
            SettingsPanelHub.SetCoolingMode(false);
            var pt = FindAnyObjectByType<PassthroughController>();
            pt?.Choose(true);
            EnvironmentManager.SetIsolatedGlobal(false);
            cb?.Invoke();
        }

        void OnEmptySpaceClicked()
        {
            if (!m_Shown)
                return;
            if (Time.unscaledTime - m_OpenedAt < k_OutsideCloseGuardSeconds)
                return;
            Close();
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

        void AcquireFocusLock()
        {
            GazeCanvas.AllowedLayerMask = (1 << StereoRig.FocusOverlayLayer) | (1 << StereoRig.FullscreenOverlayLayer);
            GazePointer.OverlayCanvasesOnly = true;
            m_HoldsFocusLock = true;
        }

        void ReleaseFocusLock()
        {
            if (!m_HoldsFocusLock)
                return;
            m_HoldsFocusLock = false;
            if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen)
            {
                GazeCanvas.AllowedLayerMask = ~0;
                GazePointer.OverlayCanvasesOnly = false;
            }
        }

        void ForceClearState()
        {
            m_Shown = false;
            m_IsExitConfirm = false;
            m_OnExitConfirmed = null;
            SettingsPanelHub.NotifyCoolingConfirmOpen(false);
            if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen)
                SettingsPanelHub.HasFocusOverlayYaw = false;
            SubscribeEmptyClick(false);
            ReleaseFocusLock();
            SpatialFocusBackdrop.SetOwnerAmount(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this), 0f);
            if (!SettingsPanelHub.IsControlCenterOpen && !SettingsPanelHub.IsNotificationCenterOpen && !SettingsPanelHub.IsCleanConfirmOpen)
                ResolveRig()?.SetBackgroundBlur(0f);
            if (m_Panel != null)
                m_Panel.gameObject.SetActive(false);
        }

        void EnsureBuilt()
        {
            if (m_Panel != null)
                return;

            m_Panel = M3.Canvas("Cooling Confirm", null, new Vector2(k_Width, k_Height),
                k_Distance, M3Theme.SurfaceContainerHigh, M3Theme.k_ShapePanel, style: VisionSurfaceStyle.Frosted);
            m_Panel.gameObject.AddComponent<GazeCanvas>();
            FloatingWindowHandle.Exclude(m_Panel);
            WorldUi.MoveToOwnerScene(m_Panel.gameObject, this);

            var badge = M3.Surface("Badge", m_Panel, new Vector2(0f, 94f), new Vector2(48f, 48f),
                M3Theme.PrimaryContainer, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy);
            M3.SpriteIcon("Snowflake", badge.rectTransform, M3Shapes.Snowflake, 26f, Vector2.zero, M3Theme.GlassAccent);

            m_TitleText = M3.Text("Title", m_Panel, "Modalità Raffreddamento", M3Theme.Type.TitleMedium,
                new Vector2(0f, 44f), new Vector2(360f, 32f), M3Theme.OnSurface, TextAlignmentOptions.Center);
            m_TitleText.textWrappingMode = TextWrappingModes.NoWrap;

            m_MessageText = M3.Text("Message", m_Panel,
                "Disattiva fotocamera e tracciamento mani impostando un ambiente scuro.\n\n" +
                "Potrai interagire solo con Pixel Watch, Joy-Con o tasto Bluetooth. Si disattiva da sola quando il telefono si raffredda.",
                M3Theme.Type.BodyMedium,
                new Vector2(0f, -14f), new Vector2(372f, 84f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);

            M3.Button("Annulla", m_Panel, "Annulla", M3Button.Variant.Tonal,
                new Vector2(-94f, -98f), Close, width: 160f);
            m_ConfirmButton = M3.Button("Attiva", m_Panel, "Attiva", M3Button.Variant.Filled,
                new Vector2(94f, -98f), OnPrimaryConfirmClicked, width: 160f);

            UiRenderQueue.ApplyRecursive(m_Panel, UiRenderQueue.k_PalmOverlayQueue);
            SetLayerRecursive(m_Panel, StereoRig.FocusOverlayLayer);
            m_Panel.gameObject.SetActive(false);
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
