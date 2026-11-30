using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CardboardXR.Stereo
{
    // Renders the scene once per eye and warps both images onto the screen through the viewer's lens
    // distortion, like the Cardboard SDK. Put it on the head transform that head tracking moves. The
    // eye cameras, their textures and the compositor are created at runtime.
    // Mono draws the scene once instead, straight to the whole screen with an ordinary perspective and
    // no distortion, for using the phone without a viewer: head tracking, passthrough, the hands and
    // the gaze reticle all work the same, only the presentation changes. The "mono" launch option (1)
    // starts in it, and SetMono switches at runtime.
    public class StereoRig : MonoBehaviour
    {
        // Only the compositor camera draws this layer, and the eye cameras never see it.
        public const int CompositorLayer = 31;
        // Seen by only one eye, for stereo images such as 3D video, where each eye has its own
        // picture. The mono view shows the left eye's.
        public const int LeftEyeOnlyLayer = 27;
        public const int RightEyeOnlyLayer = 28;
        // Overlay layer rendered on top of fullscreen SBS phone-app backdrops (hand contours, reticle, exit button).
        public const int FullscreenOverlayLayer = 26;
        // Crisp foreground overlay layer kept unblurred when BackgroundBlur is active (e.g. Notification Center).
        public const int FocusOverlayLayer = 25;

        const float k_BlurDim = 0.85f;
        public const float k_DefaultFoveaRatio = 0.52f;
        public const float k_DefaultPeripheralScale = 0.58f;

        static readonly int k_SrcBlendId = Shader.PropertyToID("_SrcBlend");
        static readonly int k_DstBlendId = Shader.PropertyToID("_DstBlend");
        static readonly int k_FlipYId = Shader.PropertyToID("_FlipY");
        static readonly int k_FoveaTexId = Shader.PropertyToID("_FoveaTex");
        static readonly int k_FoveaRectId = Shader.PropertyToID("_FoveaRect");
        static readonly int k_FoveaEnabledId = Shader.PropertyToID("_FoveaEnabled");
        static readonly int k_BlurTexId = Shader.PropertyToID("_BlurTex");
        static readonly int k_BlurAmountId = Shader.PropertyToID("_BlurAmount");
        static readonly int k_BlurDimId = Shader.PropertyToID("_BlurDim");
        static readonly int k_BlurStepId = Shader.PropertyToID("_BlurStep");
        static readonly int k_NightLightAmountId = Shader.PropertyToID("_NightLightAmount");
        static readonly int k_ChromaticAmountId = Shader.PropertyToID("_ChromaticAmount");
        static readonly int k_ChromaticCenterId = Shader.PropertyToID("_ChromaticCenter");

        public static StereoRig Instance { get; private set; }

        [SerializeField] ViewerParams m_Viewer = ViewerParams.CardboardV1;
        [Tooltip("Physical landscape screen size in meters. Zero uses the size the device reports.")]
        [SerializeField] Vector2 m_ScreenSizeOverride;
        [SerializeField] Shader m_DistortionShader;
        [SerializeField] float m_NearClip = 0.05f;
        [SerializeField] float m_FarClip = 1000f;
        [Tooltip("Eye texture resolution relative to half the screen each. The \"renderScale\" launch " +
                 "option overrides it, as a percentage: 125 means 1.25.")]
        [SerializeField, Range(0.25f, 2f)] float m_RenderScale = 1.10f;
        [Tooltip("Anti-aliasing samples per eye texture: 1, 2, 4 or 8. The \"msaa\" launch option overrides it.")]
        [SerializeField, Range(1, 8)] int m_Msaa = 2;
        [Tooltip("Fixed Foveated Rendering: keeps crisp full resolution in the central optical sweet spot while downscaling peripheral edges blurred by the lenses.")]
        [SerializeField] bool m_FixedFoveatedRendering = true;
        [SerializeField] Color m_BackgroundColor = new(0.008f, 0.009f, 0.014f);
        [Tooltip("Android runs the display at a thermally safe capped refresh rate (60/72/90 FPS). " +
                 "The \"fps\" launch option overrides it.")]
        [SerializeField] int m_TargetFrameRate = 60;
        [Tooltip("Keep the CPU at most one frame ahead of the GPU: lower latency, a little less throughput.")]
        [SerializeField] bool m_LowLatency = true;
        [Tooltip("Cardboard's alignment marker: a line up from the bottom center that lines up with the middle of the viewer.")]
        [SerializeField] bool m_AlignmentMarker = true;
        [Tooltip("Draw one full-screen view without the viewer's lens distortion. The \"mono\" launch option sets it.")]
        [SerializeField] bool m_Mono;
        [Tooltip("The vertical field of view in mono, in degrees. The viewer's own is far wider, which " +
                 "only makes sense seen through its lenses.")]
        [SerializeField, Range(30f, 120f)] float m_MonoFieldOfView = 60f;

        readonly Camera[] m_EyeCameras = new Camera[2];
        readonly Camera[] m_FoveaEyeCameras = new Camera[2];
        readonly Vector3[] m_EyeOffsets = new Vector3[2];
        bool m_MonoEyes;
        readonly RenderTexture[] m_EyeTextures = new RenderTexture[2];
        readonly RenderTexture[] m_FoveaEyeTextures = new RenderTexture[2];
        readonly Vector4[] m_FoveaRects = new Vector4[2];
        float m_PeripheralScaleMultiplier = 1f;
        readonly Mesh[] m_Meshes = new Mesh[2];
        readonly Material[] m_Materials = new Material[2];
        Mesh m_MarkerMesh;
        Material m_MarkerMaterial;
        Texture2D m_MarkerTexture;
        GameObject m_MarkerObject;
        GameObject m_Compositor;
        LensDistortion m_Lens;

        bool m_FullscreenBackdropActive;
        Texture m_FullscreenBackdropTexture;
        bool m_FullscreenBackdropFlipY;
        Mesh m_FullscreenBackdropMesh;
        Material m_FullscreenBackdropMaterial;
        GameObject m_FullscreenBackdropObject;
        Camera m_MonoBackdropCamera;
        readonly int[] m_SavedCullingMasks = new int[2];
        readonly CameraClearFlags[] m_SavedClearFlags = new CameraClearFlags[2];
        readonly Color[] m_SavedBgColors = new Color[2];
        bool m_HasSavedCameraState;

        float m_BackgroundBlur;
        float m_NightLightAmount;
        float m_ChromaticAberrationAmount;
        bool m_BackgroundBlurActiveState;
        readonly Camera[] m_FocusEyeCameras = new Camera[2];
        readonly RenderTexture[] m_FocusEyeTextures = new RenderTexture[2];
        readonly RenderTexture[] m_BlurTempTextures = new RenderTexture[2];
        readonly RenderTexture[] m_BlurTextures = new RenderTexture[2];
        readonly Material[] m_FocusMaterials = new Material[2];
        readonly GameObject[] m_FocusObjects = new GameObject[2];
        Material m_BlurMaterial;
        CommandBuffer m_BlurCommands;
        readonly int[] m_BlurSavedMasks = new int[2];
        bool m_HasBlurSavedMasks;
        Camera m_MonoBlurCompositor;
        Mesh m_MonoBlurQuadMesh;
        Material m_MonoBgMaterial;
        Material m_MonoFocusMaterial;
        GameObject m_MonoBgObject;
        GameObject m_MonoFocusObject;

        // Whether the scene is drawn once to the whole screen, instead of once per eye through the
        // viewer's lenses.
        public bool IsMono => m_Mono;
        public bool IsFullscreenBackdropActive => m_FullscreenBackdropActive;
        public Texture FullscreenBackdropTexture => m_FullscreenBackdropTexture;
        public bool FullscreenBackdropFlipY => m_FullscreenBackdropFlipY;
        public Color BackgroundColor => m_BackgroundColor;
        public Camera PrimaryEyeCamera => m_EyeCameras[0];
        public Vector3 CenterEyeLocalPosition => m_Lens != null
            ? (m_Lens.GetEyeOffset(Eye.Left) + m_Lens.GetEyeOffset(Eye.Right)) * 0.5f
            : Vector3.zero;
        public float BackgroundBlur
        {
            get => m_BackgroundBlur;
            set => SetBackgroundBlur(value);
        }
        public bool IsBackgroundBlurActive => m_BackgroundBlur > 0.001f && !m_FullscreenBackdropActive;
        public float NightLightAmount => m_NightLightAmount;
        public float ChromaticAberrationAmount => m_ChromaticAberrationAmount;

        public void ApplyChromaticAberration(bool enabled)
        {
            m_ChromaticAberrationAmount = enabled && !m_Mono ? 1f : 0f;
            for (var i = 0; i < 2; i++)
            {
                var center = m_Lens != null ? m_Lens.GetOpticalCenterUv((Eye)i) : new Vector2(0.5f, 0.5f);
                var centerVec = new Vector4(center.x, center.y, 0f, 0f);
                if (m_Materials[i] != null)
                {
                    m_Materials[i].SetFloat(k_ChromaticAmountId, m_ChromaticAberrationAmount);
                    m_Materials[i].SetVector(k_ChromaticCenterId, centerVec);
                }
                if (m_FocusMaterials[i] != null)
                {
                    m_FocusMaterials[i].SetFloat(k_ChromaticAmountId, m_ChromaticAberrationAmount);
                    m_FocusMaterials[i].SetVector(k_ChromaticCenterId, centerVec);
                }
            }
            if (m_FullscreenBackdropMaterial != null)
                m_FullscreenBackdropMaterial.SetFloat(k_ChromaticAmountId, 0f);
            if (m_MarkerMaterial != null)
                m_MarkerMaterial.SetFloat(k_ChromaticAmountId, 0f);
            if (m_MonoBgMaterial != null)
                m_MonoBgMaterial.SetFloat(k_ChromaticAmountId, 0f);
            if (m_MonoFocusMaterial != null)
                m_MonoFocusMaterial.SetFloat(k_ChromaticAmountId, 0f);
        }

        void OnChromaticAberrationSettingChanged(bool enabled) => ApplyChromaticAberration(enabled);

        public void ApplyNightLight(float amount)
        {
            m_NightLightAmount = Mathf.Clamp01(amount);
            for (var i = 0; i < 2; i++)
            {
                if (m_Materials[i] != null)
                    m_Materials[i].SetFloat(k_NightLightAmountId, m_NightLightAmount);
                if (m_FocusMaterials[i] != null)
                    m_FocusMaterials[i].SetFloat(k_NightLightAmountId, m_NightLightAmount);
            }
            if (m_FullscreenBackdropMaterial != null)
                m_FullscreenBackdropMaterial.SetFloat(k_NightLightAmountId, m_NightLightAmount);
            if (m_MonoBgMaterial != null)
                m_MonoBgMaterial.SetFloat(k_NightLightAmountId, m_NightLightAmount);
            if (m_MonoFocusMaterial != null)
                m_MonoFocusMaterial.SetFloat(k_NightLightAmountId, m_NightLightAmount);
        }

        // Puts both eyes at one point, so nothing the eye cameras draw has any disparity. Passthrough
        // turns it on: its picture is one flat image shown to both eyes at a single depth, and virtual
        // objects drawn with real depth fight it, which is seen as doubling. With the eyes together the
        // whole view agrees with itself, as a flat window. It costs the stereo depth of virtual
        // objects, so VR leaves it off. Each eye keeps its own lens frustum, which its distortion
        // expects; only the separation goes.
        public bool MonoEyes
        {
            get => m_MonoEyes;
            set
            {
                if (m_MonoEyes == value)
                    return;
                m_MonoEyes = value;
                PlaceEyes();
            }
        }

        public ViewerParams Viewer
        {
            get => m_Viewer;
            set
            {
                m_Viewer = value;
                if (isActiveAndEnabled)
                    Rebuild();
            }
        }

        void OnEnable()
        {
            Instance = this;
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            SettingsPanelHub.ChromaticAberrationChanged += OnChromaticAberrationSettingChanged;
            var frameRate = LaunchOptions.GetInt("fps", m_TargetFrameRate);
            Application.targetFrameRate = frameRate;
            Application.runInBackground = true;
            // Both cost fill rate and bandwidth, which is heat: they're launch options so a run can be
            // compared against another without a rebuild, while the phone is unplugged.
            var renderScale = LaunchOptions.GetInt("renderScale", 0);
            if (renderScale > 0)
                m_RenderScale = Mathf.Clamp(renderScale / 100f, 0.25f, 2f);
            var samples = LaunchOptions.GetInt("msaa", m_Msaa);
            // A render texture takes 1, 2, 4 or 8 samples and throws on anything else.
            m_Msaa = samples >= 8 ? 8 : samples >= 4 ? 4 : samples >= 2 ? 2 : 1;
            m_FixedFoveatedRendering = LaunchOptions.GetInt("ffr", m_FixedFoveatedRendering ? 1 : 0) != 0;
            m_Mono = LaunchOptions.GetInt("mono", m_Mono ? 1 : 0) != 0;
            if (Application.isPlaying)
            {
                if (GetComponent<ThermalFramePacer>() == null)
                    gameObject.AddComponent<ThermalFramePacer>();
                SpatialAudioEngine.EnsureOnHead();
            }
            // The frame-rate target doesn't switch the panel's refresh rate by itself.
            DisplayRefreshRate.Request(frameRate);
            // Measured on an iPhone 15 Pro: allowing a second queued frame changed nothing, so keep the
            // lowest-latency setting on both platforms. (What held it at 60 fps was Unity's
            // CADisplayLink, each frame waiting for the last to reach the screen; the Metal display
            // link setting in ProjectSetup fixed that.)
            if (m_LowLatency)
                QualitySettings.maxQueuedFrames = 1;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
            // Viewers hold the phone landscape-left. With auto-rotation allowed, Unity switched
            // Screen.orientation to Portrait when the phone tilted in a viewer.
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.autorotateToLandscapeRight = false;
            Screen.autorotateToLandscapeLeft = true;
            Screen.orientation = ScreenOrientation.LandscapeLeft;
            Debug.Log($"[Stereo] Target {frameRate} fps, max queued frames {QualitySettings.maxQueuedFrames}, " +
                      $"render scale {m_RenderScale:F2}, MSAA {m_Msaa}x, {(m_Mono ? "mono" : "stereo")}");
            Rebuild();
        }

        void OnDisable()
        {
            SettingsPanelHub.ChromaticAberrationChanged -= OnChromaticAberrationSettingChanged;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            if (Instance == this)
                Instance = null;
            Teardown();
        }

        void LateUpdate()
        {
            EnsureCompositorAlive();
            var targetNight = SettingsPanelHub.NightLightEnabled ? 1f : 0f;
            if (!Mathf.Approximately(m_NightLightAmount, targetNight))
            {
                var next = Mathf.MoveTowards(m_NightLightAmount, targetNight, Mathf.Max(0f, Time.unscaledDeltaTime) / 0.28f);
                ApplyNightLight(next);
            }
            var targetChromatic = SettingsPanelHub.ChromaticAberrationFix && !m_Mono ? 1f : 0f;
            if (!Mathf.Approximately(m_ChromaticAberrationAmount, targetChromatic))
                ApplyChromaticAberration(SettingsPanelHub.ChromaticAberrationFix);
        }

        void MoveToRigScene(GameObject go)
        {
            if (go != null && go.transform.parent == null &&
                gameObject.scene.IsValid() && gameObject.scene.isLoaded &&
                go.scene != gameObject.scene)
            {
                SceneManager.MoveGameObjectToScene(go, gameObject.scene);
            }
        }

        // Self-heals if an external scene unload or destruction ever removes the compositor camera.
        public bool EnsureCompositorAlive()
        {
            if (!isActiveAndEnabled || m_Lens == null)
                return false;
            if (!m_Mono && m_DistortionShader != null && m_Compositor == null)
            {
                Debug.LogWarning("[Stereo] Distortion Compositor missing; rebuilding stereo rig.");
                Rebuild();
                return true;
            }
            if (m_Mono && m_EyeCameras[0] == null)
            {
                Debug.LogWarning("[Stereo] Mono Eye camera missing; rebuilding stereo rig.");
                Rebuild();
                return true;
            }
            return false;
        }

        public void ApplyDynamicTargetFrameRate(int fps)
        {
            var clamped = Mathf.Clamp(fps, 30, 120);
            if (Application.targetFrameRate == clamped)
                return;
            Application.targetFrameRate = clamped;
            DisplayRefreshRate.Request(clamped);
        }

        public void SetThermalPeripheralScale(float multiplier)
        {
            var clamped = Mathf.Clamp(multiplier, 0.72f, 1.0f);
            if (Mathf.Abs(clamped - m_PeripheralScaleMultiplier) < 0.02f)
                return;
            m_PeripheralScaleMultiplier = clamped;
            if (isActiveAndEnabled && m_FixedFoveatedRendering && !m_Mono)
                Rebuild();
        }

        // Maps a central fovea tangent-FOV fraction into peripheral UV space for dual-tier FFR.
        public static Vector4 ComputeFoveaUvTransform(Vector4 fullFovRad, float foveaRatio, out Vector4 foveaFovRad)
        {
            var f = Mathf.Clamp(foveaRatio, 0.30f, 0.85f);
            var tanL = Mathf.Tan(fullFovRad.x);
            var tanR = Mathf.Tan(fullFovRad.y);
            var tanB = Mathf.Tan(fullFovRad.z);
            var tanT = Mathf.Tan(fullFovRad.w);

            var fTanL = tanL * f;
            var fTanR = tanR * f;
            var fTanB = tanB * f;
            var fTanT = tanT * f;
            foveaFovRad = new Vector4(Mathf.Atan(fTanL), Mathf.Atan(fTanR), Mathf.Atan(fTanB), Mathf.Atan(fTanT));

            var totalU = Mathf.Max(1e-4f, tanL + tanR);
            var totalV = Mathf.Max(1e-4f, tanB + tanT);
            var uMin = (tanL - fTanL) / totalU;
            var vMin = (tanB - fTanB) / totalV;
            return new Vector4(uMin, vMin, 1f / f, 1f / f);
        }

        public static float EstimateFoveatedShadingRatio(float peripheralScale, float foveaRatio, int msaa)
        {
            var periph = peripheralScale * peripheralScale;
            var fovea = foveaRatio * foveaRatio * Mathf.Max(1, msaa);
            return (periph + fovea) / Mathf.Max(1, msaa);
        }

        public void SetBackgroundBlur(float amount)
        {
            m_BackgroundBlur = Mathf.Clamp01(amount);
            ApplyBackgroundBlurState();
        }

        public void SetFullscreenBackdrop(Texture texture, bool flipY = true)
        {
            m_FullscreenBackdropActive = texture != null;
            m_FullscreenBackdropTexture = texture;
            m_FullscreenBackdropFlipY = flipY;
            ApplyBackgroundBlurState();
            ApplyFullscreenBackdropState();
            PlaceEyes();
        }

        public void ClearFullscreenBackdrop()
        {
            m_FullscreenBackdropActive = false;
            m_FullscreenBackdropTexture = null;
            m_FullscreenBackdropFlipY = false;
            ApplyFullscreenBackdropState();
            ApplyBackgroundBlurState();
            PlaceEyes();
        }

        // Switches between the two eyes through the viewer's lenses and one view on the whole screen.
        public void ToggleMono() => SetMono(!m_Mono);

        public void SetMono(bool mono)
        {
            if (mono == m_Mono)
                return;
            m_Mono = mono;
            Debug.Log($"[Stereo] {(mono ? "Mono: one view on the whole screen, no viewer needed" : "Stereo: one view per eye through the viewer")}");
            if (isActiveAndEnabled)
                Rebuild();
        }

        void Rebuild()
        {
            Teardown();

            string source;
            Vector2 screenSize;
            if (m_ScreenSizeOverride.x > 0f && m_ScreenSizeOverride.y > 0f)
            {
                screenSize = m_ScreenSizeOverride;
                source = "override";
            }
            else
            {
                screenSize = ScreenMetrics.GetScreenSizeMeters(out source);
            }

            m_Lens = new LensDistortion(m_Viewer, screenSize.x, screenSize.y);
            var fov = m_Lens.GetFieldOfView(Eye.Left) * Mathf.Rad2Deg;
            Debug.Log($"[Stereo] {m_Viewer.model}: screen {screenSize.x:F4} x {screenSize.y:F4} m ({source}), " +
                      $"left eye fov L{fov.x:F1} R{fov.y:F1} B{fov.z:F1} T{fov.w:F1}");
            // In full, for Tools/record_eye.py, which undoes the lens distortion in screen recordings.
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            Debug.Log("[Stereo] Viewer lens: " + string.Format(invariant,
                "screenToLens {0:F4} interLens {1:F4} trayToLens {2:F4} alignment {3} fov {4} k {5}",
                m_Viewer.screenToLensDistance, m_Viewer.interLensDistance, m_Viewer.trayToLensDistance, (int)m_Viewer.verticalAlignment,
                string.Join(",", System.Array.ConvertAll(m_Viewer.leftEyeFieldOfViewAngles, a => a.ToString("F2", invariant))),
                string.Join(",", System.Array.ConvertAll(m_Viewer.distortionCoefficients, c => c.ToString("F5", invariant)))));

            if (m_Mono)
            {
                // One camera on the whole screen: no eye textures to warp, so no compositor, no
                // distortion meshes and no alignment marker, and the scene is drawn once instead of
                // twice. It sits midway between where the eyes would be.
                CreateMonoEye();
                ApplyFullscreenBackdropState();
                ApplyBackgroundBlurState();
                return;
            }

            CreateEye(Eye.Left);
            CreateEye(Eye.Right);
            PlaceEyes();
            CreateCompositor(screenSize);
            ApplyFullscreenBackdropState();
            ApplyBackgroundBlurState();
        }

        // The mono view: an ordinary perspective camera drawing straight to the screen, kept in
        // m_EyeCameras[0] so Teardown clears it like any other eye.
        void CreateMonoEye()
        {
            var eyeObject = new GameObject("Mono Eye");
            eyeObject.transform.SetParent(transform, false);
            eyeObject.transform.localPosition = (m_Lens.GetEyeOffset(Eye.Left) + m_Lens.GetEyeOffset(Eye.Right)) / 2f;

            var eyeCamera = eyeObject.AddComponent<Camera>();
            eyeCamera.stereoTargetEye = StereoTargetEyeMask.None;
            eyeCamera.clearFlags = CameraClearFlags.SolidColor;
            eyeCamera.backgroundColor = m_BackgroundColor;
            eyeCamera.nearClipPlane = m_NearClip;
            eyeCamera.farClipPlane = m_FarClip;
            eyeCamera.cullingMask &= ~(1 << CompositorLayer | 1 << RightEyeOnlyLayer);
            eyeCamera.fieldOfView = m_MonoFieldOfView;
            eyeCamera.depth = 0;
            m_EyeCameras[0] = eyeCamera;
        }

        void CreateEye(Eye eye)
        {
            var index = (int)eye;
            var periphScale = m_FixedFoveatedRendering
                ? m_RenderScale * k_DefaultPeripheralScale * m_PeripheralScaleMultiplier
                : m_RenderScale;
            var width = Mathf.Max(16, Mathf.RoundToInt(Screen.width * 0.5f * periphScale));
            var height = Mathf.Max(16, Mathf.RoundToInt(Screen.height * periphScale));
            m_EyeTextures[index] = new RenderTexture(width, height, 24)
            {
                name = $"{eye} Eye",
                antiAliasing = m_FixedFoveatedRendering ? 1 : m_Msaa,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 4,
                wrapMode = TextureWrapMode.Clamp,
            };

            var eyeObject = new GameObject($"{eye} Eye");
            eyeObject.transform.SetParent(transform, false);
            m_EyeOffsets[index] = m_Lens.GetEyeOffset(eye);
            eyeObject.transform.localPosition = m_EyeOffsets[index];

            var eyeCamera = eyeObject.AddComponent<Camera>();
            eyeCamera.stereoTargetEye = StereoTargetEyeMask.None;
            eyeCamera.clearFlags = CameraClearFlags.SolidColor;
            eyeCamera.backgroundColor = m_BackgroundColor;
            eyeCamera.nearClipPlane = m_NearClip;
            eyeCamera.farClipPlane = m_FarClip;
            eyeCamera.cullingMask &= ~(1 << CompositorLayer | 1 << (eye == Eye.Left ? RightEyeOnlyLayer : LeftEyeOnlyLayer));
            eyeCamera.depth = -2;
            eyeCamera.targetTexture = m_EyeTextures[index];
            // Asymmetric frustum from the lens field of view; set after the clip planes.
            eyeCamera.projectionMatrix = m_Lens.GetProjectionMatrix(eye, m_NearClip, m_FarClip);
            m_EyeCameras[index] = eyeCamera;

            if (m_FixedFoveatedRendering)
            {
                var foveaWidth = Mathf.Max(16, Mathf.RoundToInt(Screen.width * 0.5f * m_RenderScale * k_DefaultFoveaRatio));
                var foveaHeight = Mathf.Max(16, Mathf.RoundToInt(Screen.height * m_RenderScale * k_DefaultFoveaRatio));
                m_FoveaEyeTextures[index] = new RenderTexture(foveaWidth, foveaHeight, 24)
                {
                    name = $"{eye} Fovea Eye",
                    antiAliasing = m_Msaa,
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 4,
                    wrapMode = TextureWrapMode.Clamp,
                };

                var fullFov = m_Lens.GetFieldOfView(eye);
                m_FoveaRects[index] = ComputeFoveaUvTransform(fullFov, k_DefaultFoveaRatio, out var foveaFov);

                var foveaGo = new GameObject($"{eye} Fovea Eye");
                foveaGo.transform.SetParent(transform, false);
                foveaGo.transform.localPosition = m_EyeOffsets[index];
                var foveaCam = foveaGo.AddComponent<Camera>();
                foveaCam.stereoTargetEye = StereoTargetEyeMask.None;
                foveaCam.clearFlags = CameraClearFlags.SolidColor;
                foveaCam.backgroundColor = m_BackgroundColor;
                foveaCam.nearClipPlane = m_NearClip;
                foveaCam.farClipPlane = m_FarClip;
                foveaCam.cullingMask = eyeCamera.cullingMask;
                foveaCam.depth = -2;
                foveaCam.targetTexture = m_FoveaEyeTextures[index];
                foveaCam.projectionMatrix = Matrix4x4.Frustum(
                    -Mathf.Tan(foveaFov.x) * m_NearClip, Mathf.Tan(foveaFov.y) * m_NearClip,
                    -Mathf.Tan(foveaFov.z) * m_NearClip, Mathf.Tan(foveaFov.w) * m_NearClip,
                    m_NearClip, m_FarClip);
                m_FoveaEyeCameras[index] = foveaCam;
            }
        }

        // Each eye at its lens offset, or both at the point between them while MonoEyes or fullscreen backdrop.
        void PlaceEyes()
        {
            var zeroParallax = m_MonoEyes || m_FullscreenBackdropActive;
            var together = (m_EyeOffsets[0] + m_EyeOffsets[1]) / 2f;
            if (m_Mono)
            {
                if (m_FocusEyeCameras[0] != null && m_EyeCameras[0] != null)
                    m_FocusEyeCameras[0].transform.localPosition = m_EyeCameras[0].transform.localPosition;
                return;
            }
            for (var i = 0; i < 2; i++)
            {
                var pos = zeroParallax ? together : m_EyeOffsets[i];
                if (m_EyeCameras[i] != null)
                    m_EyeCameras[i].transform.localPosition = pos;
                if (m_FoveaEyeCameras[i] != null)
                    m_FoveaEyeCameras[i].transform.localPosition = pos;
                if (m_FocusEyeCameras[i] != null)
                    m_FocusEyeCameras[i].transform.localPosition = pos;
            }
        }

        void CreateCompositor(Vector2 screenSize)
        {
            m_Compositor = new GameObject("Distortion Compositor") { layer = CompositorLayer };
            MoveToRigScene(m_Compositor);
            var compositorCamera = m_Compositor.AddComponent<Camera>();
            compositorCamera.stereoTargetEye = StereoTargetEyeMask.None;
            compositorCamera.clearFlags = CameraClearFlags.SolidColor;
            compositorCamera.backgroundColor = Color.black;
            compositorCamera.cullingMask = 1 << CompositorLayer;
            compositorCamera.orthographic = true;
            compositorCamera.nearClipPlane = 0.01f;
            compositorCamera.farClipPlane = 10f;
            compositorCamera.allowHDR = false;
            compositorCamera.allowMSAA = false;
            compositorCamera.depth = 0;

            for (var i = 0; i < 2; i++)
            {
                var eye = (Eye)i;
                m_Meshes[i] = m_Lens.CreateDistortionMesh(eye);
                m_Materials[i] = new Material(m_DistortionShader)
                {
                    name = $"{eye} Distortion",
                    mainTexture = m_EyeTextures[i],
                };
                if (m_FoveaEyeTextures[i] != null)
                {
                    m_Materials[i].SetTexture(k_FoveaTexId, m_FoveaEyeTextures[i]);
                    m_Materials[i].SetVector(k_FoveaRectId, m_FoveaRects[i]);
                }
                AddCompositorMesh($"{eye} Distortion Mesh", m_Meshes[i], m_Materials[i]);
            }

            SyncFoveaState();
            ApplyNightLight(SettingsPanelHub.NightLightEnabled ? 1f : 0f);
            ApplyChromaticAberration(SettingsPanelHub.ChromaticAberrationFix);
            if (m_AlignmentMarker)
                CreateAlignmentMarker(screenSize);
        }

        // A solid line through the same shader, drawn after the eye images so it covers their edges.
        void CreateAlignmentMarker(Vector2 screenSize)
        {
            m_MarkerMesh = AlignmentMarker.CreateMesh(new Vector2Int(Screen.width, Screen.height), screenSize);
            m_MarkerTexture = new Texture2D(1, 1) { name = "Alignment Marker" };
            m_MarkerTexture.SetPixel(0, 0, AlignmentMarker.DefaultColor);
            m_MarkerTexture.Apply();
            m_MarkerMaterial = new Material(m_DistortionShader)
            {
                name = "Alignment Marker",
                mainTexture = m_MarkerTexture,
                renderQueue = (int)RenderQueue.Overlay + 2,
            };
            m_MarkerObject = AddCompositorMesh("Alignment Marker", m_MarkerMesh, m_MarkerMaterial);
        }

        GameObject AddCompositorMesh(string name, Mesh mesh, Material material)
        {
            // The shader places vertices on the screen itself, so the transform is irrelevant;
            // huge bounds keep the renderer from being culled.
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            var meshObject = new GameObject(name) { layer = CompositorLayer };
            meshObject.transform.SetParent(m_Compositor.transform, false);
            meshObject.transform.localPosition = Vector3.forward;
            meshObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var meshRenderer = meshObject.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            return meshObject;
        }

        void EnsureFullscreenBackdropObjects(Transform parent)
        {
            if (parent == null || m_DistortionShader == null)
                return;
            if (m_FullscreenBackdropMesh == null)
                m_FullscreenBackdropMesh = CreateFullscreenQuadMesh();
            if (m_FullscreenBackdropMaterial == null)
            {
                m_FullscreenBackdropMaterial = new Material(m_DistortionShader)
                {
                    name = "Fullscreen Backdrop",
                    renderQueue = (int)RenderQueue.Overlay - 1,
                };
                m_FullscreenBackdropMaterial.SetFloat(k_SrcBlendId, (float)BlendMode.One);
                m_FullscreenBackdropMaterial.SetFloat(k_NightLightAmountId, m_NightLightAmount);
                m_FullscreenBackdropMaterial.SetFloat(k_DstBlendId, (float)BlendMode.Zero);
            }
            if (m_FullscreenBackdropObject == null)
            {
                m_FullscreenBackdropObject = new GameObject("Fullscreen Backdrop") { layer = CompositorLayer };
                m_FullscreenBackdropObject.transform.SetParent(parent, false);
                m_FullscreenBackdropObject.transform.localPosition = Vector3.forward;
                m_FullscreenBackdropObject.AddComponent<MeshFilter>().sharedMesh = m_FullscreenBackdropMesh;
                var mr = m_FullscreenBackdropObject.AddComponent<MeshRenderer>();
                mr.sharedMaterial = m_FullscreenBackdropMaterial;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                m_FullscreenBackdropObject.SetActive(false);
            }
        }

        void ApplyFullscreenBackdropState()
        {
            var eyeCount = m_Mono ? 1 : 2;
            if (m_FullscreenBackdropActive)
            {
                if (!m_HasSavedCameraState)
                {
                    for (var i = 0; i < eyeCount; i++)
                    {
                        var cam = m_EyeCameras[i];
                        if (cam == null)
                            continue;
                        m_SavedCullingMasks[i] = cam.cullingMask;
                        m_SavedClearFlags[i] = cam.clearFlags;
                        m_SavedBgColors[i] = cam.backgroundColor;
                    }
                    m_HasSavedCameraState = true;
                }

                if (m_Mono)
                {
                    if (m_MonoBackdropCamera == null)
                    {
                        var camGo = new GameObject("Mono Backdrop") { layer = CompositorLayer };
                        MoveToRigScene(camGo);
                        m_MonoBackdropCamera = camGo.AddComponent<Camera>();
                        m_MonoBackdropCamera.stereoTargetEye = StereoTargetEyeMask.None;
                        m_MonoBackdropCamera.clearFlags = CameraClearFlags.SolidColor;
                        m_MonoBackdropCamera.backgroundColor = Color.black;
                        m_MonoBackdropCamera.cullingMask = 1 << CompositorLayer;
                        m_MonoBackdropCamera.orthographic = true;
                        m_MonoBackdropCamera.nearClipPlane = 0.01f;
                        m_MonoBackdropCamera.farClipPlane = 10f;
                        m_MonoBackdropCamera.allowHDR = false;
                        m_MonoBackdropCamera.allowMSAA = false;
                        m_MonoBackdropCamera.depth = -1;
                    }
                    EnsureFullscreenBackdropObjects(m_MonoBackdropCamera.transform);
                    m_MonoBackdropCamera.enabled = true;
                    if (m_EyeCameras[0] != null)
                    {
                        m_EyeCameras[0].cullingMask = 1 << FullscreenOverlayLayer;
                        m_EyeCameras[0].clearFlags = CameraClearFlags.Depth;
                    }
                }
                else
                {
                    if (m_Compositor != null)
                        EnsureFullscreenBackdropObjects(m_Compositor.transform);
                    for (var i = 0; i < 2; i++)
                    {
                        var cam = m_EyeCameras[i];
                        if (cam != null)
                        {
                            cam.cullingMask = 1 << FullscreenOverlayLayer;
                            cam.clearFlags = CameraClearFlags.SolidColor;
                            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                        }
                        if (m_Materials[i] != null)
                        {
                            m_Materials[i].SetFloat(k_SrcBlendId, (float)BlendMode.One);
                            m_Materials[i].SetFloat(k_DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
                        }
                    }
                    if (m_MarkerObject != null)
                        m_MarkerObject.SetActive(false);
                }

                if (m_FullscreenBackdropMaterial != null)
                {
                    m_FullscreenBackdropMaterial.mainTexture = m_FullscreenBackdropTexture;
                    m_FullscreenBackdropMaterial.SetFloat(k_FlipYId, m_FullscreenBackdropFlipY ? 1f : 0f);
                }
                if (m_FullscreenBackdropObject != null)
                    m_FullscreenBackdropObject.SetActive(true);
            }
            else
            {
                if (m_FullscreenBackdropObject != null)
                    m_FullscreenBackdropObject.SetActive(false);
                if (m_FullscreenBackdropMaterial != null)
                    m_FullscreenBackdropMaterial.mainTexture = null;
                if (m_MonoBackdropCamera != null)
                    m_MonoBackdropCamera.enabled = false;

                if (m_HasSavedCameraState)
                {
                    for (var i = 0; i < eyeCount; i++)
                    {
                        var cam = m_EyeCameras[i];
                        if (cam == null)
                            continue;
                        cam.cullingMask = m_SavedCullingMasks[i];
                        cam.clearFlags = m_SavedClearFlags[i];
                        cam.backgroundColor = m_SavedBgColors[i];
                    }
                    m_HasSavedCameraState = false;
                }

                if (!m_Mono)
                {
                    for (var i = 0; i < 2; i++)
                    {
                        if (m_Materials[i] != null)
                        {
                            m_Materials[i].SetFloat(k_SrcBlendId, (float)BlendMode.One);
                            m_Materials[i].SetFloat(k_DstBlendId, (float)BlendMode.Zero);
                        }
                    }
                    if (m_MarkerObject != null)
                        m_MarkerObject.SetActive(true);
                }
            }
            SyncFoveaState();
        }

        void SyncFoveaState()
        {
            var foveaActive = !m_Mono && m_FixedFoveatedRendering && !m_FullscreenBackdropActive;
            for (var i = 0; i < 2; i++)
            {
                var ready = foveaActive && m_FoveaEyeTextures[i] != null;
                if (m_FoveaEyeCameras[i] != null)
                    m_FoveaEyeCameras[i].enabled = ready;
                if (m_Materials[i] != null)
                    m_Materials[i].SetFloat(k_FoveaEnabledId, ready ? 1f : 0f);
            }
        }

        void ApplyBackgroundBlurState()
        {
            // Replaced heavy per-frame fullscreen Gaussian blur passes with zero-cost smartphone-optimized
            // SpatialFocusBackdrop (15 cm Z-recede + 22% gentle veil on background windows & 20% gentle dim
            // on Passthrough / EnvironmentDome), while keeping FocusOverlayLayer unaffected.
            var wantActive = IsBackgroundBlurActive;
            m_BackgroundBlurActiveState = wantActive;
            for (var i = 0; i < 2; i++)
            {
                if (m_Materials[i] != null)
                    m_Materials[i].SetFloat(k_BlurAmountId, 0f);
            }
            if (m_MonoBgMaterial != null)
                m_MonoBgMaterial.SetFloat(k_BlurAmountId, 0f);
            SpatialFocusBackdrop.SetAmount(wantActive ? m_BackgroundBlur : 0f);
            SyncFoveaState();
        }

        void EnsureBlurEyeResources(int index, int width, int height, Shader distortionShader)
        {
            if (m_Mono && (m_EyeTextures[index] == null || m_EyeTextures[index].width != width || m_EyeTextures[index].height != height))
            {
                if (m_EyeTextures[index] != null)
                {
                    m_EyeTextures[index].Release();
                    DestroyObjectSafe(m_EyeTextures[index]);
                }
                m_EyeTextures[index] = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "Mono Eye",
                    antiAliasing = m_Msaa,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                m_EyeTextures[index].Create();
            }

            if (m_FocusEyeTextures[index] == null || m_FocusEyeTextures[index].width != width || m_FocusEyeTextures[index].height != height)
            {
                if (m_FocusEyeTextures[index] != null)
                {
                    m_FocusEyeTextures[index].Release();
                    DestroyObjectSafe(m_FocusEyeTextures[index]);
                }
                m_FocusEyeTextures[index] = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = $"Focus Eye {index}",
                    antiAliasing = m_Msaa,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                m_FocusEyeTextures[index].Create();
            }

            var bw = Mathf.Clamp(width / 4, 128, 320);
            var bh = Mathf.Clamp(height / 4, 128, 320);
            if (m_BlurTempTextures[index] == null || m_BlurTempTextures[index].width != bw || m_BlurTempTextures[index].height != bh)
            {
                if (m_BlurTempTextures[index] != null)
                {
                    m_BlurTempTextures[index].Release();
                    DestroyObjectSafe(m_BlurTempTextures[index]);
                }
                m_BlurTempTextures[index] = new RenderTexture(bw, bh, 0, RenderTextureFormat.ARGB32)
                {
                    name = $"Eye Blur Temp {index}",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                m_BlurTempTextures[index].Create();
            }
            if (m_BlurTextures[index] == null || m_BlurTextures[index].width != bw || m_BlurTextures[index].height != bh)
            {
                if (m_BlurTextures[index] != null)
                {
                    m_BlurTextures[index].Release();
                    DestroyObjectSafe(m_BlurTextures[index]);
                }
                m_BlurTextures[index] = new RenderTexture(bw, bh, 0, RenderTextureFormat.ARGB32)
                {
                    name = $"Eye Blur {index}",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                m_BlurTextures[index].Create();
            }
        }

        void EnsureStereoFocusEyeCamera(int index, Eye eye, int focusMask)
        {
            if (m_FocusEyeCameras[index] == null)
            {
                var go = new GameObject($"{eye} Focus Eye");
                go.transform.SetParent(transform, false);
                var cam = go.AddComponent<Camera>();
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.nearClipPlane = m_NearClip;
                cam.farClipPlane = m_FarClip;
                cam.allowHDR = false;
                cam.depth = -1;
                if (m_Lens != null)
                    cam.projectionMatrix = m_Lens.GetProjectionMatrix(eye, m_NearClip, m_FarClip);
                m_FocusEyeCameras[index] = cam;
            }
            var focusCam = m_FocusEyeCameras[index];
            focusCam.cullingMask = focusMask;
            focusCam.targetTexture = m_FocusEyeTextures[index];
            focusCam.enabled = true;
        }

        void EnsureStereoFocusCompositorMesh(int index, Shader distortionShader)
        {
            if (m_FocusMaterials[index] == null)
            {
                m_FocusMaterials[index] = new Material(distortionShader)
                {
                    name = $"{(Eye)index} Focus Overlay Distortion",
                    renderQueue = (int)RenderQueue.Overlay + 1,
                };
                m_FocusMaterials[index].SetFloat(k_SrcBlendId, (float)BlendMode.One);
                m_FocusMaterials[index].SetFloat(k_DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
                m_FocusMaterials[index].SetFloat(k_BlurAmountId, 0f);
                m_FocusMaterials[index].SetFloat(k_NightLightAmountId, m_NightLightAmount);
                var center = m_Lens != null ? m_Lens.GetOpticalCenterUv((Eye)index) : new Vector2(0.5f, 0.5f);
                m_FocusMaterials[index].SetFloat(k_ChromaticAmountId, m_ChromaticAberrationAmount);
                m_FocusMaterials[index].SetVector(k_ChromaticCenterId, new Vector4(center.x, center.y, 0f, 0f));
            }
            m_FocusMaterials[index].mainTexture = m_FocusEyeTextures[index];
            if (m_FocusObjects[index] == null && m_Meshes[index] != null)
                m_FocusObjects[index] = AddCompositorMesh($"{(Eye)index} Focus Overlay Mesh", m_Meshes[index], m_FocusMaterials[index]);
            if (m_FocusObjects[index] != null)
                m_FocusObjects[index].SetActive(true);
        }

        void EnsureMonoBlurFocusCamera(int focusMask)
        {
            if (m_FocusEyeCameras[0] == null)
            {
                var go = new GameObject("Mono Focus Eye");
                go.transform.SetParent(transform, false);
                var cam = go.AddComponent<Camera>();
                cam.stereoTargetEye = StereoTargetEyeMask.None;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
                cam.nearClipPlane = m_NearClip;
                cam.farClipPlane = m_FarClip;
                cam.fieldOfView = m_MonoFieldOfView;
                cam.allowHDR = false;
                cam.depth = -1;
                m_FocusEyeCameras[0] = cam;
            }
            var focusCam = m_FocusEyeCameras[0];
            focusCam.cullingMask = focusMask;
            focusCam.targetTexture = m_FocusEyeTextures[0];
            focusCam.enabled = true;
        }

        void EnsureMonoBlurCompositor(Shader distortionShader)
        {
            if (m_MonoBlurQuadMesh == null)
                m_MonoBlurQuadMesh = CreateFullscreenQuadMesh();
            if (m_MonoBlurCompositor == null)
            {
                var camGo = new GameObject("Mono Blur Compositor") { layer = CompositorLayer };
                MoveToRigScene(camGo);
                m_MonoBlurCompositor = camGo.AddComponent<Camera>();
                m_MonoBlurCompositor.stereoTargetEye = StereoTargetEyeMask.None;
                m_MonoBlurCompositor.clearFlags = CameraClearFlags.SolidColor;
                m_MonoBlurCompositor.backgroundColor = Color.black;
                m_MonoBlurCompositor.cullingMask = 1 << CompositorLayer;
                m_MonoBlurCompositor.orthographic = true;
                m_MonoBlurCompositor.nearClipPlane = 0.01f;
                m_MonoBlurCompositor.farClipPlane = 10f;
                m_MonoBlurCompositor.allowHDR = false;
                m_MonoBlurCompositor.allowMSAA = false;
                m_MonoBlurCompositor.depth = 0;
            }
            if (m_MonoBgMaterial == null)
            {
                m_MonoBgMaterial = new Material(distortionShader)
                {
                    name = "Mono Blur Background",
                    renderQueue = (int)RenderQueue.Overlay,
                };
                m_MonoBgMaterial.SetFloat(k_SrcBlendId, (float)BlendMode.One);
                m_MonoBgMaterial.SetFloat(k_DstBlendId, (float)BlendMode.Zero);
                m_MonoBgMaterial.SetFloat(k_NightLightAmountId, m_NightLightAmount);
            }
            if (m_MonoFocusMaterial == null)
            {
                m_MonoFocusMaterial = new Material(distortionShader)
                {
                    name = "Mono Focus Overlay",
                    renderQueue = (int)RenderQueue.Overlay + 1,
                };
                m_MonoFocusMaterial.SetFloat(k_SrcBlendId, (float)BlendMode.One);
                m_MonoFocusMaterial.SetFloat(k_DstBlendId, (float)BlendMode.OneMinusSrcAlpha);
                m_MonoFocusMaterial.SetFloat(k_BlurAmountId, 0f);
                m_MonoFocusMaterial.SetFloat(k_NightLightAmountId, m_NightLightAmount);
            }
            if (m_MonoBgObject == null)
                m_MonoBgObject = CreateMonoQuadObject("Mono Blur Background Quad", m_MonoBlurCompositor.transform, m_MonoBlurQuadMesh, m_MonoBgMaterial);
            if (m_MonoFocusObject == null)
                m_MonoFocusObject = CreateMonoQuadObject("Mono Focus Overlay Quad", m_MonoBlurCompositor.transform, m_MonoBlurQuadMesh, m_MonoFocusMaterial);
        }

        static GameObject CreateMonoQuadObject(string name, Transform parent, Mesh mesh, Material material)
        {
            var go = new GameObject(name) { layer = CompositorLayer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.forward;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            // Fullscreen compositor Gaussian blur was replaced by lightweight SpatialFocusBackdrop dimming.
        }

        static Mesh CreateFullscreenQuadMesh()
        {
            var mesh = new Mesh
            {
                name = "Fullscreen Backdrop Quad",
                bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f),
            };
            mesh.SetVertices(new[]
            {
                new Vector3(-1f, -1f, 0f),
                new Vector3(-1f, 1f, 0f),
                new Vector3(1f, 1f, 0f),
                new Vector3(1f, -1f, 0f),
            });
            mesh.SetUVs(0, new[]
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(1f, 0f),
            });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            return mesh;
        }

        static void DestroyObjectSafe(Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }

        void Teardown()
        {
            SpatialFocusBackdrop.SetAmount(0f);
            m_HasSavedCameraState = false;
            m_HasBlurSavedMasks = false;
            m_BackgroundBlurActiveState = false;
            m_MarkerObject = null;

            for (var i = 0; i < 2; i++)
            {
                if (m_EyeCameras[i] != null)
                    DestroyObjectSafe(m_EyeCameras[i].gameObject);
                if (m_FoveaEyeCameras[i] != null)
                    DestroyObjectSafe(m_FoveaEyeCameras[i].gameObject);
                if (m_FocusEyeCameras[i] != null)
                    DestroyObjectSafe(m_FocusEyeCameras[i].gameObject);
                if (m_EyeTextures[i] != null)
                {
                    m_EyeTextures[i].Release();
                    DestroyObjectSafe(m_EyeTextures[i]);
                }
                if (m_FoveaEyeTextures[i] != null)
                {
                    m_FoveaEyeTextures[i].Release();
                    DestroyObjectSafe(m_FoveaEyeTextures[i]);
                }
                if (m_FocusEyeTextures[i] != null)
                {
                    m_FocusEyeTextures[i].Release();
                    DestroyObjectSafe(m_FocusEyeTextures[i]);
                }
                if (m_BlurTempTextures[i] != null)
                {
                    m_BlurTempTextures[i].Release();
                    DestroyObjectSafe(m_BlurTempTextures[i]);
                }
                if (m_BlurTextures[i] != null)
                {
                    m_BlurTextures[i].Release();
                    DestroyObjectSafe(m_BlurTextures[i]);
                }
                DestroyObjectSafe(m_Meshes[i]);
                DestroyObjectSafe(m_Materials[i]);
                DestroyObjectSafe(m_FocusMaterials[i]);
                m_EyeCameras[i] = null;
                m_FoveaEyeCameras[i] = null;
                m_FocusEyeCameras[i] = null;
                m_EyeTextures[i] = null;
                m_FoveaEyeTextures[i] = null;
                m_FocusEyeTextures[i] = null;
                m_BlurTempTextures[i] = null;
                m_BlurTextures[i] = null;
                m_Meshes[i] = null;
                m_Materials[i] = null;
                m_FocusMaterials[i] = null;
                m_FocusObjects[i] = null;
            }

            DestroyObjectSafe(m_BlurMaterial);
            m_BlurMaterial = null;
            if (m_BlurCommands != null)
            {
                m_BlurCommands.Dispose();
                m_BlurCommands = null;
            }

            DestroyObjectSafe(m_MonoBgObject);
            DestroyObjectSafe(m_MonoFocusObject);
            DestroyObjectSafe(m_MonoBlurQuadMesh);
            DestroyObjectSafe(m_MonoBgMaterial);
            DestroyObjectSafe(m_MonoFocusMaterial);
            m_MonoBgObject = null;
            m_MonoFocusObject = null;
            m_MonoBlurQuadMesh = null;
            m_MonoBgMaterial = null;
            m_MonoFocusMaterial = null;
            if (m_MonoBlurCompositor != null)
            {
                DestroyObjectSafe(m_MonoBlurCompositor.gameObject);
                m_MonoBlurCompositor = null;
            }

            DestroyObjectSafe(m_MarkerMesh);
            DestroyObjectSafe(m_MarkerMaterial);
            DestroyObjectSafe(m_MarkerTexture);
            m_MarkerMesh = null;
            m_MarkerMaterial = null;
            m_MarkerTexture = null;

            DestroyObjectSafe(m_FullscreenBackdropObject);
            DestroyObjectSafe(m_FullscreenBackdropMesh);
            DestroyObjectSafe(m_FullscreenBackdropMaterial);
            m_FullscreenBackdropObject = null;
            m_FullscreenBackdropMesh = null;
            m_FullscreenBackdropMaterial = null;

            if (m_MonoBackdropCamera != null)
            {
                DestroyObjectSafe(m_MonoBackdropCamera.gameObject);
                m_MonoBackdropCamera = null;
            }

            if (m_Compositor != null)
                DestroyObjectSafe(m_Compositor);
            m_Compositor = null;
        }
    }
}
