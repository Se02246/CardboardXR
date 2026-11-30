using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.UI
{
    // Subdivides flat UI quads horizontally and bends vertices along a concave cylindrical arc
    // toward the viewer (-Z in canvas local space) for immersive IMAX-style Cinema Mode screens.
    [ExecuteAlways]
    [RequireComponent(typeof(Graphic))]
    [DisallowMultipleComponent]
    public class CurvedScreenMeshEffect : BaseMeshEffect
    {
        const int k_MinSegments = 4;
        const int k_MaxSegments = 48;

        [SerializeField, Range(0f, 1f)] float m_CurvatureAmount;
        [SerializeField] float m_RadiusLocal = 2400f;
        [SerializeField] int m_HorizontalSegments = 24;
        [SerializeField] RectTransform m_ReferencePanel;

        static readonly List<UIVertex> s_WorkVerts = new();
        static readonly List<int> s_WorkIndices = new();

        public float CurvatureAmount
        {
            get => m_CurvatureAmount;
            set
            {
                var clamped = Mathf.Clamp01(value);
                if (Mathf.Approximately(m_CurvatureAmount, clamped))
                    return;
                m_CurvatureAmount = clamped;
                if (graphic != null)
                    graphic.SetVerticesDirty();
            }
        }

        public float RadiusLocal
        {
            get => m_RadiusLocal;
            set
            {
                var next = Mathf.Max(50f, value);
                if (Mathf.Approximately(m_RadiusLocal, next))
                    return;
                m_RadiusLocal = next;
                if (graphic != null)
                    graphic.SetVerticesDirty();
            }
        }

        public int HorizontalSegments
        {
            get => m_HorizontalSegments;
            set
            {
                var next = Mathf.Clamp(value, k_MinSegments, k_MaxSegments);
                if (m_HorizontalSegments == next)
                    return;
                m_HorizontalSegments = next;
                if (graphic != null)
                    graphic.SetVerticesDirty();
            }
        }

        public RectTransform ReferencePanel
        {
            get => m_ReferencePanel;
            set
            {
                if (ReferenceEquals(m_ReferencePanel, value))
                    return;
                m_ReferencePanel = value;
                if (graphic != null)
                    graphic.SetVerticesDirty();
            }
        }

        public static float ComputeCurvedZ(float xLocal, float radiusLocal, float curvatureAmount)
        {
            var c = Mathf.Clamp01(curvatureAmount);
            if (c <= 0.0001f)
                return 0f;
            var r = Mathf.Max(Mathf.Abs(xLocal) * 1.05f, Mathf.Max(1f, radiusLocal));
            var root = Mathf.Sqrt(Mathf.Max(0f, r * r - xLocal * xLocal));
            // Concave toward viewer: canvas +Z points away from user, so negative Z wraps edges forward.
            return (-r + root) * c;
        }

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || m_CurvatureAmount <= 0.0005f || vh == null || vh.currentVertCount == 0 || graphic == null)
                return;

            var useRef = m_ReferencePanel != null && !ReferenceEquals(m_ReferencePanel, graphic.rectTransform);
            var toPanel = useRef
                ? m_ReferencePanel.worldToLocalMatrix * graphic.rectTransform.localToWorldMatrix
                : Matrix4x4.identity;
            var fromPanel = useRef ? toPanel.inverse : Matrix4x4.identity;

            Vector3 BendPosition(Vector3 pos)
            {
                var p = useRef ? toPanel.MultiplyPoint3x4(pos) : pos;
                p.z += ComputeCurvedZ(p.x, m_RadiusLocal, m_CurvatureAmount);
                return useRef ? fromPanel.MultiplyPoint3x4(p) : p;
            }

            // Standard UI Quad (Image / RawImage / M3.RoundedScreen): subdivide horizontally for smooth curve.
            if (vh.currentVertCount == 4 && vh.currentIndexCount == 6)
            {
                var v0 = default(UIVertex);
                var v1 = default(UIVertex);
                var v2 = default(UIVertex);
                var v3 = default(UIVertex);
                vh.PopulateUIVertex(ref v0, 0); // BL
                vh.PopulateUIVertex(ref v1, 1); // TL
                vh.PopulateUIVertex(ref v2, 2); // TR
                vh.PopulateUIVertex(ref v3, 3); // BR

                var segments = Mathf.Clamp(m_HorizontalSegments, k_MinSegments, k_MaxSegments);
                s_WorkVerts.Clear();
                s_WorkIndices.Clear();

                for (var i = 0; i <= segments; i++)
                {
                    var t = i / (float)segments;
                    var bot = LerpVertex(v0, v3, t);
                    var top = LerpVertex(v1, v2, t);
                    bot.position = BendPosition(bot.position);
                    top.position = BendPosition(top.position);
                    s_WorkVerts.Add(bot);
                    s_WorkVerts.Add(top);
                }

                for (var i = 0; i < segments; i++)
                {
                    var b0 = i * 2;
                    var t0 = b0 + 1;
                    var b1 = b0 + 2;
                    var t1 = b0 + 3;
                    s_WorkIndices.Add(b0);
                    s_WorkIndices.Add(t0);
                    s_WorkIndices.Add(t1);
                    s_WorkIndices.Add(b0);
                    s_WorkIndices.Add(t1);
                    s_WorkIndices.Add(b1);
                }

                vh.Clear();
                for (var i = 0; i < s_WorkVerts.Count; i++)
                    vh.AddVert(s_WorkVerts[i]);
                for (var i = 0; i < s_WorkIndices.Count; i += 3)
                    vh.AddTriangle(s_WorkIndices[i], s_WorkIndices[i + 1], s_WorkIndices[i + 2]);
                return;
            }

            var v = default(UIVertex);
            var count = vh.currentVertCount;
            for (var i = 0; i < count; i++)
            {
                vh.PopulateUIVertex(ref v, i);
                v.position = BendPosition(v.position);
                vh.SetUIVertex(v, i);
            }
        }

        static UIVertex LerpVertex(UIVertex a, UIVertex b, float t) => new()
        {
            position = Vector3.LerpUnclamped(a.position, b.position, t),
            normal = Vector3.Slerp(a.normal, b.normal, t),
            tangent = Vector4.LerpUnclamped(a.tangent, b.tangent, t),
            color = Color32.Lerp(a.color, b.color, t),
            uv0 = Vector4.LerpUnclamped(a.uv0, b.uv0, t),
            uv1 = Vector4.LerpUnclamped(a.uv1, b.uv1, t),
            uv2 = Vector4.LerpUnclamped(a.uv2, b.uv2, t),
            uv3 = Vector4.LerpUnclamped(a.uv3, b.uv3, t),
        };
    }
}
