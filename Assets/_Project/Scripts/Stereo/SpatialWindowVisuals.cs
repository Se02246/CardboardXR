using System.Collections.Generic;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CardboardXR.Stereo
{
    // Applies zero-cost visionOS perceptual effects to every floating spatial window:
    //   1. Fake Blob Shadow: soft oval PNG on the fixed virtual floor whose size and darkness scale with Y height.
    //   2. Depth Dimming: subtle brightness tint multiplier when far away so foreground windows pop.
    //   3. Controlled Inverse Perspective Scaling: mild (up to ~25-35%) scale boost at distance so text stays legible.
    //   4. Gyro Glass Reflection: updates global _GlassGyroOffset for 2D UV reflection gliding on all glass panels.
    //   5. Modal Focus Recede & Veil: recedes windows 15 cm along Z with a gentle 22% desaturating veil during overlays.
    [DefaultExecutionOrder(-60)]
    public class SpatialWindowVisuals : MonoBehaviour
    {
        public const float k_DefaultFloorY = -1.6f;
        public const float k_PassthroughFloorY = -1.15f;
        public const float k_ShadowFloorLift = 0.004f;
        public const float k_AnchorFloorLift = 0.007f;
        public const float k_TetherTopGap = 0.012f;
        public const float k_MinTetherLength = 0.04f;
        public const float k_MaxShadowHeight = 3.0f;
        public const float k_ShadowCutoffHeight = 3.6f;
        public const float k_DimNearDistance = 1.50f;
        public const float k_DimFarDistance = 3.80f;
        public const float k_MinDepthBrightness = 0.76f;
        public const float k_MaxPerspectiveBoost = 0.35f;

        static readonly Color k_SilkColor = new(0.88f, 0.93f, 1.00f, 1f);
        static readonly int k_ColorId = Shader.PropertyToID("_Color");
        static readonly int k_GlassGyroOffsetId = Shader.PropertyToID("_GlassGyroOffset");
        static readonly int k_FocusDimId = Shader.PropertyToID("_FocusDim");

        static Transform s_ActiveHead;
        static Transform s_ActiveGrabbedPanel;
        static Transform s_CinemaPanel;
        static Mesh s_ShadowQuadMesh;
        static Mesh s_TetherQuadMesh;
        static Material s_BackdropGlassMat;
        static Material s_BackdropScreenMat;

        struct SwappedGraphic
        {
            public Graphic Graphic;
            public Material OriginalMaterial;
        }

        RectTransform m_Panel;
        Canvas m_Canvas;
        CanvasGroup m_Group;
        M3Canvas m_M3Canvas;

        GameObject m_ShadowObject;
        MeshRenderer m_ShadowRenderer;
        MaterialPropertyBlock m_ShadowBlock;
        GameObject m_TetherObject;
        MeshRenderer m_TetherRenderer;
        MaterialPropertyBlock m_TetherBlock;
        GameObject m_AnchorObject;
        MeshRenderer m_AnchorRenderer;
        MaterialPropertyBlock m_AnchorBlock;

        readonly List<CanvasRenderer> m_Renderers = new();
        readonly List<Graphic> m_Graphics = new();
        readonly List<SwappedGraphic> m_SwappedGraphics = new();
        readonly HashSet<CanvasRenderer> m_SwappedRenderers = new();
        float m_ReferenceDistance = M3Theme.k_PanelDistance;
        float m_AppliedBrightness = 1f;
        float m_AppliedFocusDim;
        bool m_HadFocusTint;
        float m_CurrentPerspectiveScale = 1f;
        Vector3 m_AppliedRecedeOffset;
        Vector3 m_LastPosAfterRecede;
        int m_LastChildCount = -1;
        float m_NextRendererRefresh;

        public float CurrentDepthBrightness => m_AppliedBrightness;
        public float CurrentPerspectiveScale => m_CurrentPerspectiveScale;
        public float CurrentRecedeMeters => m_AppliedRecedeOffset.magnitude;
        public float CurrentFocusDim => m_AppliedFocusDim;
        public GameObject ShadowObject => m_ShadowObject;
        public GameObject TetherObject => m_TetherObject;
        public GameObject AnchorObject => m_AnchorObject;
        public float CurrentShadowAlpha { get; private set; }
        public float CurrentTetherAlpha { get; private set; }
        public float CurrentTetherLength { get; private set; }

        public static void SetActiveHead(Transform head) => s_ActiveHead = head;
        public static void SetActiveGrabbedPanel(Transform panel) => s_ActiveGrabbedPanel = panel;
        public static void SetCinemaPanel(Transform panel) => s_CinemaPanel = panel;

        public static void ResetPerspectiveScale(Transform panel)
        {
            if (panel == null)
                return;
            if (panel.TryGetComponent<SpatialWindowVisuals>(out var visuals))
                visuals.m_CurrentPerspectiveScale = 1f;
            M3Fade.SetPerspectiveScale(panel.gameObject, 1f);
        }

        public static SpatialWindowVisuals Attach(RectTransform panel)
        {
            if (panel == null)
                return null;
            var visuals = panel.GetComponent<SpatialWindowVisuals>();
            if (visuals == null)
                visuals = panel.gameObject.AddComponent<SpatialWindowVisuals>();
            return visuals;
        }

        // Maps window vertical clearance above the fixed floor to oval shadow size (larger when high)
        // and opacity (darker when low, fading smoothly when lifted high).
        public static void EvaluateBlobShadow(float windowBottomY, float windowCenterY, float floorY,
            float windowWorldWidthMeters, out float widthMeters, out float depthMeters, out float alpha)
        {
            if (windowCenterY <= floorY + 0.02f || windowBottomY - floorY >= k_ShadowCutoffHeight)
            {
                widthMeters = 0f;
                depthMeters = 0f;
                alpha = 0f;
                return;
            }

            var height = Mathf.Max(0f, windowBottomY - floorY);
            var h01 = Mathf.Clamp01(height / k_MaxShadowHeight);
            var scaleBoost = Mathf.Lerp(0.86f, 1.95f, h01);
            widthMeters = Mathf.Clamp(Mathf.Max(0.28f, windowWorldWidthMeters) * scaleBoost, 0.38f, 4.6f);
            depthMeters = Mathf.Clamp(widthMeters * 0.44f + height * 0.16f, 0.24f, 2.5f);
            var fadeOut = 1f - Mathf.InverseLerp(k_MaxShadowHeight, k_ShadowCutoffHeight, height);
            alpha = Mathf.Lerp(0.78f, 0.14f, Mathf.Pow(h01, 0.78f)) * fadeOut;
        }

        // Maps window height above the virtual floor and viewer distance to the vertical silk thread
        // ("filo di seta") length, thickness, luminosity, and ground-anchor ring size.
        public static void EvaluateSilkTether(float windowBottomY, float floorY, float distanceMeters, bool isGrabbed,
            out float lengthMeters, out float widthMeters, out float tetherAlpha, out float anchorSizeMeters, out float anchorAlpha)
        {
            var rawLen = (windowBottomY - k_TetherTopGap) - (floorY + k_ShadowFloorLift);
            if (rawLen <= k_MinTetherLength || rawLen >= k_ShadowCutoffHeight)
            {
                lengthMeters = 0f;
                widthMeters = 0f;
                tetherAlpha = 0f;
                anchorSizeMeters = 0f;
                anchorAlpha = 0f;
                return;
            }

            lengthMeters = rawLen;
            var d = Mathf.Max(0.6f, distanceMeters);
            widthMeters = Mathf.Clamp(0.008f + d * 0.0045f, 0.009f, 0.024f);
            var shortFade = Mathf.Clamp01((rawLen - k_MinTetherLength) / 0.14f);
            var highFade = 1f - Mathf.InverseLerp(k_MaxShadowHeight, k_ShadowCutoffHeight, rawLen);
            var h01 = Mathf.Clamp01(rawLen / k_MaxShadowHeight);
            tetherAlpha = (isGrabbed ? 0.68f : 0.46f) * shortFade * highFade;
            anchorSizeMeters = Mathf.Lerp(0.11f, 0.20f, h01);
            anchorAlpha = (isGrabbed ? 0.66f : 0.42f) * Mathf.Lerp(1.0f, 0.55f, h01) * shortFade * highFade;
        }

        public static float ResolveFloorY(bool virtualEnvironmentVisible, bool hasDetectedFloor, float virtualFloorHeight) =>
            virtualEnvironmentVisible || hasDetectedFloor ? virtualFloorHeight : k_PassthroughFloorY;

        // Subtle contrast/brightness reduction on distant windows (1.0 near -> ~0.85 at mid-far -> 0.76 far).
        public static float ComputeDepthBrightness(float distanceMeters)
        {
            if (distanceMeters <= k_DimNearDistance)
                return 1f;
            var t = Mathf.Clamp01((distanceMeters - k_DimNearDistance) / (k_DimFarDistance - k_DimNearDistance));
            var smooth = t * t * (3f - 2f * t);
            return Mathf.Lerp(1f, k_MinDepthBrightness, smooth);
        }

        // Soft inverse-perspective scale curve: keeps text crisp when pushed far (~+22% at 2x reference distance)
        // while preserving stereo depth perception.
        public static float ComputePerspectiveScale(float distanceMeters, float referenceDistanceMeters = M3Theme.k_PanelDistance)
        {
            var refDist = Mathf.Max(0.6f, referenceDistanceMeters);
            if (distanceMeters <= refDist)
                return 1f;
            var t = (distanceMeters - refDist) / refDist;
            return 1f + k_MaxPerspectiveBoost * (1f - Mathf.Exp(-t * 1.25f));
        }

        // Converts 3D head orientation into seamless periodic 2D UV offsets for the diagonal glass glint.
        public static Vector2 ComputeGyroReflectionOffset(Quaternion headRotation)
        {
            var fwd = headRotation * Vector3.forward;
            var right = headRotation * Vector3.right;
            var yawTurns = Mathf.Atan2(fwd.x, fwd.z) / Mathf.PI;
            var pitchNorm = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) / (Mathf.PI * 0.5f);
            var rollShift = right.y * 0.18f;
            return new Vector2(yawTurns + rollShift, pitchNorm * 0.65f);
        }

        public static void UpdateGlassGyroOffset(Quaternion headRotation)
        {
            M3Assets.SetWindowReflectionsEnabled(SettingsPanelHub.WindowReflectionsEnabled);
            M3Assets.EnsureGlobalGlassReflection();
            var offset = ComputeGyroReflectionOffset(headRotation);
            Shader.SetGlobalVector(k_GlassGyroOffsetId, new Vector4(offset.x, offset.y, 0f, 0f));
        }

        void Awake()
        {
            M3Assets.SetWindowReflectionsEnabled(SettingsPanelHub.WindowReflectionsEnabled);
            m_Panel = transform as RectTransform;
            m_Canvas = GetComponent<Canvas>();
            m_Group = GetComponent<CanvasGroup>();
            m_M3Canvas = GetComponent<M3Canvas>();
            if (m_M3Canvas != null && m_M3Canvas.Distance > 0.1f)
                m_ReferenceDistance = m_M3Canvas.Distance;
        }

        void LateUpdate()
        {
            var placer = AnchorPlacer.Instance;
            var fusion = placer != null ? placer.Fusion : null;
            var head = s_ActiveHead != null
                ? s_ActiveHead
                : (fusion != null ? fusion.transform : null);
            var floorY = ResolveFloorY(
                !VirtualEnvironment.IsHidden,
                fusion != null && fusion.HasDetectedFloor,
                fusion != null ? fusion.VirtualFloorHeight : k_DefaultFloorY);
            UpdateVisuals(head, floorY, Time.unscaledDeltaTime);
        }

        public void UpdateVisuals(Transform head, float floorY, float dt)
        {
            if (m_Panel == null)
                m_Panel = transform as RectTransform;
            if (m_Canvas == null)
                m_Canvas = GetComponent<Canvas>();
            if (m_Group == null)
                m_Group = GetComponent<CanvasGroup>();
            if (m_M3Canvas == null)
                m_M3Canvas = GetComponent<M3Canvas>();
            if (m_M3Canvas != null && m_M3Canvas.Distance > 0.1f)
                m_ReferenceDistance = m_M3Canvas.Distance;

            var visible = gameObject.activeInHierarchy &&
                          (m_Canvas == null || m_Canvas.enabled) &&
                          !SpatialWindowAnchor.IsStowed(transform) &&
                          (m_Group == null || m_Group.alpha > 0.01f);

            if (!visible)
            {
                ClearRecedeAndBackdrop();
                HideShadow();
                return;
            }

            // Recover un-receded base position if no external controller moved the window this frame.
            if (m_AppliedRecedeOffset.sqrMagnitude > 1e-10f)
            {
                if ((transform.position - m_LastPosAfterRecede).sqrMagnitude < 1e-6f)
                    transform.position -= m_AppliedRecedeOffset;
                m_AppliedRecedeOffset = Vector3.zero;
            }

            var isOverlayLayer = gameObject.layer == StereoRig.FocusOverlayLayer ||
                                 gameObject.layer == StereoRig.FullscreenOverlayLayer;
            var isCinemaPanel = s_CinemaPanel != null && ReferenceEquals(transform, s_CinemaPanel);
            var focusDim = isOverlayLayer ? 0f : SpatialFocusBackdrop.Amount;
            var baseBrightness = 1f;
            var recedeMeters = 0f;

            if (isCinemaPanel)
            {
                // Cinema mode manages world scale explicitly via CinemaModeController; keep perspective multiplier neutral.
                m_CurrentPerspectiveScale = 1f;
                M3Fade.SetPerspectiveScale(gameObject, 1f);
                baseBrightness = 1f;
            }
            else if (head != null)
            {
                var dist = Vector3.Distance(head.position, transform.position);
                var targetScale = ComputePerspectiveScale(dist, m_ReferenceDistance);
                m_CurrentPerspectiveScale = dt > 0f
                    ? Mathf.Lerp(m_CurrentPerspectiveScale, targetScale, 1f - Mathf.Exp(-dt * 12f))
                    : targetScale;
                M3Fade.SetPerspectiveScale(gameObject, m_CurrentPerspectiveScale);

                baseBrightness = ComputeDepthBrightness(dist);
            }

            SpatialFocusBackdrop.EvaluateWindowDim(focusDim, baseBrightness, out var targetTextBrightness, out _, out recedeMeters);
            if (head != null && recedeMeters > 1e-4f)
            {
                var away = transform.position - head.position;
                away = away.sqrMagnitude > 1e-6f ? away.normalized : transform.forward;
                m_AppliedRecedeOffset = away * recedeMeters;
                transform.position += m_AppliedRecedeOffset;
            }
            m_LastPosAfterRecede = transform.position;

            var nextFocus = dt > 0f
                ? Mathf.Lerp(m_AppliedFocusDim, focusDim, 1f - Mathf.Exp(-dt * 14f))
                : focusDim;
            SyncBackdropMaterials(nextFocus);

            var nextDepthBrightness = dt > 0f
                ? Mathf.Lerp(m_AppliedBrightness, baseBrightness, 1f - Mathf.Exp(-dt * 12f))
                : baseBrightness;
            ApplyDepthBrightness(nextDepthBrightness, nextFocus, dt <= 0f);

            if (isOverlayLayer || isCinemaPanel)
                HideShadow();
            else
                UpdateBlobShadow(head, floorY, nextFocus);
        }

        void ClearRecedeAndBackdrop()
        {
            if (m_AppliedRecedeOffset.sqrMagnitude > 1e-10f)
            {
                if ((transform.position - m_LastPosAfterRecede).sqrMagnitude < 1e-6f)
                    transform.position -= m_AppliedRecedeOffset;
                m_AppliedRecedeOffset = Vector3.zero;
            }
            RestoreBackdropMaterials();
            m_AppliedFocusDim = 0f;
        }

        void SyncBackdropMaterials(float focusDim)
        {
            m_AppliedFocusDim = focusDim;
            if (focusDim <= 0.002f)
            {
                RestoreBackdropMaterials();
                return;
            }

            EnsureBackdropMaterials();
            if (s_BackdropGlassMat != null)
                s_BackdropGlassMat.SetFloat(k_FocusDimId, focusDim);
            if (s_BackdropScreenMat != null)
                s_BackdropScreenMat.SetFloat(k_FocusDimId, focusDim);

            if (m_SwappedGraphics.Count > 0 && !NeedsRendererRefresh(false))
                return;

            var glassBase = M3Assets.GetGlassMaterial();
            var screenBase = M3Assets.GetRoundedScreenMaterial();
            GetComponentsInChildren(true, m_Graphics);
            for (var i = 0; i < m_Graphics.Count; i++)
            {
                var g = m_Graphics[i];
                if (g == null)
                    continue;
                var curMat = g.material;
                if (curMat == s_BackdropGlassMat || curMat == s_BackdropScreenMat)
                    continue;

                Material targetMat = null;
                if (s_BackdropGlassMat != null && (curMat == glassBase ||
                    (curMat != null && curMat.shader != null && curMat.shader.name == M3Assets.k_VisionGlassShader)))
                {
                    targetMat = s_BackdropGlassMat;
                }
                else if (s_BackdropScreenMat != null && (curMat == screenBase ||
                    (curMat != null && curMat.shader != null && curMat.shader.name == M3Assets.k_RoundedScreenShader)))
                {
                    targetMat = s_BackdropScreenMat;
                }

                if (targetMat == null)
                    continue;

                m_SwappedGraphics.Add(new SwappedGraphic { Graphic = g, OriginalMaterial = curMat });
                if (g.canvasRenderer != null)
                    m_SwappedRenderers.Add(g.canvasRenderer);
                g.material = targetMat;
            }
        }

        void RestoreBackdropMaterials()
        {
            if (m_SwappedGraphics.Count == 0)
                return;
            for (var i = 0; i < m_SwappedGraphics.Count; i++)
            {
                var entry = m_SwappedGraphics[i];
                if (entry.Graphic != null)
                    entry.Graphic.material = entry.OriginalMaterial;
            }
            m_SwappedGraphics.Clear();
            m_SwappedRenderers.Clear();
        }

        static void EnsureBackdropMaterials()
        {
            if (s_BackdropGlassMat == null)
            {
                var baseGlass = M3Assets.GetGlassMaterial();
                if (baseGlass != null)
                {
                    s_BackdropGlassMat = new Material(baseGlass)
                    {
                        name = "Vision Glass (Backdrop Dim)",
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                }
            }
            if (s_BackdropScreenMat == null)
            {
                var baseScreen = M3Assets.GetRoundedScreenMaterial();
                if (baseScreen != null)
                {
                    s_BackdropScreenMat = new Material(baseScreen)
                    {
                        name = "Rounded Screen (Backdrop Dim)",
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                }
            }
        }

        bool NeedsRendererRefresh(bool force) =>
            force ||
            m_Renderers.Count == 0 ||
            m_LastChildCount != transform.childCount ||
            Time.unscaledTime >= m_NextRendererRefresh;

        void ApplyDepthBrightness(float depthBrightness, float focusDim, bool force)
        {
            var needRefresh = NeedsRendererRefresh(force);
            if (needRefresh)
            {
                m_LastChildCount = transform.childCount;
                m_NextRendererRefresh = Time.unscaledTime + 0.4f;
                GetComponentsInChildren(true, m_Renderers);
            }

            var hasFocusTint = focusDim > 0.002f;
            if (!needRefresh && Mathf.Abs(depthBrightness - m_AppliedBrightness) <= 0.004f && !hasFocusTint && !m_HadFocusTint)
                return;

            m_HadFocusTint = hasFocusTint;
            m_AppliedBrightness = depthBrightness;
            SpatialFocusBackdrop.EvaluateWindowDim(focusDim, depthBrightness, out var dimBrightness, out var desat, out _);
            var normalTint = new Color(depthBrightness, depthBrightness, depthBrightness, 1f);
            var textTint = focusDim > 0.002f
                ? Color.Lerp(new Color(dimBrightness, dimBrightness, dimBrightness, 1f),
                    new Color(dimBrightness * 0.85f, dimBrightness * 0.85f, dimBrightness * 0.88f, 1f), desat * 0.25f)
                : normalTint;

            for (var i = 0; i < m_Renderers.Count; i++)
            {
                var r = m_Renderers[i];
                if (r != null)
                    r.SetColor(m_SwappedRenderers.Contains(r) ? normalTint : textTint);
            }
        }

        void UpdateBlobShadow(Transform head, float floorY, float focusDim)
        {
            if (m_Panel == null)
            {
                HideShadow();
                return;
            }

            var rectSize = m_Panel.rect.size;
            if (rectSize.x <= 0.01f || rectSize.y <= 0.01f)
                rectSize = m_Panel.sizeDelta;
            var lossy = transform.lossyScale;
            var worldW = Mathf.Abs(rectSize.x * lossy.x);
            var worldHalfH = Mathf.Abs(rectSize.y * 0.5f * lossy.y);
            var bottomCenter = transform.position - transform.up * worldHalfH;
            var centerY = transform.position.y;
            var bottomY = bottomCenter.y;
            var groupAlpha = m_Group != null ? m_Group.alpha : 1f;

            EvaluateBlobShadow(bottomY, centerY, floorY, worldW, out var widthMeters, out var depthMeters, out var alpha);
            alpha *= groupAlpha;

            if (alpha <= 0.004f)
            {
                HideShadow();
                return;
            }

            EnsureShadowObject();
            if (m_ShadowRenderer == null)
                return;

            m_ShadowRenderer.enabled = true;
            var flat = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            var yawRot = flat.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(flat.normalized, Vector3.up) : Quaternion.identity;
            m_ShadowObject.transform.SetPositionAndRotation(
                new Vector3(bottomCenter.x, floorY + k_ShadowFloorLift, bottomCenter.z),
                yawRot);
            m_ShadowObject.transform.localScale = new Vector3(widthMeters, 1f, depthMeters);

            m_ShadowBlock ??= new MaterialPropertyBlock();
            m_ShadowBlock.SetColor(k_ColorId, new Color(0f, 0f, 0f, alpha));
            m_ShadowRenderer.SetPropertyBlock(m_ShadowBlock);
            CurrentShadowAlpha = alpha;

            var dist = head != null ? Vector3.Distance(head.position, transform.position) : m_ReferenceDistance;
            var isGrabbed = ReferenceEquals(s_ActiveGrabbedPanel, transform);
            var focusFade = 1f - Mathf.Clamp01(focusDim) * 0.35f;
            EvaluateSilkTether(bottomY, floorY, dist, isGrabbed,
                out var tetherLen, out var tetherW, out var tetherA, out var anchorSize, out var anchorA);
            tetherA *= groupAlpha * focusFade;
            anchorA *= groupAlpha * focusFade;

            if (tetherA <= 0.004f || tetherLen <= k_MinTetherLength)
            {
                HideTetherOnly();
                return;
            }

            EnsureTetherObjects();
            if (m_TetherRenderer != null)
            {
                m_TetherRenderer.enabled = true;
                var toHead = head != null
                    ? new Vector3(head.position.x - bottomCenter.x, 0f, head.position.z - bottomCenter.z)
                    : -Vector3.forward;
                if (toHead.sqrMagnitude < 1e-5f)
                    toHead = -Vector3.forward;
                var billboardRot = Quaternion.LookRotation(-toHead.normalized, Vector3.up);
                m_TetherObject.transform.SetPositionAndRotation(
                    new Vector3(bottomCenter.x, floorY + k_ShadowFloorLift, bottomCenter.z),
                    billboardRot);
                m_TetherObject.transform.localScale = new Vector3(tetherW, tetherLen, 1f);

                m_TetherBlock ??= new MaterialPropertyBlock();
                var silkCol = k_SilkColor;
                silkCol.a = tetherA;
                m_TetherBlock.SetColor(k_ColorId, silkCol);
                m_TetherRenderer.SetPropertyBlock(m_TetherBlock);
            }

            if (m_AnchorRenderer != null)
            {
                m_AnchorRenderer.enabled = anchorA > 0.004f;
                if (m_AnchorRenderer.enabled)
                {
                    m_AnchorObject.transform.SetPositionAndRotation(
                        new Vector3(bottomCenter.x, floorY + k_AnchorFloorLift, bottomCenter.z),
                        Quaternion.identity);
                    m_AnchorObject.transform.localScale = new Vector3(anchorSize, 1f, anchorSize);

                    m_AnchorBlock ??= new MaterialPropertyBlock();
                    var anchorCol = k_SilkColor;
                    anchorCol.a = anchorA;
                    m_AnchorBlock.SetColor(k_ColorId, anchorCol);
                    m_AnchorRenderer.SetPropertyBlock(m_AnchorBlock);
                }
            }

            CurrentTetherAlpha = tetherA;
            CurrentTetherLength = tetherLen;
        }

        void EnsureShadowObject()
        {
            if (m_ShadowObject != null)
                return;

            EnsureShadowQuadMesh();
            m_ShadowObject = new GameObject($"Window Blob Shadow ({name})");
            m_ShadowObject.hideFlags = HideFlags.DontSave;
            MoveToWindowScene(m_ShadowObject);
            var filter = m_ShadowObject.AddComponent<MeshFilter>();
            filter.sharedMesh = s_ShadowQuadMesh;
            m_ShadowRenderer = m_ShadowObject.AddComponent<MeshRenderer>();
            m_ShadowRenderer.sharedMaterial = M3Assets.GetBlobShadowMaterial();
            m_ShadowRenderer.shadowCastingMode = ShadowCastingMode.Off;
            m_ShadowRenderer.receiveShadows = false;
            m_ShadowBlock = new MaterialPropertyBlock();
        }

        void EnsureTetherObjects()
        {
            if (m_TetherObject == null)
            {
                EnsureTetherQuadMesh();
                m_TetherObject = new GameObject($"Window Silk Tether ({name})");
                m_TetherObject.hideFlags = HideFlags.DontSave;
                MoveToWindowScene(m_TetherObject);
                var filter = m_TetherObject.AddComponent<MeshFilter>();
                filter.sharedMesh = s_TetherQuadMesh;
                m_TetherRenderer = m_TetherObject.AddComponent<MeshRenderer>();
                m_TetherRenderer.sharedMaterial = M3Assets.GetSilkTetherMaterial();
                m_TetherRenderer.shadowCastingMode = ShadowCastingMode.Off;
                m_TetherRenderer.receiveShadows = false;
                m_TetherBlock = new MaterialPropertyBlock();
            }

            if (m_AnchorObject == null)
            {
                EnsureShadowQuadMesh();
                m_AnchorObject = new GameObject($"Window Tether Anchor ({name})");
                m_AnchorObject.hideFlags = HideFlags.DontSave;
                MoveToWindowScene(m_AnchorObject);
                var filter = m_AnchorObject.AddComponent<MeshFilter>();
                filter.sharedMesh = s_ShadowQuadMesh;
                m_AnchorRenderer = m_AnchorObject.AddComponent<MeshRenderer>();
                m_AnchorRenderer.sharedMaterial = M3Assets.GetTetherAnchorMaterial();
                m_AnchorRenderer.shadowCastingMode = ShadowCastingMode.Off;
                m_AnchorRenderer.receiveShadows = false;
                m_AnchorBlock = new MaterialPropertyBlock();
            }
        }

        void MoveToWindowScene(GameObject go)
        {
            if (go != null && go.transform.parent == null &&
                gameObject.scene.IsValid() && gameObject.scene.isLoaded &&
                go.scene != gameObject.scene)
            {
                SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            }
        }

        void HideTetherOnly()
        {
            if (m_TetherRenderer != null)
                m_TetherRenderer.enabled = false;
            if (m_AnchorRenderer != null)
                m_AnchorRenderer.enabled = false;
            CurrentTetherAlpha = 0f;
            CurrentTetherLength = 0f;
        }

        void HideShadow()
        {
            if (m_ShadowRenderer != null)
                m_ShadowRenderer.enabled = false;
            CurrentShadowAlpha = 0f;
            HideTetherOnly();
        }

        static void EnsureShadowQuadMesh()
        {
            if (s_ShadowQuadMesh != null)
                return;
            s_ShadowQuadMesh = new Mesh
            {
                name = "Window Blob Shadow Quad",
                hideFlags = HideFlags.DontSave,
            };
            s_ShadowQuadMesh.SetVertices(new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f,  0.5f),
                new Vector3( 0.5f, 0f,  0.5f),
                new Vector3( 0.5f, 0f, -0.5f),
            });
            s_ShadowQuadMesh.SetNormals(new[]
            {
                Vector3.up, Vector3.up, Vector3.up, Vector3.up,
            });
            s_ShadowQuadMesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
            });
            s_ShadowQuadMesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            s_ShadowQuadMesh.bounds = new Bounds(Vector3.zero, new Vector3(1.1f, 0.1f, 1.1f));
        }

        static void EnsureTetherQuadMesh()
        {
            if (s_TetherQuadMesh != null)
                return;
            s_TetherQuadMesh = new Mesh
            {
                name = "Window Silk Tether Quad",
                hideFlags = HideFlags.DontSave,
            };
            s_TetherQuadMesh.SetVertices(new[]
            {
                new Vector3(-0.5f, 0f, 0f),
                new Vector3(-0.5f, 1f, 0f),
                new Vector3( 0.5f, 1f, 0f),
                new Vector3( 0.5f, 0f, 0f),
            });
            s_TetherQuadMesh.SetNormals(new[]
            {
                -Vector3.forward, -Vector3.forward, -Vector3.forward, -Vector3.forward,
            });
            s_TetherQuadMesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
            });
            s_TetherQuadMesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            s_TetherQuadMesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(1.1f, 1.1f, 0.1f));
        }

        void OnDisable()
        {
            ClearRecedeAndBackdrop();
            HideShadow();
            if (Mathf.Abs(m_AppliedBrightness - 1f) > 0.001f)
            {
                m_AppliedBrightness = 1f;
                for (var i = 0; i < m_Renderers.Count; i++)
                {
                    var r = m_Renderers[i];
                    if (r != null)
                        r.SetColor(Color.white);
                }
            }
        }

        void OnDestroy()
        {
            ClearRecedeAndBackdrop();
            DestroyAuxiliaryObject(ref m_ShadowObject, ref m_ShadowRenderer);
            DestroyAuxiliaryObject(ref m_TetherObject, ref m_TetherRenderer);
            DestroyAuxiliaryObject(ref m_AnchorObject, ref m_AnchorRenderer);
        }

        static void DestroyAuxiliaryObject(ref GameObject obj, ref MeshRenderer renderer)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
            obj = null;
            renderer = null;
        }
    }
}
