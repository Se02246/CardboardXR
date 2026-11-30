using TMPro;
using UnityEngine;

namespace CardboardXR.UI
{
    // The fonts the Material UI is set in, as TextMesh Pro font assets: Roboto in two weights and
    // Material Icons (Round). Kept in Resources so UI built at runtime in any scene finds them; the
    // editor's MaterialAssets step makes it.
    public class M3Assets : ScriptableObject
    {
        public const string k_ResourcePath = "M3Assets";
        public const string k_VisionGlassShader = "CardboardXR/VisionGlass";
        public const string k_RoundedScreenShader = "CardboardXR/RoundedScreen";
        public const string k_BlobShadowShader = "CardboardXR/WindowBlobShadow";

        [SerializeField] TMP_FontAsset m_Regular;
        [SerializeField] TMP_FontAsset m_Medium;
        [SerializeField] TMP_FontAsset m_Icons;
        [SerializeField] Sprite m_Round;
        [SerializeField] Sprite m_ControlCenterIcon;
        [SerializeField] Material m_GlassMaterial;
        [SerializeField] Material m_RoundedScreenMaterial;
        [SerializeField] Material m_BlobShadowMaterial;

        public const string k_GlassReflectionDisabledProperty = "_GlassReflectionDisabled";

        static readonly int k_GlassReflectionTexId = Shader.PropertyToID("_GlassReflectionTex");
        static readonly int k_GlassReflectionDisabledId = Shader.PropertyToID(k_GlassReflectionDisabledProperty);
        static bool s_WindowReflectionsEnabled = true;
        static M3Assets s_Instance;
        static Material s_FallbackGlass;
        static Material s_FallbackRoundedScreen;
        static Material s_FallbackBlobShadow;
        static Material s_FallbackSilkTether;
        static Material s_FallbackTetherAnchor;
        static bool s_GlobalReflectionBound;

        public static M3Assets Instance => s_Instance != null ? s_Instance : s_Instance = Resources.Load<M3Assets>(k_ResourcePath);

        public TMP_FontAsset Regular => m_Regular;
        public TMP_FontAsset Medium => m_Medium;
        public TMP_FontAsset Icons => m_Icons;
        // M3Shapes' rounded sprite, saved so UI built in the editor keeps it.
        public Sprite Round => m_Round;
        public Sprite ControlCenterIcon => m_ControlCenterIcon;
        public Material GlassMaterial => m_GlassMaterial;
        public Material RoundedScreenMaterial => m_RoundedScreenMaterial;
        public Material BlobShadowMaterial => m_BlobShadowMaterial;

        public void Set(TMP_FontAsset regular, TMP_FontAsset medium, TMP_FontAsset icons, Sprite round, Sprite controlCenterIcon = null)
        {
            m_Regular = regular;
            m_Medium = medium;
            m_Icons = icons;
            m_Round = round;
            if (controlCenterIcon != null)
                m_ControlCenterIcon = controlCenterIcon;
        }

        public void SetControlCenterIcon(Sprite icon) => m_ControlCenterIcon = icon;

        public void SetMaterials(Material glass, Material roundedScreen, Material blobShadow = null)
        {
            m_GlassMaterial = glass;
            m_RoundedScreenMaterial = roundedScreen;
            if (blobShadow != null)
                m_BlobShadowMaterial = blobShadow;
        }

        public static bool WindowReflectionsEnabled => s_WindowReflectionsEnabled;

        public static void SetWindowReflectionsEnabled(bool enabled)
        {
            s_WindowReflectionsEnabled = enabled;
            Shader.SetGlobalFloat(k_GlassReflectionDisabledId, enabled ? 0f : 1f);
        }

        public static void EnsureGlobalGlassReflection()
        {
            Shader.SetGlobalFloat(k_GlassReflectionDisabledId, s_WindowReflectionsEnabled ? 0f : 1f);
            if (s_GlobalReflectionBound)
                return;
            var tex = M3Shapes.GlassReflection;
            if (tex != null)
            {
                Shader.SetGlobalTexture(k_GlassReflectionTexId, tex);
                s_GlobalReflectionBound = true;
            }
        }

        public static Material GetGlassMaterial()
        {
            EnsureGlobalGlassReflection();
            var instance = Instance;
            if (instance != null && instance.m_GlassMaterial != null)
                return instance.m_GlassMaterial;
            if (s_FallbackGlass != null)
                return s_FallbackGlass;
            var shader = Shader.Find(k_VisionGlassShader);
            if (shader == null)
                return null;
            s_FallbackGlass = new Material(shader)
            {
                name = "Vision Glass (Runtime)",
                hideFlags = HideFlags.HideAndDontSave,
            };
            return s_FallbackGlass;
        }

        public static Material GetRoundedScreenMaterial()
        {
            EnsureGlobalGlassReflection();
            var instance = Instance;
            if (instance != null && instance.m_RoundedScreenMaterial != null)
                return instance.m_RoundedScreenMaterial;
            if (s_FallbackRoundedScreen != null)
                return s_FallbackRoundedScreen;
            var shader = Shader.Find(k_RoundedScreenShader);
            if (shader == null)
                return null;
            s_FallbackRoundedScreen = new Material(shader)
            {
                name = "Rounded Screen (Runtime)",
                hideFlags = HideFlags.HideAndDontSave,
            };
            return s_FallbackRoundedScreen;
        }

        public static Material GetBlobShadowMaterial()
        {
            var shadowTex = M3Shapes.BlobShadow;
            var instance = Instance;
            if (instance != null && instance.m_BlobShadowMaterial != null)
            {
                if (instance.m_BlobShadowMaterial.mainTexture != shadowTex)
                    instance.m_BlobShadowMaterial.mainTexture = shadowTex;
                return instance.m_BlobShadowMaterial;
            }
            if (s_FallbackBlobShadow != null)
                return s_FallbackBlobShadow;
            var shader = Shader.Find(k_BlobShadowShader) ?? Shader.Find("Sprites/Default");
            if (shader == null)
                return null;
            s_FallbackBlobShadow = new Material(shader)
            {
                name = "Window Blob Shadow (Runtime)",
                mainTexture = shadowTex,
                renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 1,
                hideFlags = HideFlags.HideAndDontSave,
            };
            return s_FallbackBlobShadow;
        }

        public static Material GetSilkTetherMaterial()
        {
            var tetherTex = M3Shapes.SilkTether;
            if (s_FallbackSilkTether != null)
            {
                if (s_FallbackSilkTether.mainTexture != tetherTex)
                    s_FallbackSilkTether.mainTexture = tetherTex;
                return s_FallbackSilkTether;
            }
            var shader = GetBlobShadowMaterial()?.shader ?? Shader.Find(k_BlobShadowShader) ?? Shader.Find("Sprites/Default");
            if (shader == null)
                return null;
            s_FallbackSilkTether = new Material(shader)
            {
                name = "Window Silk Tether (Runtime)",
                mainTexture = tetherTex,
                renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent,
                hideFlags = HideFlags.HideAndDontSave,
            };
            return s_FallbackSilkTether;
        }

        public static Material GetTetherAnchorMaterial()
        {
            var anchorTex = M3Shapes.TetherAnchor;
            if (s_FallbackTetherAnchor != null)
            {
                if (s_FallbackTetherAnchor.mainTexture != anchorTex)
                    s_FallbackTetherAnchor.mainTexture = anchorTex;
                return s_FallbackTetherAnchor;
            }
            var shader = GetBlobShadowMaterial()?.shader ?? Shader.Find(k_BlobShadowShader) ?? Shader.Find("Sprites/Default");
            if (shader == null)
                return null;
            s_FallbackTetherAnchor = new Material(shader)
            {
                name = "Window Tether Anchor (Runtime)",
                mainTexture = anchorTex,
                renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent,
                hideFlags = HideFlags.HideAndDontSave,
            };
            return s_FallbackTetherAnchor;
        }
    }
}
