using System;
using System.Collections.Generic;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CardboardXR.Hands
{
    // Apple visionOS-style bottom window chrome & external curved corner resize handle:
    //   - Left circular dot ("close"): closes the window/card.
    //   - Center translucent grab pill ("• ━━━━━"): 1 click grabs the window to move in 3D
    //     space (Watch gyro or head gaze + crown distance), 1 click anywhere releases it.
    //   - Right circular dot ("push_pin"): toggles room-anchored ARCore lock vs follow-me floating.
    //   - Bottom-right external curved arc ("╯"): 1 click starts drag-to-resize, 2nd click anywhere
    //     finishes resizing.
    public class FloatingWindowHandle : MonoBehaviour
    {
        const float k_MinWindowWidth = 180f;
        const float k_BarWidth = 268f;
        const float k_BarHeight = 44f;
        const float k_BarOffsetBelow = 30f;
        const float k_CornerSize = 54f;
        const float k_CornerOffsetOut = 10f;
        const float k_CornerArcRadius = 36f;
        const float k_CornerStrokeRest = 2.8f;
        const float k_CornerStrokeHover = 3.6f;
        const float k_CornerStrokeActive = 4.2f;
        const float k_RestingAlpha = 0f;
        const float k_GraceSeconds = 0.55f;
        const float k_FadeInSpeed = 9f;
        const float k_FadeOutSpeed = 5.5f;
        static readonly Vector2 k_PillRestSize = new(156f, 10f);
        static readonly Vector2 k_PillHoverSize = new(172f, 13f);
        static readonly Vector2 k_PillHeldSize = new(176f, 14f);
        const float k_DepthHitWidth = 44f;
        const float k_DepthHitHeight = 112f;
        const float k_DepthOffsetOut = 22f;
        static readonly Vector2 k_DepthPillRestSize = new(9f, 76f);
        static readonly Vector2 k_DepthPillHoverSize = new(12f, 90f);
        static readonly Vector2 k_DepthPillHeldSize = new(13f, 94f);

        static readonly HashSet<Transform> s_Excluded = new();
        static readonly List<FloatingWindowHandle> s_All = new();
        static Transform s_CurrentHead;
        static GazePointer s_CurrentGaze;

        sealed class HoverRelay : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            public bool Hovered { get; private set; }
            public void OnPointerEnter(PointerEventData eventData) => Hovered = true;
            public void OnPointerExit(PointerEventData eventData) => Hovered = false;
            void OnDisable() => Hovered = false;
        }

        RectTransform m_Panel;
        RectTransform m_Bar;
        CanvasGroup m_Group;
        RectTransform m_TopOrnament;
        CanvasGroup m_TopOrnamentGroup;
        Image m_MovePillImage;
        RectTransform m_MovePillRect;
        HoverRelay m_MoveHover;
        GameObject m_MoveHitObject;
        M3Button m_CloseButton;
        M3Button m_FloatButton;
        RectTransform m_CinemaPill;
        CanvasGroup m_CinemaGroup;
        M3Button m_CinemaButton;
        M3Button m_EmbeddedCinemaButton;
        HoverRelay m_CinemaHover;
        RectTransform m_ResizeCorner;
        CanvasGroup m_ResizeGroup;
        Image m_ResizeArcImage;
        VisionSurfaceEffect m_ResizeArcFx;
        HoverRelay m_ResizeHover;
        GameObject m_ResizeHitObject;
        RectTransform m_DepthHandle;
        CanvasGroup m_DepthGroup;
        Image m_DepthPillImage;
        RectTransform m_DepthPillRect;
        HoverRelay m_DepthHover;
        GameObject m_DepthHitObject;
        Action m_OnClose;
        bool m_IsSettingsPanel;
        bool m_RestoreOnRecenter = true;
        bool m_AllowCinemaMode;
        bool m_ClosedByHandle;
        float m_LastHoverTime = float.NegativeInfinity;
        float m_Alpha = k_RestingAlpha;
        float m_LastPanelWidth = -1f;
        float m_LastPanelHeight = -1f;
        float m_CinemaCurve01;
        float m_CinemaRadiusLocal = 2400f;

        public RectTransform Panel => m_Panel;
        public bool IsSettingsPanel => m_IsSettingsPanel;
        public bool RestoreOnRecenter => m_RestoreOnRecenter;
        public bool AllowCinemaMode => m_AllowCinemaMode;
        public bool WasClosedByHandle => m_ClosedByHandle;
        public M3Button CinemaButton => m_EmbeddedCinemaButton != null ? m_EmbeddedCinemaButton : m_CinemaButton;
        public RectTransform TopCinemaPill => m_CinemaPill;
        public RectTransform DepthHandle => m_DepthHandle;

        public static IReadOnlyList<FloatingWindowHandle> All => s_All;

        public static void Exclude(Transform target)
        {
            s_Excluded.RemoveWhere(t => t == null);
            if (target != null)
                s_Excluded.Add(target);
        }

        public static bool IsExcluded(Transform target) =>
            target != null && s_Excluded.Contains(target);

        public static bool TryGetMoveHandle(GameObject target, out RectTransform panel, out bool isSettingsPanel)
        {
            panel = null;
            isSettingsPanel = false;
            if (target == null)
                return false;
            var tr = target.transform;
            for (var i = 0; i < s_All.Count; i++)
            {
                var h = s_All[i];
                if (h == null || h.m_MoveHitObject == null || !h.gameObject.activeInHierarchy)
                    continue;
                if (tr == h.m_MoveHitObject.transform || tr.IsChildOf(h.m_MoveHitObject.transform))
                {
                    panel = h.m_Panel != null ? h.m_Panel : h.transform as RectTransform;
                    isSettingsPanel = h.m_IsSettingsPanel;
                    return panel != null || isSettingsPanel;
                }
            }
            return false;
        }

        public static bool TryGetResizeHandle(GameObject target, out RectTransform panel)
        {
            panel = null;
            if (target == null)
                return false;
            var tr = target.transform;
            for (var i = 0; i < s_All.Count; i++)
            {
                var h = s_All[i];
                if (h == null || h.m_ResizeHitObject == null || !h.gameObject.activeInHierarchy)
                    continue;
                if (tr == h.m_ResizeHitObject.transform || tr.IsChildOf(h.m_ResizeHitObject.transform))
                {
                    panel = h.m_Panel != null ? h.m_Panel : h.transform as RectTransform;
                    return panel != null;
                }
            }
            return false;
        }

        public static bool TryGetDepthHandle(GameObject target, out RectTransform panel)
        {
            panel = null;
            if (target == null)
                return false;
            var tr = target.transform;
            for (var i = 0; i < s_All.Count; i++)
            {
                var h = s_All[i];
                if (h == null || h.m_DepthHitObject == null || !h.gameObject.activeInHierarchy)
                    continue;
                if (tr == h.m_DepthHitObject.transform || tr.IsChildOf(h.m_DepthHitObject.transform))
                {
                    panel = h.m_Panel != null ? h.m_Panel : h.transform as RectTransform;
                    return panel != null;
                }
            }
            return false;
        }

        // Optional explicit configuration for windows with custom close logic (e.g. BrowserWindow, BrowserKeyboard, Settings).
        public static FloatingWindowHandle Configure(RectTransform panel, Action onClose,
            bool isSettingsPanel = false, bool restoreOnRecenter = true, bool allowCinemaMode = false)
        {
            if (panel == null)
                return null;
            var handle = panel.GetComponent<FloatingWindowHandle>();
            if (handle == null)
                handle = panel.gameObject.AddComponent<FloatingWindowHandle>();
            handle.m_OnClose = onClose;
            handle.m_IsSettingsPanel = isSettingsPanel;
            handle.m_RestoreOnRecenter = restoreOnRecenter;
            handle.m_AllowCinemaMode = allowCinemaMode && !isSettingsPanel;
            handle.EnsureBuilt();
            handle.SyncCinemaPill();
            return handle;
        }

        // Called once a frame from PinchInput to auto-attach handles to any active world-space window
        // and update their visibility and hover animation against the current gaze ray.
        public static void UpdateAll(GazePointer gaze)
        {
            if (gaze == null)
                return;
            s_CurrentHead = gaze.transform;
            s_CurrentGaze = gaze;
            SpatialWindowVisuals.SetActiveHead(gaze.transform);
            SpatialWindowVisuals.SetActiveGrabbedPanel(WatchGrabController.HeldCanvas);
            SpatialWindowVisuals.UpdateGlassGyroOffset(gaze.transform.rotation);

            // Attach automatically to any active GazeCanvas window that isn't excluded.
            var canvases = GazeCanvas.Active;
            for (var i = 0; i < canvases.Count; i++)
            {
                var canvas = canvases[i];
                if (canvas == null)
                    continue;
                var tr = canvas.transform;
                if (s_Excluded.Contains(tr) ||
                    SettingsSummoner.IsLookDownTarget(canvas.gameObject) ||
                    SettingsSummoner.IsLookUpTarget(canvas.gameObject) ||
                    SettingsSummoner.IsPalmButtonTarget(canvas.gameObject) ||
                    SettingsSummoner.IsOnPanel(canvas.gameObject))
                    continue;
                var rect = tr as RectTransform;
                if (rect == null || rect.rect.width < k_MinWindowWidth)
                    continue;
                if (canvas.GetComponent<FloatingWindowHandle>() == null)
                {
                    var h = canvas.gameObject.AddComponent<FloatingWindowHandle>();
                    h.EnsureBuilt();
                }
            }

            var ray = gaze.PointerRay;
            var now = Time.unscaledTime;
            var dt = Time.unscaledDeltaTime;
            CinemaModeController.Tick(dt, gaze);
            for (var i = s_All.Count - 1; i >= 0; i--)
            {
                var h = s_All[i];
                if (h == null)
                {
                    s_All.RemoveAt(i);
                    continue;
                }
                if (!h.gameObject.activeInHierarchy)
                    continue;
                h.Tick(ray, now, dt);
            }
        }

        public static void RestoreClosedPanels()
        {
            for (var i = 0; i < s_All.Count; i++)
            {
                var h = s_All[i];
                if (h == null || !h.m_ClosedByHandle || !h.m_RestoreOnRecenter)
                    continue;
                h.m_ClosedByHandle = false;
                M3Fade.Show(h.gameObject);
            }
        }

        void Awake()
        {
            if (!s_All.Contains(this))
                s_All.Add(this);
        }

        void OnDestroy()
        {
            if (CinemaModeController.IsCinemaPanel(m_Panel))
                CinemaModeController.Exit(immediate: true);
            s_All.Remove(this);
        }

        void EnsureBuilt()
        {
            if (!s_All.Contains(this))
                s_All.Add(this);
            if (m_Bar != null)
                return;
            m_Panel = transform as RectTransform;
            if (m_Panel == null)
                return;

            // Apple visionOS detached bottom chrome: circular close dot (•) + sleek translucent grab pill (━━━━━) + pin dot.
            m_Bar = M3.Group("Window Floating Handle", m_Panel, Vector2.zero, new Vector2(k_BarWidth, k_BarHeight));
            m_Group = m_Bar.gameObject.AddComponent<CanvasGroup>();
            SetChromeGroup(m_Group, k_RestingAlpha, false);

            m_CloseButton = M3.IconButton("Close Window", m_Bar, "close", M3Button.Variant.Tonal,
                new Vector2(-114f, 0f), OnCloseClicked, 34f);

            var moveHit = M3.Surface("Move Window", m_Bar, Vector2.zero, new Vector2(168f, 44f),
                Color.clear, M3Theme.k_ShapeFull, raycastTarget: true, style: VisionSurfaceStyle.Pure);
            m_MoveHitObject = moveHit.gameObject;
            var moveBtn = moveHit.gameObject.AddComponent<Button>();
            moveBtn.transition = Selectable.Transition.None;
            moveBtn.targetGraphic = moveHit;
            moveBtn.onClick.AddListener(OnMoveClicked);
            m_MoveHover = moveHit.gameObject.AddComponent<HoverRelay>();

            m_MovePillImage = M3.Surface("Grab Pill", moveHit.rectTransform, Vector2.zero, k_PillRestSize,
                M3Theme.GlassRestingBar, M3Theme.k_ShapeFull, raycastTarget: false,
                style: VisionSurfaceStyle.Glossy, rimStrength: 0.90f, sheenStrength: 0.95f);
            m_MovePillRect = m_MovePillImage.rectTransform;

            m_FloatButton = M3.IconButton("Toggle Floating", m_Bar, "push_pin", M3Button.Variant.Tonal,
                new Vector2(114f, 0f), OnFloatToggleClicked, 34f);

            // Apple visionOS bottom-right external curved corner arc ("╯") for 1-click toggle drag-to-resize.
            m_ResizeCorner = M3.Group("Window Resize Corner", m_Panel, Vector2.zero, new Vector2(k_CornerSize, k_CornerSize));
            m_ResizeGroup = m_ResizeCorner.gameObject.AddComponent<CanvasGroup>();
            SetChromeGroup(m_ResizeGroup, k_RestingAlpha, false);

            var resizeHit = M3.Surface("Resize Hit", m_ResizeCorner, Vector2.zero, new Vector2(k_CornerSize, k_CornerSize),
                Color.clear, M3Theme.k_ShapeFull, raycastTarget: true, style: VisionSurfaceStyle.Pure);
            m_ResizeHitObject = resizeHit.gameObject;
            var resizeBtn = resizeHit.gameObject.AddComponent<Button>();
            resizeBtn.transition = Selectable.Transition.None;
            resizeBtn.targetGraphic = resizeHit;
            resizeBtn.onClick.AddListener(OnResizeClicked);
            m_ResizeHover = resizeHit.gameObject.AddComponent<HoverRelay>();

            m_ResizeArcImage = M3.Surface("Corner Arc", m_ResizeCorner, Vector2.zero, new Vector2(k_CornerSize, k_CornerSize),
                M3Theme.GlassRestingBar, k_CornerArcRadius, raycastTarget: false, style: VisionSurfaceStyle.CornerArc,
                rimStrength: k_CornerStrokeRest, sheenStrength: 0.9f);
            m_ResizeArcFx = m_ResizeArcImage.GetComponent<VisionSurfaceEffect>();

            // Right-side vertical grab pill: hold/click + look up pushes farther, look down pulls closer.
            m_DepthHandle = M3.Group("Window Depth Handle", m_Panel, Vector2.zero, new Vector2(k_DepthHitWidth, k_DepthHitHeight));
            m_DepthGroup = m_DepthHandle.gameObject.AddComponent<CanvasGroup>();
            SetChromeGroup(m_DepthGroup, k_RestingAlpha, false);

            var depthHit = M3.Surface("Depth Hit", m_DepthHandle, Vector2.zero, new Vector2(k_DepthHitWidth, k_DepthHitHeight),
                Color.clear, M3Theme.k_ShapeFull, raycastTarget: true, style: VisionSurfaceStyle.Pure);
            m_DepthHitObject = depthHit.gameObject;
            var depthBtn = depthHit.gameObject.AddComponent<Button>();
            depthBtn.transition = Selectable.Transition.None;
            depthBtn.targetGraphic = depthHit;
            depthBtn.onClick.AddListener(OnDepthClicked);
            m_DepthHover = depthHit.gameObject.AddComponent<HoverRelay>();

            m_DepthPillImage = M3.Surface("Depth Pill", m_DepthHandle, Vector2.zero, k_DepthPillRestSize,
                M3Theme.GlassRestingBar, M3Theme.k_ShapeFull, raycastTarget: false,
                style: VisionSurfaceStyle.Glossy, rimStrength: 0.90f, sheenStrength: 0.95f);
            m_DepthPillRect = m_DepthPillImage.rectTransform;

            UpdateBarPosition();
            EnsureTopOrnament();
            SyncCinemaPill();
            if (!m_IsSettingsPanel && m_Panel != null)
                SpatialWindowVisuals.Attach(m_Panel);
        }

        void SyncCinemaPill()
        {
            if (m_Panel == null)
                return;
            if (m_AllowCinemaMode && !m_IsSettingsPanel)
            {
                if (m_CinemaPill == null)
                {
                    m_CinemaPill = M3.Group("Top Cinema Pill", m_Panel, Vector2.zero, new Vector2(42f, 42f));
                    m_CinemaGroup = m_CinemaPill.gameObject.AddComponent<CanvasGroup>();
                    SetChromeGroup(m_CinemaGroup, m_Alpha, m_Alpha > 0.15f);
                    m_CinemaButton = M3.IconButton("Cinema Mode", m_CinemaPill, "movie", M3Button.Variant.Tonal,
                        Vector2.zero, OnCinemaClicked, 38f);
                    m_CinemaHover = m_CinemaButton.gameObject.AddComponent<HoverRelay>();
                }
                EnsureTopOrnament();
                PositionCinemaPill();
            }
            else
            {
                if (m_CinemaPill != null)
                {
                    if (Application.isPlaying)
                        Destroy(m_CinemaPill.gameObject);
                    else
                        DestroyImmediate(m_CinemaPill.gameObject);
                    m_CinemaPill = null;
                    m_CinemaGroup = null;
                    m_CinemaButton = null;
                    m_CinemaHover = null;
                }
                m_EmbeddedCinemaButton = null;
            }
        }

        void EnsureTopOrnament()
        {
            if (m_Panel == null)
                return;
            if (m_TopOrnament == null)
            {
                var found = m_Panel.Find("Top Ornament") as RectTransform;
                if (found == null)
                    return;
                m_TopOrnament = found;
                m_TopOrnamentGroup = found.GetComponent<CanvasGroup>();
                if (m_TopOrnamentGroup == null)
                    m_TopOrnamentGroup = found.gameObject.AddComponent<CanvasGroup>();
                SetChromeGroup(m_TopOrnamentGroup, m_Alpha, m_Alpha > 0.15f);
            }

            if (m_AllowCinemaMode && !m_IsSettingsPanel)
            {
                if (m_EmbeddedCinemaButton == null && m_TopOrnament != null)
                {
                    var embedded = m_TopOrnament.Find("Cinema Mode");
                    if (embedded != null)
                        m_EmbeddedCinemaButton = embedded.GetComponent<M3Button>();
                }
            }
            else
            {
                m_EmbeddedCinemaButton = null;
            }

            PositionCinemaPill();
        }

        void PositionCinemaPill()
        {
            if (m_CinemaPill == null || m_Panel == null)
                return;
            if (m_EmbeddedCinemaButton != null)
            {
                if (m_CinemaPill.gameObject.activeSelf)
                    m_CinemaPill.gameObject.SetActive(false);
                return;
            }
            if (!m_CinemaPill.gameObject.activeSelf)
                m_CinemaPill.gameObject.SetActive(true);
            var r = m_Panel.rect;
            if (m_TopOrnament != null && m_TopOrnament.gameObject.activeSelf)
            {
                var topY = m_TopOrnament.anchoredPosition.y;
                var rightX = m_TopOrnament.anchoredPosition.x + m_TopOrnament.rect.width * 0.5f + 28f;
                m_CinemaPill.anchoredPosition = new Vector2(rightX, topY);
            }
            else
            {
                m_CinemaPill.anchoredPosition = new Vector2(0f, r.height * 0.5f + 26f);
            }
        }

        public static void ApplyCinemaCurvature(RectTransform panel, float curve01, float radiusLocal)
        {
            if (panel == null)
                return;
            if (panel.TryGetComponent<FloatingWindowHandle>(out var handle))
                handle.ApplyCurvatureInternal(curve01, radiusLocal);
        }

        static float ComputeTangentYawDeg(float xPanel, float radiusLocal, float curve01)
        {
            if (curve01 <= 0.0005f)
                return 0f;
            var r = Mathf.Max(Mathf.Abs(xPanel) * 1.05f, Mathf.Max(50f, radiusLocal));
            return Mathf.Asin(Mathf.Clamp(xPanel / r, -0.98f, 0.98f)) * Mathf.Rad2Deg * Mathf.Clamp01(curve01);
        }

        static void CurvePanelChildRect(RectTransform rt, float xPanel, float radiusLocal, float curve01)
        {
            if (rt == null)
                return;
            var z = CurvedScreenMeshEffect.ComputeCurvedZ(xPanel, radiusLocal, curve01);
            var lp = rt.localPosition;
            lp.z = z;
            rt.localPosition = lp;
            rt.localRotation = curve01 <= 0.0005f
                ? Quaternion.identity
                : Quaternion.Euler(0f, ComputeTangentYawDeg(xPanel, radiusLocal, curve01), 0f);
        }

        void ApplyCurvatureInternal(float curve01, float radiusLocal)
        {
            m_CinemaCurve01 = Mathf.Clamp01(curve01);
            m_CinemaRadiusLocal = Mathf.Max(50f, radiusLocal);

            if (m_CloseButton != null && m_CloseButton.transform is RectTransform closeRt)
                CurvePanelChildRect(closeRt, closeRt.localPosition.x, m_CinemaRadiusLocal, m_CinemaCurve01);
            if (m_FloatButton != null && m_FloatButton.transform is RectTransform floatRt)
                CurvePanelChildRect(floatRt, floatRt.localPosition.x, m_CinemaRadiusLocal, m_CinemaCurve01);
            if (m_ResizeCorner != null)
                CurvePanelChildRect(m_ResizeCorner, m_ResizeCorner.localPosition.x, m_CinemaRadiusLocal, m_CinemaCurve01);
            if (m_DepthHandle != null)
                CurvePanelChildRect(m_DepthHandle, m_DepthHandle.localPosition.x, m_CinemaRadiusLocal, m_CinemaCurve01);
            if (m_CinemaPill != null && m_CinemaPill.gameObject.activeSelf)
                CurvePanelChildRect(m_CinemaPill, m_CinemaPill.localPosition.x, m_CinemaRadiusLocal, m_CinemaCurve01);

            if (m_TopOrnament != null)
            {
                var parentOffsetX = m_TopOrnament.localPosition.x;
                for (var i = 0; i < m_TopOrnament.childCount; i++)
                {
                    if (m_TopOrnament.GetChild(i) is RectTransform childRt)
                        CurvePanelChildRect(childRt, parentOffsetX + childRt.localPosition.x, m_CinemaRadiusLocal, m_CinemaCurve01);
                }
            }
        }

        public static float ComputeTargetChromeAlpha(bool isHeld, bool isResizing, bool isGazed, float secondsSinceLastGaze) =>
            isHeld || isResizing || isGazed || secondsSinceLastGaze <= k_GraceSeconds ? 1f : k_RestingAlpha;

        void UpdateBarPosition()
        {
            if (m_Panel == null || m_Bar == null)
                return;
            var r = m_Panel.rect;
            if (Mathf.Approximately(r.width, m_LastPanelWidth) && Mathf.Approximately(r.height, m_LastPanelHeight))
                return;
            m_LastPanelWidth = r.width;
            m_LastPanelHeight = r.height;
            m_Bar.anchoredPosition = new Vector2(0f, -r.height * 0.5f - k_BarOffsetBelow);
            if (m_ResizeCorner != null)
                m_ResizeCorner.anchoredPosition = new Vector2(r.width * 0.5f + k_CornerOffsetOut, -r.height * 0.5f - k_CornerOffsetOut);
            if (m_DepthHandle != null)
                m_DepthHandle.anchoredPosition = new Vector2(r.width * 0.5f + k_DepthOffsetOut, 0f);
            PositionCinemaPill();
            if (m_CinemaCurve01 > 0.0005f)
                ApplyCurvatureInternal(m_CinemaCurve01, m_CinemaRadiusLocal);
        }

        void Tick(Ray ray, float now, float dt)
        {
            EnsureBuilt();
            if (m_Bar == null || m_Panel == null)
                return;
            UpdateBarPosition();
            EnsureTopOrnament();

            var canvasDisabled = m_Panel.TryGetComponent<Canvas>(out var canvas) && !canvas.enabled;
            if (canvasDisabled || SpatialWindowAnchor.IsStowed(m_Panel))
            {
                m_Alpha = 0f;
                SetChromeGroup(m_Group, 0f, false);
                SetChromeGroup(m_ResizeGroup, 0f, false);
                SetChromeGroup(m_DepthGroup, 0f, false);
                SetChromeGroup(m_TopOrnamentGroup, 0f, false);
                SetChromeGroup(m_CinemaGroup, 0f, false);
                return;
            }

            var isHeld = m_IsSettingsPanel
                ? WatchGrabController.IsHoldingSettingsPanel
                : WatchGrabController.IsHolding(m_Panel);
            var isResizing = WatchGrabController.IsResizingPanel(m_Panel);
            var isAdjustingDepth = WatchGrabController.IsAdjustingDepthPanel(m_Panel);

            if (m_FloatButton != null)
                m_FloatButton.Selected = SpatialWindowAnchor.IsFloating(m_Panel);
            var isCinemaPanel = CinemaModeController.IsCinemaPanel(m_Panel);
            if (m_CinemaButton != null)
                m_CinemaButton.Selected = isCinemaPanel;
            if (m_EmbeddedCinemaButton != null)
                m_EmbeddedCinemaButton.Selected = isCinemaPanel;
            if (m_CinemaCurve01 > 0.0005f)
                ApplyCurvatureInternal(m_CinemaCurve01, m_CinemaRadiusLocal);

            var moveHovered = m_MoveHover != null && m_MoveHover.Hovered;
            var resizeHovered = m_ResizeHover != null && m_ResizeHover.Hovered;
            var depthHovered = m_DepthHover != null && m_DepthHover.Hovered;
            var cinemaHovered = m_CinemaHover != null && m_CinemaHover.Hovered;
            var isGazed = moveHovered || resizeHovered || depthHovered || cinemaHovered || IsGazeInRevealZone(ray);
            if (isHeld || isResizing || isAdjustingDepth || isGazed)
                m_LastHoverTime = now;

            var t = 1f - Mathf.Exp(-dt * 14f);
            if (m_MovePillImage != null && m_MovePillRect != null)
            {
                var targetSize = isHeld ? k_PillHeldSize : (moveHovered ? k_PillHoverSize : k_PillRestSize);
                var targetColor = isHeld ? M3Theme.GlassAccent : (moveHovered ? Color.white : M3Theme.GlassRestingBar);
                m_MovePillRect.sizeDelta = Vector2.Lerp(m_MovePillRect.sizeDelta, targetSize, t);
                m_MovePillImage.color = Color.Lerp(m_MovePillImage.color, targetColor, t);
            }

            if (m_DepthPillImage != null && m_DepthPillRect != null)
            {
                var targetSize = isAdjustingDepth ? k_DepthPillHeldSize : (depthHovered ? k_DepthPillHoverSize : k_DepthPillRestSize);
                var targetColor = isAdjustingDepth ? M3Theme.GlassAccent : (depthHovered ? Color.white : M3Theme.GlassRestingBar);
                m_DepthPillRect.sizeDelta = Vector2.Lerp(m_DepthPillRect.sizeDelta, targetSize, t);
                m_DepthPillImage.color = Color.Lerp(m_DepthPillImage.color, targetColor, t);
            }

            if (m_ResizeArcImage != null)
            {
                var targetColor = isResizing ? M3Theme.GlassAccent : (resizeHovered ? Color.white : M3Theme.GlassRestingBar);
                m_ResizeArcImage.color = Color.Lerp(m_ResizeArcImage.color, targetColor, t);
                if (m_ResizeArcFx != null)
                {
                    var targetStroke = isResizing ? k_CornerStrokeActive : (resizeHovered ? k_CornerStrokeHover : k_CornerStrokeRest);
                    m_ResizeArcFx.RimStrength = Mathf.Lerp(m_ResizeArcFx.RimStrength, targetStroke, t);
                }
            }

            var targetAlpha = ComputeTargetChromeAlpha(isHeld, isResizing || isAdjustingDepth, isGazed, now - m_LastHoverTime);
            if (isCinemaPanel && CinemaModeController.ShouldSuppressCursor &&
                !isHeld && !isResizing && !isAdjustingDepth && !moveHovered && !resizeHovered && !depthHovered && !cinemaHovered)
            {
                targetAlpha = 0f;
            }
            var fadeSpeed = targetAlpha > m_Alpha ? k_FadeInSpeed : k_FadeOutSpeed;
            m_Alpha = Mathf.MoveTowards(m_Alpha, targetAlpha, dt * fadeSpeed);
            var active = m_Alpha > 0.15f;
            SetChromeGroup(m_Group, m_Alpha, active);
            SetChromeGroup(m_ResizeGroup, m_Alpha, active);
            SetChromeGroup(m_DepthGroup, m_Alpha, active);
            SetChromeGroup(m_TopOrnamentGroup, m_Alpha, active);
            SetChromeGroup(m_CinemaGroup, m_Alpha, active);
        }

        static void SetChromeGroup(CanvasGroup group, float alpha, bool interactive)
        {
            if (group == null)
                return;
            group.alpha = alpha;
            group.blocksRaycasts = interactive;
            group.interactable = interactive;
        }

        bool IsGazeInRevealZone(Ray ray)
        {
            if (s_CurrentGaze != null && s_CurrentGaze.Target != null && s_CurrentGaze.Target.transform.IsChildOf(m_Panel))
                return true;

            if (Vector3.Dot(ray.direction, m_Panel.forward) <= 0.05f)
                return false;
            var plane = new Plane(m_Panel.forward, m_Panel.position);
            if (!plane.Raycast(ray, out var dist) || dist <= 0.1f || dist > 10f)
                return false;

            if (s_CurrentGaze != null && s_CurrentGaze.Target != null &&
                !s_CurrentGaze.Target.transform.IsChildOf(m_Panel) &&
                s_CurrentGaze.TargetDistance < dist - 0.05f)
            {
                return false;
            }

            var local = (Vector2)m_Panel.InverseTransformPoint(ray.GetPoint(dist));
            var r = m_Panel.rect;
            var halfW = r.width * 0.5f;
            var halfH = r.height * 0.5f;

            var hasExternalCinema = m_CinemaPill != null && m_CinemaPill.gameObject.activeSelf;
            var extraTop = hasExternalCinema ? 72f : 28f;
            var topWidthHalf = m_TopOrnament != null && m_TopOrnament.gameObject.activeSelf
                ? m_TopOrnament.rect.width * 0.5f + extraTop
                : 42f;
            var reachX = Mathf.Max(halfW + k_DepthOffsetOut + k_DepthHitWidth * 0.5f + 14f,
                Mathf.Max(k_BarWidth * 0.5f + 22f, topWidthHalf));
            if (Mathf.Abs(local.x) > reachX)
                return false;

            var minY = -halfH - k_BarOffsetBelow - k_BarHeight * 0.5f - 22f;
            var topExtra = 48f;
            if (m_TopOrnament != null && m_TopOrnament.gameObject.activeSelf)
            {
                var ornamentTop = m_TopOrnament.anchoredPosition.y + m_TopOrnament.rect.height * 0.5f;
                topExtra = Mathf.Max(topExtra, (ornamentTop - halfH) + 22f);
            }
            var maxY = halfH + topExtra;

            return local.y >= minY && local.y <= maxY;
        }

        void OnCloseClicked()
        {
            if (CinemaModeController.IsCinemaPanel(m_Panel))
                CinemaModeController.Exit(immediate: true);
            if (WatchGrabController.IsResizingPanel(m_Panel) ||
                WatchGrabController.IsAdjustingDepthPanel(m_Panel) ||
                (m_IsSettingsPanel ? WatchGrabController.IsHoldingSettingsPanel : WatchGrabController.IsHolding(m_Panel)))
            {
                WatchGrabController.Release();
            }

            if (m_OnClose != null)
            {
                M3Fade.Hide(gameObject, m_OnClose);
                return;
            }

            m_ClosedByHandle = true;
            M3Fade.Hide(gameObject);
            Debug.Log($"[UI] Closed floating card {name}");
        }

        void OnMoveClicked()
        {
            if (s_CurrentHead == null)
                return;
            WatchGrabController.ToggleGrabPanel(m_Panel, s_CurrentHead, m_IsSettingsPanel);
        }

        void OnResizeClicked()
        {
            if (s_CurrentHead == null)
                return;
            WatchGrabController.ToggleResizePanel(m_Panel, s_CurrentHead,
                s_CurrentGaze != null ? s_CurrentGaze.PointerRay : (Ray?)null);
        }

        void OnDepthClicked()
        {
            if (s_CurrentHead == null)
                return;
            WatchGrabController.ToggleDepthPanel(m_Panel, s_CurrentHead,
                s_CurrentGaze != null ? s_CurrentGaze.PointerRay : (Ray?)null);
        }

        void OnFloatToggleClicked()
        {
            if (m_Panel == null || m_IsSettingsPanel)
                return;
            var isFloating = SpatialWindowAnchor.ToggleFloating(m_Panel, s_CurrentHead);
            if (m_FloatButton != null)
                m_FloatButton.Selected = isFloating;
        }

        void OnCinemaClicked()
        {
            if (m_Panel == null || m_IsSettingsPanel || !m_AllowCinemaMode)
                return;
            CinemaModeController.Toggle(m_Panel, s_CurrentHead);
            var selected = CinemaModeController.IsCinemaPanel(m_Panel);
            if (m_CinemaButton != null)
                m_CinemaButton.Selected = selected;
            if (m_EmbeddedCinemaButton != null)
                m_EmbeddedCinemaButton.Selected = selected;
        }
    }
}
