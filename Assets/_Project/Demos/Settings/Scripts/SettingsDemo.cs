using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;

namespace CardboardXR.Demos.Settings
{
    // Impostazioni: app dedicata alle impostazioni di CardboardXR. Permette di:
    //  - scegliere la fotocamera passthrough (Grandangolare 0.5x di default oppure Principale 6DoF);
    //  - attivare o disattivare il pinch tramite visione (fotocamera) e scorrimento continuo;
    //  - attivare o disattivare il controllo del cursore tramite giroscopio del Pixel Watch (disattivato di default);
    //  - invertire l'asse Y del Pixel Watch;
    //  - scegliere il tracciamento spaziale 6DoF vs 3DoF.
    // Logs [Settings].
    public class SettingsDemo : Demo
    {
        const float k_PanelDistance = 1.55f;
        const float k_ControllerPollSeconds = 0.20f;

        static readonly JoyConAction[] s_MappableActions =
        {
            JoyConAction.Pinch,
            JoyConAction.AppBack,
            JoyConAction.AppList,
            JoyConAction.NotificationCenter,
            JoyConAction.ControlCenter,
            JoyConAction.CloseApp,
            JoyConAction.RecenterCursor,
        };

        static readonly string[] s_GeneralPageTitles =
        {
            "Visore",
            "Watch & Cursore",
            "Finestre & App",
            "Sistema",
        };

        static readonly string[] s_ControllerPageTitles =
        {
            "Dispositivi",
            "Mappatura",
        };

        CoreServices m_Core;
        RectTransform m_Panel;
        RectTransform m_GeneralTabRoot;
        RectTransform m_ControllerTabRoot;
        RectTransform[] m_GeneralPages;
        RectTransform[] m_ControllerPages;
        M3Button[] m_TabSegments;
        M3Button m_PrevPageButton;
        M3Button m_NextPageButton;
        TMP_Text m_PageLabel;
        int m_SelectedTab;
        int m_GeneralPage;
        int m_ControllerPage;
        float m_NextControllerRefresh;

        public RectTransform Panel => m_Panel;
        public int SelectedTab => m_SelectedTab;
        public int CurrentPage => m_SelectedTab == 0 ? m_GeneralPage : m_ControllerPage;
        public int CurrentPageCount => m_SelectedTab == 0 ? (m_GeneralPages?.Length ?? 0) : (m_ControllerPages?.Length ?? 0);
        public M3Button PrevPageButton => m_PrevPageButton;
        public M3Button NextPageButton => m_NextPageButton;
        public TMP_Text PageLabel => m_PageLabel;

        M3Button[] m_CameraSegments;
        TMP_Text m_CameraHint;
        M3Button[] m_MovingCameraSegments;
        TMP_Text m_MovingCameraHint;
        M3Button[] m_VisionPinchSegments;
        TMP_Text m_VisionPinchHint;
        M3Button[] m_DynamicCursorSegments;
        TMP_Text m_DynamicCursorHint;
        M3Button[] m_WatchGyroSegments;
        TMP_Text m_WatchGyroHint;
        M3Button[] m_WatchWindowGyroSegments;
        TMP_Text m_WatchWindowGyroHint;
        M3Button[] m_WatchYSegments;
        M3Button[] m_TrackingSegments;
        M3Button[] m_PhoneAppsLimitSegments;
        TMP_Text m_PhoneAppsLimitHint;
        M3Button[] m_ThermalAlertSegments;
        TMP_Text m_ThermalAlertHint;
        M3Button[] m_WindowReflectionsSegments;
        TMP_Text m_WindowReflectionsHint;
        M3Button[] m_LanguageSegments;
        TMP_Text m_LanguageHint;
        TMP_Text m_ShizukuHint;
        M3Button m_ShizukuBtn;

        public M3Button[] ThermalAlertSegments => m_ThermalAlertSegments;
        public M3Button[] WindowReflectionsSegments => m_WindowReflectionsSegments;
        public M3Button[] LanguageSegments => m_LanguageSegments;

        M3Button[] m_SelfieSegments;
        TMP_Text m_SelfieHint;
        TMP_Text m_JoyConStatusText;
        M3Button m_JoyConBleButton;
        M3Button[] m_JoyConCursorSegments;
        M3Button[] m_JoyConYSegments;
        readonly TMP_Text[] m_MapBindingTexts = new TMP_Text[s_MappableActions.Length];
        readonly M3Button[] m_MapAssignButtons = new M3Button[s_MappableActions.Length];

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            m_SelectedTab = 0;
            m_GeneralPage = 0;
            m_ControllerPage = 0;
            AppLocalization.Changed -= OnLanguageChanged;
            AppLocalization.Changed += OnLanguageChanged;
            BuildPanel();
            RefreshUi();
            Debug.Log("[Settings] App Preferenze aperta");
        }

        public void SelectTab(int index) => OnSelectTab(index);

        public void SetPage(int pageIndex)
        {
            var count = CurrentPageCount;
            if (count <= 0)
                return;
            var clamped = Mathf.Clamp(pageIndex, 0, count - 1);
            if (m_SelectedTab == 0)
                m_GeneralPage = clamped;
            else
            {
                if (m_ControllerPage != clamped)
                    JoyConMappingStore.CancelLearn();
                m_ControllerPage = clamped;
            }
            ApplyPageVisibility();
            RefreshUi();
        }

        public void PrevPage() => SetPage(CurrentPage - 1);

        public void NextPage() => SetPage(CurrentPage + 1);

        public override void OnDemoRefocus(CoreServices core)
        {
            if (m_Panel != null && core != null && core.Head != null)
                WorldUi.BringToFront(m_Panel, core.Head, k_PanelDistance, 0f);
            RefreshUi();
        }

        public override void OnDemoExit(CoreServices core)
        {
            AppLocalization.Changed -= OnLanguageChanged;
            JoyConMappingStore.CancelLearn();
        }

        void OnDestroy() => AppLocalization.Changed -= OnLanguageChanged;

        void OnLanguageChanged(AppLanguage _)
        {
            ApplyPageVisibility();
            RefreshUi();
        }

        void Update()
        {
            if (m_SelectedTab != 1 || Time.unscaledTime < m_NextControllerRefresh)
                return;
            m_NextControllerRefresh = Time.unscaledTime + k_ControllerPollSeconds;
            RefreshControllerTab();
        }

        void BuildPanel()
        {
            m_Panel = WorldUi.Panel("Settings App Panel", transform, new Vector2(620f, 700f), k_PanelDistance);

            M3.Text("Title", m_Panel, "Preferenze", M3Theme.Type.HeadlineSmall,
                new Vector2(0f, 304f), new Vector2(540f, 36f));

            m_TabSegments = M3.Segments("Settings Tabs", m_Panel,
                new[] { "Generali", "Controller" },
                new Vector2(0f, 254f), 268f, OnSelectTab);

            m_GeneralTabRoot = M3.Group("General Tab", m_Panel);
            BuildGeneralTab(m_GeneralTabRoot);

            m_ControllerTabRoot = M3.Group("Controller Tab", m_Panel);
            BuildControllerTab(m_ControllerTabRoot);
            m_ControllerTabRoot.gameObject.SetActive(false);

            m_PrevPageButton = M3.IconButton("Prev Page", m_Panel, "chevron_left", M3Button.Variant.Tonal,
                new Vector2(-172f, -256f), PrevPage, 40f);
            m_PageLabel = M3.Text("Page Label", m_Panel, "Pagina 1 / 4", M3Theme.Type.LabelLarge,
                new Vector2(0f, -256f), new Vector2(288f, 30f), M3Theme.OnSurfaceVariant);
            m_NextPageButton = M3.IconButton("Next Page", m_Panel, "chevron_right", M3Button.Variant.Tonal,
                new Vector2(172f, -256f), NextPage, 40f);

            M3.Button("Close App", m_Panel, "Chiudi", M3Button.Variant.Tonal,
                new Vector2(0f, -308f), CloseSelf, "close", 180f);

            if (m_Core != null && m_Core.Head != null)
                WorldUi.PlaceInFront(m_Panel, m_Core.Head, k_PanelDistance, 0f);
            FloatingWindowHandle.Configure(m_Panel, CloseSelf, restoreOnRecenter: false);
            ApplyPageVisibility();
        }

        void BuildGeneralTab(RectTransform parent)
        {
            m_GeneralPages = new RectTransform[s_GeneralPageTitles.Length];
            for (var i = 0; i < m_GeneralPages.Length; i++)
                m_GeneralPages[i] = M3.Group($"General Page {i + 1}", parent);

            // Page 0 (Visore): camera, moving camera, vision pinch, 6DoF/3DoF tracking.
            var p0 = m_GeneralPages[0];
            var camCard = M3.Surface("Camera Card", p0, new Vector2(0f, 164f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Camera Label", camCard.rectTransform, "Fotocamera Passthrough", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_CameraSegments = M3.Segments("Camera Mode", camCard.rectTransform,
                new[] { "Principale (6DoF)", "Grandangolare (0.5×)" },
                new Vector2(0f, -2f), 252f, OnSelectCamera);
            m_CameraHint = M3.Text("Camera Hint", camCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var movingCamCard = M3.Surface("Moving Camera Card", p0, new Vector2(0f, 52f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Moving Camera Label", movingCamCard.rectTransform, "Camera Mobile (Anti-Nausea)", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_MovingCameraSegments = M3.Segments("Moving Camera Mode", movingCamCard.rectTransform,
                new[] { "Attiva (Mobile)", "Fissa su schermo" },
                new Vector2(0f, -2f), 252f, OnSelectMovingCamera);
            m_MovingCameraHint = M3.Text("Moving Camera Hint", movingCamCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var pinchCard = M3.Surface("Pinch Card", p0, new Vector2(0f, -60f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Vision Pinch Label", pinchCard.rectTransform, "Pinch tramite Fotocamera", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_VisionPinchSegments = M3.Segments("Vision Pinch Mode", pinchCard.rectTransform,
                new[] { "Attivo", "Disattivato" },
                new Vector2(0f, -2f), 252f, OnSelectVisionPinch);
            m_VisionPinchHint = M3.Text("Vision Pinch Hint", pinchCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var trackCard = M3.Surface("Tracking Card", p0, new Vector2(0f, -160f), new Vector2(556f, 80f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Tracking Label", trackCard.rectTransform, "Tracciamento Spaziale", M3Theme.Type.TitleMedium,
                new Vector2(0f, 20f), new Vector2(512f, 22f), M3Theme.OnSurface);
            m_TrackingSegments = M3.Segments("Tracking Mode", trackCard.rectTransform,
                new[] { "6DoF (ARCore)", "3DoF (Grandangolare)" },
                new Vector2(0f, -13f), 252f, OnSelectTracking);

            // Page 1 (Watch & Cursore): dynamic cursor + Pixel Watch gyro & orientation.
            var p1 = m_GeneralPages[1];
            var cursorCard = M3.Surface("Dynamic Cursor Card", p1, new Vector2(0f, 164f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Dynamic Cursor Label", cursorCard.rectTransform, "Cursore Dinamico (Auto-Nascondi)", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_DynamicCursorSegments = M3.Segments("Dynamic Cursor Mode", cursorCard.rectTransform,
                new[] { "Dinamico", "Sempre Visibile" },
                new Vector2(0f, -2f), 252f, OnSelectDynamicCursor);
            m_DynamicCursorHint = M3.Text("Dynamic Cursor Hint", cursorCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var watchGyroCard = M3.Surface("Watch Gyro Card", p1, new Vector2(0f, 52f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Watch Gyro Label", watchGyroCard.rectTransform, "Cursore Giroscopio Pixel Watch", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_WatchGyroSegments = M3.Segments("Watch Gyro Mode", watchGyroCard.rectTransform,
                new[] { "Attivo", "Disattivato" },
                new Vector2(0f, -2f), 252f, OnSelectWatchGyro);
            m_WatchGyroHint = M3.Text("Watch Gyro Hint", watchGyroCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var watchWinCard = M3.Surface("Watch Window Card", p1, new Vector2(0f, -57f), new Vector2(556f, 98f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Watch Window Label", watchWinCard.rectTransform, "Sposta / Ridimensiona Finestre", M3Theme.Type.TitleMedium,
                new Vector2(0f, 29f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_WatchWindowGyroSegments = M3.Segments("Watch Window Mode", watchWinCard.rectTransform,
                new[] { "Giroscopio Watch", "Sguardo" },
                new Vector2(0f, -3f), 252f, OnSelectWatchWindowGyro);
            m_WatchWindowGyroHint = M3.Text("Watch Window Hint", watchWinCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -34f), new Vector2(512f, 26f), M3Theme.OnSurfaceVariant);

            var watchCard = M3.Surface("Watch Y Card", p1, new Vector2(0f, -154f), new Vector2(556f, 80f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Watch Y Label", watchCard.rectTransform, "Asse Y Cursore Pixel Watch", M3Theme.Type.TitleMedium,
                new Vector2(0f, 20f), new Vector2(512f, 22f), M3Theme.OnSurface);
            m_WatchYSegments = M3.Segments("Watch Y Mode", watchCard.rectTransform,
                new[] { "Normale", "Invertito" },
                new Vector2(0f, -13f), 252f, OnSelectWatchY);

            // Page 2 (Finestre & App): simultaneous phone apps, window glass reflections, overheat alert.
            var p2 = m_GeneralPages[2];
            var phoneAppsCard = M3.Surface("Phone Apps Limit Card", p2, new Vector2(0f, 140f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Phone Apps Limit Label", phoneAppsCard.rectTransform, "App Telefono in Contemporanea", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_PhoneAppsLimitSegments = M3.Segments("Phone Apps Limit Mode", phoneAppsCard.rectTransform,
                new[] { "Limite 3 App", "Infinite" },
                new Vector2(0f, -2f), 252f, OnSelectPhoneAppsLimit);
            m_PhoneAppsLimitHint = M3.Text("Phone Apps Limit Hint", phoneAppsCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var reflectionsCard = M3.Surface("Window Reflections Card", p2, new Vector2(0f, 24f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Window Reflections Label", reflectionsCard.rectTransform, "Riflessi Finestre App", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_WindowReflectionsSegments = M3.Segments("Window Reflections Mode", reflectionsCard.rectTransform,
                new[] { "Attivi", "Disattivati" },
                new Vector2(0f, -2f), 252f, OnSelectWindowReflections);
            m_WindowReflectionsHint = M3.Text("Window Reflections Hint", reflectionsCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var thermalCard = M3.Surface("Thermal Alert Card", p2, new Vector2(0f, -92f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Thermal Alert Label", thermalCard.rectTransform, "Avviso Visore Troppo Caldo", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_ThermalAlertSegments = M3.Segments("Thermal Alert Mode", thermalCard.rectTransform,
                new[] { "Attivo (60 °C)", "Disattivato" },
                new Vector2(0f, -2f), 252f, OnSelectThermalAlerts);
            m_ThermalAlertHint = M3.Text("Thermal Alert Hint", thermalCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            // Page 3 (Sistema): Language selector, Shizuku integration + Android Phone Settings floating window.
            var p3 = m_GeneralPages[3];
            var langCard = M3.Surface("Language Card", p3, new Vector2(0f, 148f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Language Label", langCard.rectTransform, "Lingua", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_LanguageSegments = M3.Segments("Language Mode", langCard.rectTransform,
                new[] { "English", "Italiano" },
                new Vector2(0f, -2f), 252f, OnSelectLanguage);
            m_LanguageHint = M3.Text("Language Hint", langCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -37f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var shizukuCard = M3.Surface("Shizuku Card", p3, new Vector2(0f, 28f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Shizuku Label", shizukuCard.rectTransform, "Shizuku (App, Notifiche, Media)", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            m_ShizukuHint = M3.Text("Shizuku Hint", shizukuCard.rectTransform, "Stato Shizuku in verifica…", M3Theme.Type.BodyMedium,
                new Vector2(-96f, -14f), new Vector2(316f, 48f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            m_ShizukuBtn = M3.Button("Configura Shizuku", shizukuCard.rectTransform, "Configura", M3Button.Variant.Filled,
                new Vector2(174f, -14f), OnConfigureShizukuClicked, "verified_user", 172f);

            var phoneSettingsCard = M3.Surface("Phone Settings Card", p3, new Vector2(0f, -88f), new Vector2(556f, 104f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Phone Settings Label", phoneSettingsCard.rectTransform, "Impostazioni Telefono", M3Theme.Type.TitleMedium,
                new Vector2(0f, 32f), new Vector2(512f, 24f), M3Theme.OnSurface);
            M3.Text("Phone Settings Hint", phoneSettingsCard.rectTransform,
                "Apri le impostazioni complete di Android in una finestra fluttuante.", M3Theme.Type.BodyMedium,
                new Vector2(-96f, -14f), new Vector2(316f, 44f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            M3.Button("Apri Imp Telefono", phoneSettingsCard.rectTransform, "Apri Fluttuante", M3Button.Variant.Filled,
                new Vector2(168f, -14f), OnOpenPhoneSettingsClicked, "open_in_new", 188f);
        }

        void BuildControllerTab(RectTransform parent)
        {
            m_ControllerPages = new RectTransform[s_ControllerPageTitles.Length];
            for (var i = 0; i < m_ControllerPages.Length; i++)
                m_ControllerPages[i] = M3.Group($"Controller Page {i + 1}", parent);

            // Page 0 (Dispositivi): Bluetooth Selfie shutter + Nintendo Switch 1 & 2 Joy-Con connection.
            var cp0 = m_ControllerPages[0];
            var selfieCard = M3.Surface("Selfie Remote Card", cp0, new Vector2(0f, 146f), new Vector2(556f, 118f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Selfie Title", selfieCard.rectTransform, "Telecomando Selfie Bluetooth", M3Theme.Type.TitleMedium,
                new Vector2(0f, 38f), new Vector2(512f, 26f), M3Theme.OnSurface);
            m_SelfieSegments = M3.Segments("Selfie Remote Mode", selfieCard.rectTransform,
                new[] { "Attivo", "Disattivato" },
                new Vector2(0f, 0f), 252f, OnSelectSelfieRemote);
            m_SelfieHint = M3.Text("Selfie Hint", selfieCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -40f), new Vector2(512f, 30f), M3Theme.OnSurfaceVariant);

            var jcCard = M3.Surface("JoyCon Card", cp0, new Vector2(0f, -44f), new Vector2(556f, 238f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("JoyCon Title", jcCard.rectTransform, "Nintendo Switch 1 & 2 Joy-Con", M3Theme.Type.TitleMedium,
                new Vector2(0f, 95f), new Vector2(512f, 26f), M3Theme.OnSurface);
            m_JoyConStatusText = M3.Text("JoyCon Status", jcCard.rectTransform, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, 58f), new Vector2(512f, 36f), M3Theme.OnSurfaceVariant);
            m_JoyConBleButton = M3.Button("JoyCon Ble Connect", jcCard.rectTransform, "Collega Joy-Con 2 (BLE)",
                M3Button.Variant.Filled, new Vector2(0f, 10f), OnJoyConBleClicked, "bluetooth_searching", 336f);
            m_JoyConCursorSegments = M3.Segments("JoyCon Cursor Mode", jcCard.rectTransform,
                new[] { "Cursore IMU Attivo", "Disattivato" },
                new Vector2(0f, -44f), 252f, OnSelectJoyConCursor);
            m_JoyConYSegments = M3.Segments("JoyCon Y Mode", jcCard.rectTransform,
                new[] { "Asse Y: Normale", "Invertito" },
                new Vector2(0f, -92f), 252f, OnSelectJoyConY);

            // Page 1 (Mappatura): Remappable Joy-Con commands.
            var cp1 = m_ControllerPages[1];
            var mapCard = M3.Surface("JoyCon Mapping Card", cp1, new Vector2(0f, 0f), new Vector2(556f, 424f),
                M3Theme.GlassRecessed, M3Theme.k_ShapeDialog, style: VisionSurfaceStyle.Recessed);
            M3.Text("Mapping Title", mapCard.rectTransform, "Mappatura Comandi Joy-Con", M3Theme.Type.TitleMedium,
                new Vector2(-62f, 184f), new Vector2(360f, 28f), M3Theme.OnSurface, TextAlignmentOptions.Left);
            M3.Button("Reset Mappings", mapCard.rectTransform, "Default", M3Button.Variant.Outlined,
                new Vector2(204f, 184f), OnResetMappingsClicked, width: 108f);

            for (var i = 0; i < s_MappableActions.Length; i++)
            {
                var action = s_MappableActions[i];
                var rowY = 132f - i * 50f;
                var actionText = M3.Text($"Action {i}", mapCard.rectTransform,
                    JoyConMappingStore.ActionDisplayName(action), M3Theme.Type.LabelLarge,
                    new Vector2(-170f, rowY), new Vector2(180f, 34f), M3Theme.OnSurface, TextAlignmentOptions.Left);
                actionText.textWrappingMode = TextWrappingModes.NoWrap;

                var bindText = M3.Text($"Bind {i}", mapCard.rectTransform, "", M3Theme.Type.BodyMedium,
                    new Vector2(36f, rowY), new Vector2(210f, 34f), M3Theme.OnSurfaceVariant, TextAlignmentOptions.Center);
                bindText.textWrappingMode = TextWrappingModes.NoWrap;
                m_MapBindingTexts[i] = bindText;

                m_MapAssignButtons[i] = M3.Button($"Assign {i}", mapCard.rectTransform, "Assegna",
                    M3Button.Variant.Tonal, new Vector2(204f, rowY), () => OnAssignMappingClicked(action), width: 116f);
            }
        }

        void ApplyPageVisibility()
        {
            if (m_GeneralPages != null)
            {
                m_GeneralPage = Mathf.Clamp(m_GeneralPage, 0, Mathf.Max(0, m_GeneralPages.Length - 1));
                for (var i = 0; i < m_GeneralPages.Length; i++)
                {
                    if (m_GeneralPages[i] != null)
                        m_GeneralPages[i].gameObject.SetActive(m_SelectedTab == 0 && i == m_GeneralPage);
                }
            }

            if (m_ControllerPages != null)
            {
                m_ControllerPage = Mathf.Clamp(m_ControllerPage, 0, Mathf.Max(0, m_ControllerPages.Length - 1));
                for (var i = 0; i < m_ControllerPages.Length; i++)
                {
                    if (m_ControllerPages[i] != null)
                        m_ControllerPages[i].gameObject.SetActive(m_SelectedTab == 1 && i == m_ControllerPage);
                }
            }

            var page = CurrentPage;
            var count = CurrentPageCount;
            var titles = m_SelectedTab == 0 ? s_GeneralPageTitles : s_ControllerPageTitles;
            var title = page >= 0 && page < titles.Length ? AppLocalization.Translate(titles[page]) : string.Empty;
            if (m_PageLabel != null)
            {
                var pageWord = AppLocalization.T("Page", "Pagina");
                m_PageLabel.text = string.IsNullOrEmpty(title)
                    ? $"{pageWord} {page + 1} / {Mathf.Max(1, count)}"
                    : $"{pageWord} {page + 1} / {Mathf.Max(1, count)}  •  {title}";
            }
            if (m_PrevPageButton != null)
                m_PrevPageButton.Interactable = page > 0;
            if (m_NextPageButton != null)
                m_NextPageButton.Interactable = page < count - 1;
        }

        void OnSelectTab(int index)
        {
            m_SelectedTab = Mathf.Clamp(index, 0, 1);
            if (m_SelectedTab != 1)
                JoyConMappingStore.CancelLearn();
            if (m_GeneralTabRoot != null)
                m_GeneralTabRoot.gameObject.SetActive(m_SelectedTab == 0);
            if (m_ControllerTabRoot != null)
                m_ControllerTabRoot.gameObject.SetActive(m_SelectedTab == 1);
            ApplyPageVisibility();
            RefreshUi();
        }

        void OnSelectSelfieRemote(int index)
        {
            ExternalControllerInput.SetSelfieRemoteEnabled(index == 0);
            RefreshControllerTab();
        }

        void OnJoyConBleClicked()
        {
            if (ExternalControllerInput.IsJoyConSwitch2)
                ExternalControllerInput.DisconnectJoyCon2();
            else if (ExternalControllerInput.IsScanningJoyCon2)
                ExternalControllerInput.StopJoyCon2Scan();
            else
                ExternalControllerInput.StartJoyCon2Scan();
            RefreshControllerTab();
        }

        void OnSelectJoyConCursor(int index)
        {
            ExternalControllerInput.SetJoyConCursorEnabled(index == 0);
            RefreshControllerTab();
        }

        void OnSelectJoyConY(int index)
        {
            ExternalControllerInput.SetJoyConInvertY(index == 1);
            RefreshControllerTab();
        }

        void OnAssignMappingClicked(JoyConAction action)
        {
            if (JoyConMappingStore.LearningAction == action)
            {
                JoyConMappingStore.CancelLearn();
                JoyConMappingStore.CyclePresetBinding(action);
            }
            else if (ExternalControllerInput.IsJoyConConnected)
            {
                JoyConMappingStore.BeginLearnAction(action);
            }
            else
            {
                JoyConMappingStore.CyclePresetBinding(action);
            }
            RefreshControllerTab();
        }

        void OnResetMappingsClicked()
        {
            JoyConMappingStore.ResetDefaults();
            RefreshControllerTab();
        }

        void CloseSelf() => m_Core?.Demos?.CloseApp("settings");

        void OnSelectTracking(int index)
        {
            if (m_Core == null || m_Core.Fusion == null)
                return;
            var sixDof = index == 0;
            m_Core.Passthrough?.SetUltrawide(!sixDof);
            m_Core.Fusion.SetMode(sixDof ? HeadPoseFusion.Mode.SixDof : HeadPoseFusion.Mode.ThreeDof);
            RefreshUi();
        }

        void OnSelectCamera(int index)
        {
            if (m_Core == null || m_Core.Passthrough == null)
                return;
            var ultrawide = index == 1;
            m_Core.Passthrough.SetUltrawide(ultrawide);
            if (!m_Core.Passthrough.IsOn)
            {
                m_Core.Fusion?.SetMode(ultrawide ? HeadPoseFusion.Mode.ThreeDof : HeadPoseFusion.Mode.SixDof);
                m_Core.Passthrough.Choose(true);
            }
            RefreshUi();
        }

        void OnSelectMovingCamera(int index)
        {
            m_Core?.Passthrough?.SetMovingCamera(index == 0);
            RefreshUi();
        }

        void OnSelectVisionPinch(int index)
        {
            PinchRouter.SetVisionPinchEnabled(index == 0);
            RefreshUi();
        }

        void OnSelectDynamicCursor(int index)
        {
            SettingsPanelHub.SetAlwaysShowCursor(index == 1);
            RefreshUi();
        }

        void OnSelectWatchGyro(int index)
        {
            WatchLink.SetGyroCursorEnabled(index == 0);
            RefreshUi();
        }

        void OnSelectWatchWindowGyro(int index)
        {
            WatchLink.SetGyroWindowControlEnabled(index == 0);
            RefreshUi();
        }

        void OnSelectWatchY(int index)
        {
            WatchLink.SetInvertPitchY(index == 1);
            RefreshUi();
        }

        void OnConfigureShizukuClicked()
        {
            SettingsPanelHub.OpenShizukuSetup();
        }

        public void OpenPhoneSettingsFloating() => OnOpenPhoneSettingsClicked();

        void OnOpenPhoneSettingsClicked()
        {
            var demos = m_Core != null ? m_Core.Demos : null;
            PhoneAppShortcutStore.LaunchPackage(demos, "com.android.settings", AppLocalization.Translate("Impostazioni Telefono"));
        }

        void OnSelectPhoneAppsLimit(int index)
        {
            SettingsPanelHub.SetUnlimitedPhoneApps(index == 1);
            RefreshUi();
        }

        void OnSelectThermalAlerts(int index)
        {
            SettingsPanelHub.SetThermalAlertsEnabled(index == 0);
            RefreshUi();
        }

        void OnSelectWindowReflections(int index)
        {
            SettingsPanelHub.SetWindowReflectionsEnabled(index == 0);
            RefreshUi();
        }

        void OnSelectLanguage(int index)
        {
            AppLocalization.SetLanguage(index == 1 ? AppLanguage.Italian : AppLanguage.English);
            RefreshUi();
        }

        void RefreshUi()
        {
            if (m_TabSegments != null && m_TabSegments.Length == 2)
            {
                m_TabSegments[0].Selected = m_SelectedTab == 0;
                m_TabSegments[1].Selected = m_SelectedTab == 1;
            }
            var ultrawide = m_Core != null && m_Core.Passthrough != null && m_Core.Passthrough.UseUltrawide;
            if (m_CameraSegments != null && m_CameraSegments.Length == 2)
            {
                m_CameraSegments[0].Selected = !ultrawide;
                m_CameraSegments[1].Selected = ultrawide;
            }
            if (m_CameraHint != null)
            {
                m_CameraHint.text = AppLocalization.Translate(ultrawide
                    ? "Grandangolare 0.5× (~110° FOV, default): massimo angolo per mani, pinch e scorrimento."
                    : "Principale (~68° FOV): tracciamento 6DoF ARCore completo e ancoraggio spaziale.");
            }

            var movingCameraOn = m_Core == null || m_Core.Passthrough == null || m_Core.Passthrough.MovingCamera;
            if (m_MovingCameraSegments != null && m_MovingCameraSegments.Length == 2)
            {
                m_MovingCameraSegments[0].Selected = movingCameraOn;
                m_MovingCameraSegments[1].Selected = !movingCameraOn;
            }
            if (m_MovingCameraHint != null)
            {
                m_MovingCameraHint.text = AppLocalization.Translate(movingCameraOn
                    ? "Camera mobile (6DoF): compensa la rotazione per ridurre la nausea restando ancorata al mondo."
                    : "Camera fissa su schermo: la visuale resta centrata davanti agli occhi senza ritardi di movimento.");
            }

            var visionOn = PinchRouter.VisionPinchEnabled;
            if (m_VisionPinchSegments != null && m_VisionPinchSegments.Length == 2)
            {
                m_VisionPinchSegments[0].Selected = visionOn;
                m_VisionPinchSegments[1].Selected = !visionOn;
            }
            if (m_VisionPinchHint != null)
            {
                m_VisionPinchHint.text = AppLocalization.Translate(visionOn
                    ? "Pinch visivo attivo: tocca per cliccare o tieni premuto e trascina per scorrere."
                    : "Pinch visivo disattivato. Il rilevamento del palmo aperto per la Home resta sempre attivo.");
            }

            var alwaysCursor = SettingsPanelHub.AlwaysShowCursor;
            if (m_DynamicCursorSegments != null && m_DynamicCursorSegments.Length == 2)
            {
                m_DynamicCursorSegments[0].Selected = !alwaysCursor;
                m_DynamicCursorSegments[1].Selected = alwaysCursor;
            }
            if (m_DynamicCursorHint != null)
            {
                m_DynamicCursorHint.text = AppLocalization.Translate(alwaysCursor
                    ? "Cursore sempre visibile ovunque nello spazio."
                    : "Si nasconde lontano dalle finestre. Con Watch o Joy-Con resta sempre visibile.");
            }

            var watchGyroOn = WatchLink.GyroCursorEnabled;
            if (m_WatchGyroSegments != null && m_WatchGyroSegments.Length == 2)
            {
                m_WatchGyroSegments[0].Selected = watchGyroOn;
                m_WatchGyroSegments[1].Selected = !watchGyroOn;
            }
            if (m_WatchGyroHint != null)
            {
                m_WatchGyroHint.text = AppLocalization.Translate(watchGyroOn
                    ? "Muovi il cursore a schermo ruotando il polso con il giroscopio del Pixel Watch."
                    : "Cursore fisso al centro dello schermo (come senza Watch).");
            }

            var watchWindowGyroOn = WatchLink.GyroWindowControlEnabled;
            if (m_WatchWindowGyroSegments != null && m_WatchWindowGyroSegments.Length == 2)
            {
                m_WatchWindowGyroSegments[0].Selected = watchWindowGyroOn;
                m_WatchWindowGyroSegments[1].Selected = !watchWindowGyroOn;
            }
            if (m_WatchWindowGyroHint != null)
            {
                m_WatchWindowGyroHint.text = AppLocalization.Translate(watchWindowGyroOn
                    ? "Trascini e ridimensioni le finestre ruotando il polso con il Watch."
                    : "Le finestre seguono lo sguardo durante trascinamento e ridimensionamento.");
            }

            var invertY = WatchLink.InvertPitchY;
            if (m_WatchYSegments != null && m_WatchYSegments.Length == 2)
            {
                m_WatchYSegments[0].Selected = !invertY;
                m_WatchYSegments[1].Selected = invertY;
            }

            var sixDof = m_Core != null && m_Core.Fusion != null && m_Core.Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof;
            if (m_TrackingSegments != null && m_TrackingSegments.Length == 2)
            {
                m_TrackingSegments[0].Selected = sixDof;
                m_TrackingSegments[1].Selected = !sixDof;
            }

            var unlimitedApps = SettingsPanelHub.UnlimitedPhoneApps;
            if (m_PhoneAppsLimitSegments != null && m_PhoneAppsLimitSegments.Length == 2)
            {
                m_PhoneAppsLimitSegments[0].Selected = !unlimitedApps;
                m_PhoneAppsLimitSegments[1].Selected = unlimitedApps;
            }
            if (m_PhoneAppsLimitHint != null)
            {
                m_PhoneAppsLimitHint.text = AppLocalization.Translate(unlimitedApps
                    ? "Blocco rimosso: puoi aprire infinite app telefono contemporaneamente."
                    : "Massimo 3 app telefono aperte insieme per proteggere memoria e fluidità.");
            }

            var thermalAlerts = SettingsPanelHub.ThermalAlertsEnabled;
            if (m_ThermalAlertSegments != null && m_ThermalAlertSegments.Length == 2)
            {
                m_ThermalAlertSegments[0].Selected = thermalAlerts;
                m_ThermalAlertSegments[1].Selected = !thermalAlerts;
            }
            if (m_ThermalAlertHint != null)
            {
                m_ThermalAlertHint.text = AppLocalization.Translate(thermalAlerts
                    ? "Mostra l'avviso visore troppo caldo quando la temperatura supera i 60 °C."
                    : "Avviso visore troppo caldo disattivato.");
            }

            var reflectionsOn = SettingsPanelHub.WindowReflectionsEnabled;
            if (m_WindowReflectionsSegments != null && m_WindowReflectionsSegments.Length == 2)
            {
                m_WindowReflectionsSegments[0].Selected = reflectionsOn;
                m_WindowReflectionsSegments[1].Selected = !reflectionsOn;
            }
            if (m_WindowReflectionsHint != null)
            {
                m_WindowReflectionsHint.text = AppLocalization.Translate(reflectionsOn
                    ? "Riflesso vetro attivo sulle finestre (sempre disattivo in modalità Cinema curva)."
                    : "Riflesso vetro disattivato su tutte le finestre delle app.");
            }

            if (m_LanguageSegments != null && m_LanguageSegments.Length == 2)
            {
                m_LanguageSegments[0].Selected = AppLocalization.IsEnglish;
                m_LanguageSegments[1].Selected = AppLocalization.IsItalian;
            }
            if (m_LanguageHint != null)
            {
                m_LanguageHint.text = AppLocalization.T(
                    "Active language: English (default). Switch anytime to Italiano.",
                    "Lingua attiva: Italiano. Puoi tornare a English in qualsiasi momento.");
            }

            if (m_ShizukuHint != null)
            {
                var bridge = SystemBridge.Instance;
                if (bridge != null && bridge.IsShizukuReady)
                {
                    m_ShizukuHint.text = AppLocalization.Translate(bridge.NotificationAccessEnabled
                        ? "Shizuku pronto • App telefono, notifiche e media attivi."
                        : "Shizuku pronto • Attiva l'accesso alle notifiche.");
                }
                else
                {
                    m_ShizukuHint.text = AppLocalization.Translate(
                        "Configura Shizuku per app del telefono, banner notifiche e controllo media.");
                }
            }

            RefreshControllerTab();
        }

        void RefreshControllerTab()
        {
            var selfieOn = ExternalControllerInput.SelfieRemoteEnabled;
            if (m_SelfieSegments != null && m_SelfieSegments.Length == 2)
            {
                m_SelfieSegments[0].Selected = selfieOn;
                m_SelfieSegments[1].Selected = !selfieOn;
            }
            if (m_SelfieHint != null)
            {
                m_SelfieHint.text = AppLocalization.Translate(selfieOn
                    ? "Tastino scatto BT attivo: premi per click, tieni premuto per trascinare."
                    : "Telecomando selfie disattivato: i tasti volume/fotocamera usano il comportamento di sistema.");
            }

            if (m_JoyConStatusText != null)
            {
                if (ExternalControllerInput.IsJoyConConnected)
                {
                    var kind = ExternalControllerInput.IsJoyConSwitch2 ? "Switch 2 BLE" : "Switch 1 BT HID";
                    var imu = ExternalControllerInput.HasJoyConImu ? "IMU attivo" : "solo tasti/stick";
                    m_JoyConStatusText.text = AppLocalization.Translate($"Connesso: {ExternalControllerInput.JoyConName} ({kind}, {imu})");
                }
                else
                {
                    m_JoyConStatusText.text = AppLocalization.Translate(
                        $"Joy-Con 1: associa in Bluetooth Android • Joy-Con 2: {ExternalControllerInput.ScanStatus}");
                }
            }

            if (m_JoyConBleButton != null)
            {
                if (ExternalControllerInput.IsJoyConSwitch2)
                    m_JoyConBleButton.Text = "Disconnetti Joy-Con 2";
                else if (ExternalControllerInput.IsScanningJoyCon2)
                    m_JoyConBleButton.Text = "Interrompi ricerca BLE";
                else
                    m_JoyConBleButton.Text = "Collega Joy-Con 2 (BLE)";
            }

            var jcCursor = ExternalControllerInput.JoyConCursorEnabled;
            if (m_JoyConCursorSegments != null && m_JoyConCursorSegments.Length == 2)
            {
                m_JoyConCursorSegments[0].Selected = jcCursor;
                m_JoyConCursorSegments[1].Selected = !jcCursor;
            }

            var jcInvert = ExternalControllerInput.JoyConInvertY;
            if (m_JoyConYSegments != null && m_JoyConYSegments.Length == 2)
            {
                m_JoyConYSegments[0].Selected = !jcInvert;
                m_JoyConYSegments[1].Selected = jcInvert;
            }

            var learning = JoyConMappingStore.LearningAction;
            for (var i = 0; i < s_MappableActions.Length; i++)
            {
                var action = s_MappableActions[i];
                var isLearning = learning == action;
                if (m_MapBindingTexts[i] != null)
                {
                    m_MapBindingTexts[i].text = isLearning
                        ? AppLocalization.Translate("Premi tasto sul Joy-Con…")
                        : JoyConMappingStore.GetBoundButtonsSummary(action);
                }
                if (m_MapAssignButtons[i] != null)
                {
                    m_MapAssignButtons[i].Selected = isLearning;
                    m_MapAssignButtons[i].Text = isLearning ? "Cicla" : "Assegna";
                }
            }
        }
    }
}
