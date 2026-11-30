using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CardboardXR.Interaction
{
    // Makes a world-space canvas's UI respond to the GazePointer. Use this instead of a
    // GraphicRaycaster: that would let screen taps hit world-space UI at the tapped spot. It also
    // registers in edit mode, so gaze raycasts work in EditMode tests.
    // Includes a 150% elliptical Snap-to-Target attraction halo around interactive buttons so users
    // don't need millimeter head-aim precision.
    [ExecuteAlways]
    [RequireComponent(typeof(Canvas))]
    public class GazeCanvas : MonoBehaviour
    {
        // Graphics this close along the ray count as one plane and are ordered by drawing order.
        const float k_SamePlaneDistance = 0.001f;
        public const float k_SnapScale = 1.5f;
        const float k_MaxSnapButtonMinorAxisDp = 220f;

        static readonly List<GazeCanvas> s_Active = new();
        static readonly List<CanvasGroup> s_Groups = new();

        Canvas m_Canvas;

        public static IReadOnlyList<GazeCanvas> Active => s_Active;

        // Layer bitmask of canvases allowed to receive gaze raycasts (~0 = all layers;
        // restricted to FullscreenOverlayLayer during fullscreen SBS phone-app mode).
        public static int AllowedLayerMask { get; set; } = ~0;

        void OnEnable()
        {
            m_Canvas = GetComponent<Canvas>();
            s_Active.Add(this);
        }

        void OnDisable() => s_Active.Remove(this);

        // Evaluates whether a local point falls inside the 150% attraction ellipse of a button rect.
        public static bool TryEvaluateMagneticSnap(Rect buttonRect, Vector2 localPoint, float snapScale, out float edgeDistance)
        {
            var halfW = Mathf.Max(1f, buttonRect.width * 0.5f);
            var halfH = Mathf.Max(1f, buttonRect.height * 0.5f);
            var scale = Mathf.Max(1f, snapScale);
            var delta = localPoint - buttonRect.center;
            var nx = delta.x / (halfW * scale);
            var ny = delta.y / (halfH * scale);
            if (nx * nx + ny * ny > 1f)
            {
                edgeDistance = float.MaxValue;
                return false;
            }
            var cx = Mathf.Clamp(localPoint.x, buttonRect.xMin, buttonRect.xMax);
            var cy = Mathf.Clamp(localPoint.y, buttonRect.yMin, buttonRect.yMax);
            edgeDistance = Vector2.Distance(localPoint, new Vector2(cx, cy));
            return true;
        }

        // The topmost raycast target the ray hits within maxDistance, following GraphicRaycaster's
        // rules, with 150% magnetic button snap when the exact hit misses all interactive controls.
        public bool Raycast(Ray ray, float maxDistance, out Graphic hit, out float hitDistance) =>
            Raycast(ray, maxDistance, out hit, out hitDistance, out _);

        public bool Raycast(Ray ray, float maxDistance, out Graphic hit, out float hitDistance, out Vector3? snapWorldPoint)
        {
            hit = null;
            hitDistance = maxDistance;
            snapWorldPoint = null;
            if (m_Canvas == null || !m_Canvas.isActiveAndEnabled)
                return false;
            if ((AllowedLayerMask & (1 << gameObject.layer)) == 0)
                return false;
            var graphics = GraphicRegistry.GetRaycastableGraphicsForCanvas(m_Canvas);
            for (var i = 0; i < graphics.Count; i++)
            {
                var graphic = graphics[i];
                if (!graphic.raycastTarget || !graphic.isActiveAndEnabled || graphic.canvasRenderer.cull)
                    continue;

                var rect = graphic.rectTransform;
                if (Vector3.Dot(ray.direction, rect.forward) <= 0f)
                    continue;
                if (!new Plane(rect.forward, rect.position).Raycast(ray, out var distance) || distance > maxDistance)
                    continue;
                if (!rect.rect.Contains(rect.InverseTransformPoint(ray.GetPoint(distance))) || !BlocksRaycasts(rect))
                    continue;

                if (hit != null)
                {
                    var samePlane = Mathf.Abs(distance - hitDistance) <= k_SamePlaneDistance;
                    if (samePlane ? !IsDrawnAfter(rect, hit.rectTransform) : distance > hitDistance)
                        continue;
                }

                hit = graphic;
                hitDistance = distance;
            }

            if (hit != null && IsInteractiveGraphic(hit))
                return true;

            // Magnetic Snap-to-Target: attract near-misses within 150% of any nearby interactive button.
            var maxSnapDist = hit != null ? hitDistance + 0.02f : maxDistance;
            Graphic snapHit = null;
            var snapHitDist = maxDistance;
            var bestEdgeDist = float.MaxValue;
            Vector3 snapCenterWorld = default;

            for (var i = 0; i < graphics.Count; i++)
            {
                var graphic = graphics[i];
                if (!IsMagneticButton(graphic))
                    continue;

                var rect = graphic.rectTransform;
                if (Vector3.Dot(ray.direction, rect.forward) <= 0f)
                    continue;
                if (!new Plane(rect.forward, rect.position).Raycast(ray, out var distance) || distance > maxSnapDist)
                    continue;
                if (!BlocksRaycasts(rect))
                    continue;

                var localPt = (Vector2)rect.InverseTransformPoint(ray.GetPoint(distance));
                if (!TryEvaluateMagneticSnap(rect.rect, localPt, k_SnapScale, out var edgeDist))
                    continue;

                var better = edgeDist < bestEdgeDist - 0.1f ||
                             (Mathf.Abs(edgeDist - bestEdgeDist) <= 0.1f && snapHit != null &&
                              (Mathf.Abs(distance - snapHitDist) <= k_SamePlaneDistance
                                  ? IsDrawnAfter(rect, snapHit.rectTransform)
                                  : distance < snapHitDist));
                if (snapHit == null || better)
                {
                    snapHit = graphic;
                    snapHitDist = distance;
                    bestEdgeDist = edgeDist;
                    snapCenterWorld = rect.TransformPoint(rect.rect.center);
                }
            }

            if (snapHit != null)
            {
                hit = snapHit;
                hitDistance = snapHitDist;
                snapWorldPoint = snapCenterWorld;
                return true;
            }

            return hit != null;
        }

        static bool IsInteractiveGraphic(Graphic graphic)
        {
            if (graphic == null)
                return false;
            var selectable = graphic.GetComponentInParent<Selectable>();
            if (selectable != null)
                return selectable.IsInteractable();
            return ExecuteEvents.GetEventHandler<IPointerClickHandler>(graphic.gameObject) != null;
        }

        static bool IsMagneticButton(Graphic graphic)
        {
            if (graphic == null || !graphic.raycastTarget || !graphic.isActiveAndEnabled || graphic.canvasRenderer.cull)
                return false;
            var selectable = graphic.GetComponentInParent<Selectable>();
            if (selectable == null || !selectable.IsInteractable())
                return false;
            var r = graphic.rectTransform.rect;
            var minor = Mathf.Min(Mathf.Abs(r.width), Mathf.Abs(r.height));
            return minor > 1f && minor <= k_MaxSnapButtonMinorAxisDp;
        }

        static bool BlocksRaycasts(Transform transform)
        {
            for (var t = transform; t != null; t = t.parent)
            {
                t.GetComponents(s_Groups);
                foreach (var group in s_Groups)
                {
                    if (!group.enabled)
                        continue;
                    if (!group.blocksRaycasts)
                        return false;
                    if (group.ignoreParentGroups)
                        return true;
                }
            }
            return true;
        }

        // UI draws in hierarchy order, so later siblings and children cover what came before.
        static bool IsDrawnAfter(Transform a, Transform b)
        {
            if (a.IsChildOf(b))
                return true;
            if (b.IsChildOf(a))
                return false;
            return BranchUnderSharedAncestor(a, b).GetSiblingIndex() > BranchUnderSharedAncestor(b, a).GetSiblingIndex();
        }

        // The ancestor of t (or t itself) whose parent also contains other.
        static Transform BranchUnderSharedAncestor(Transform t, Transform other)
        {
            while (t.parent != null && !other.IsChildOf(t.parent))
                t = t.parent;
            return t;
        }
    }
}
