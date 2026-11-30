using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.UI
{
    // Rounded rectangles of any corner radius from one generated sprite: an anti-aliased white circle,
    // nine-sliced at its middle, so the corners are its quarters and the rest stretches. An Image's
    // pixelsPerUnitMultiplier sets how big the corners are drawn (Apply). The editor saves one as an
    // asset (M3Assets.Round), which UI saved in a scene needs; otherwise one is made at runtime.
    public static class M3Shapes
    {
        public const int k_Size = 128;
        public const float k_Radius = k_Size / 2f;

        static Sprite s_Round;
        static Sprite s_VrGoggles;
        static Sprite s_ControlCenterSwitches;
        static Sprite s_TravelPlane;
        static Sprite s_TravelCar;
        static Sprite s_ScreenRecord;
        static Sprite s_Snowflake;
        static Sprite s_BatterySaver;
        static Sprite s_ChromaticFix;
        static Sprite s_Folder;
        static Texture2D s_BlobShadow;
        static Texture2D s_SilkTether;
        static Texture2D s_TetherAnchor;
        static Texture2D s_GlassReflection;

        public static Sprite Round
        {
            get
            {
                if (s_Round != null)
                    return s_Round;
                var assets = M3Assets.Instance;
                if (assets != null && assets.Round != null)
                    return s_Round = assets.Round;
                s_Round = CreateRound();
                s_Round.hideFlags = s_Round.texture.hideFlags = HideFlags.DontSave;
                return s_Round;
            }
        }

        public static Sprite VrGoggles
        {
            get
            {
                if (s_VrGoggles != null)
                    return s_VrGoggles;
                s_VrGoggles = CreateVrGoggles();
                s_VrGoggles.hideFlags = s_VrGoggles.texture.hideFlags = HideFlags.DontSave;
                return s_VrGoggles;
            }
        }

        public static Sprite ControlCenterSwitches
        {
            get
            {
                if (s_ControlCenterSwitches != null)
                    return s_ControlCenterSwitches;
                var assets = M3Assets.Instance;
                if (assets != null && assets.ControlCenterIcon != null)
                    return s_ControlCenterSwitches = assets.ControlCenterIcon;
                s_ControlCenterSwitches = CreateControlCenterSwitches();
                s_ControlCenterSwitches.hideFlags = s_ControlCenterSwitches.texture.hideFlags = HideFlags.DontSave;
                return s_ControlCenterSwitches;
            }
        }

        public static Sprite TravelPlane
        {
            get
            {
                if (s_TravelPlane != null)
                    return s_TravelPlane;
                s_TravelPlane = CreateTravelPlane();
                s_TravelPlane.hideFlags = s_TravelPlane.texture.hideFlags = HideFlags.DontSave;
                return s_TravelPlane;
            }
        }

        public static Sprite TravelCar
        {
            get
            {
                if (s_TravelCar != null)
                    return s_TravelCar;
                s_TravelCar = CreateTravelCar();
                s_TravelCar.hideFlags = s_TravelCar.texture.hideFlags = HideFlags.DontSave;
                return s_TravelCar;
            }
        }

        public static Sprite ScreenRecord
        {
            get
            {
                if (s_ScreenRecord != null)
                    return s_ScreenRecord;
                s_ScreenRecord = CreateScreenRecord();
                s_ScreenRecord.hideFlags = s_ScreenRecord.texture.hideFlags = HideFlags.DontSave;
                return s_ScreenRecord;
            }
        }

        public static Sprite Snowflake
        {
            get
            {
                if (s_Snowflake != null)
                    return s_Snowflake;
                s_Snowflake = CreateSnowflake();
                s_Snowflake.hideFlags = s_Snowflake.texture.hideFlags = HideFlags.DontSave;
                return s_Snowflake;
            }
        }

        public static Sprite BatterySaver
        {
            get
            {
                if (s_BatterySaver != null)
                    return s_BatterySaver;
                s_BatterySaver = CreateBatterySaver();
                s_BatterySaver.hideFlags = s_BatterySaver.texture.hideFlags = HideFlags.DontSave;
                return s_BatterySaver;
            }
        }

        public static Sprite ChromaticFix
        {
            get
            {
                if (s_ChromaticFix != null)
                    return s_ChromaticFix;
                s_ChromaticFix = CreateChromaticFix();
                s_ChromaticFix.hideFlags = s_ChromaticFix.texture.hideFlags = HideFlags.DontSave;
                return s_ChromaticFix;
            }
        }

        public static Sprite Folder
        {
            get
            {
                if (s_Folder != null)
                    return s_Folder;
                s_Folder = CreateFolder();
                s_Folder.hideFlags = s_Folder.texture.hideFlags = HideFlags.DontSave;
                return s_Folder;
            }
        }

        public static Texture2D BlobShadow
        {
            get
            {
                if (s_BlobShadow != null)
                    return s_BlobShadow;
                s_BlobShadow = CreateBlobShadowTexture();
                s_BlobShadow.hideFlags = HideFlags.DontSave;
                return s_BlobShadow;
            }
        }

        public static Texture2D SilkTether
        {
            get
            {
                if (s_SilkTether != null)
                    return s_SilkTether;
                s_SilkTether = CreateSilkTetherTexture();
                s_SilkTether.hideFlags = HideFlags.DontSave;
                return s_SilkTether;
            }
        }

        public static Texture2D TetherAnchor
        {
            get
            {
                if (s_TetherAnchor != null)
                    return s_TetherAnchor;
                s_TetherAnchor = CreateTetherAnchorTexture();
                s_TetherAnchor.hideFlags = HideFlags.DontSave;
                return s_TetherAnchor;
            }
        }

        public static Texture2D GlassReflection
        {
            get
            {
                if (s_GlassReflection != null)
                    return s_GlassReflection;
                s_GlassReflection = CreateGlassReflectionTexture();
                s_GlassReflection.hideFlags = HideFlags.DontSave;
                return s_GlassReflection;
            }
        }

        public static Sprite CreateRound()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Round",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            for (var y = 0; y < k_Size; y++)
            {
                for (var x = 0; x < k_Size; x++)
                {
                    var dx = x + 0.5f - k_Radius;
                    var dy = y + 0.5f - k_Radius;
                    var coverage = Mathf.Clamp01(k_Radius - Mathf.Sqrt(dx * dx + dy * dy) + 0.5f);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, new Vector4(k_Radius, k_Radius, k_Radius, k_Radius));
            sprite.name = "M3 Round";
            return sprite;
        }

        // Gives the image rounded corners of this radius in canvas units (dp), never more than half its
        // shorter side, so M3Theme.k_ShapeFull makes a pill or a circle.
        public static void Apply(Image image, float radius)
        {
            var size = image.rectTransform.rect.size;
            if (size.x <= 0f || size.y <= 0f)
            size = image.rectTransform.sizeDelta;
            var clamped = Mathf.Max(0.01f, Mathf.Min(radius, Mathf.Min(size.x, size.y) / 2f));
            image.sprite = Round;
            image.type = Image.Type.Sliced;
            image.fillCenter = true;
            // The canvas's reference pixels per unit (100) and the sprite's (100) cancel, so the corner,
            // k_Radius pixels of the sprite, is drawn k_Radius / multiplier units across.
            image.pixelsPerUnitMultiplier = PixelsPerUnitMultiplier(clamped);
        }

        public static float PixelsPerUnitMultiplier(float radius) => k_Radius / radius;

        // Analytical SDF VR headset / Cardboard goggles silhouette with filleted nose-bridge notch and dual eye cutouts.
        public static Sprite CreateVrGoggles()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 VR Goggles",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;
            var leftEye = new Vector2(-0.44f, 0.04f);
            var rightEye = new Vector2(0.44f, 0.04f);
            var noseA = new Vector2(0f, -0.60f);
            var noseB = new Vector2(0f, -0.36f);

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    var p = new Vector2(px, py);

                    var sdVisor = SdRoundedBox(p, new Vector2(0.86f, 0.54f), 0.22f);
                    var sdNose = SdCapsule(p, noseA, noseB, 0.18f);
                    var sdBody = SmoothMax(sdVisor, -sdNose, 0.08f);

                    var sdLeftEye = Vector2.Distance(p, leftEye) - 0.185f;
                    var sdRightEye = Vector2.Distance(p, rightEye) - 0.185f;
                    var sd = Mathf.Max(sdBody, -Mathf.Min(sdLeftEye, sdRightEye));

                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 VR Goggles";
            return sprite;
        }

        // Analytical SDF silhouette of the two classic stacked iOS Control Center toggle switches.
        public static Sprite CreateControlCenterSwitches()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Control Center",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;
            var halfBox = new Vector2(0.76f, 0.24f);
            const float radius = 0.24f;
            const float stroke = 0.095f;
            var topCenter = new Vector2(0f, 0.34f);
            var botCenter = new Vector2(0f, -0.34f);
            var topKnob = new Vector2(-0.48f, 0.34f);
            var botKnob = new Vector2(0.48f, -0.34f);

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    var p = new Vector2(px, py);

                    // Top switch: hollow pill outline + solid knob on the left.
                    var topPillSd = SdRoundedBox(p - topCenter, halfBox, radius);
                    var topOutline = Mathf.Max(topPillSd, -(topPillSd + stroke));
                    var topKnobSd = Vector2.Distance(p, topKnob) - 0.145f;
                    var topSd = Mathf.Min(topOutline, topKnobSd);

                    // Bottom switch: filled pill + circular knob cutout on the right.
                    var botPillSd = SdRoundedBox(p - botCenter, halfBox, radius);
                    var botKnobCutout = Vector2.Distance(p, botKnob) - 0.145f;
                    var botSd = Mathf.Max(botPillSd, -botKnobCutout);

                    var sd = Mathf.Min(topSd, botSd);
                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 Control Center";
            return sprite;
        }

        // Analytical SDF silhouette of an airplane for Travel Mode toggle tiles.
        public static Sprite CreateTravelPlane()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Travel Plane",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;
            const float cos45 = 0.70710678f;
            const float sin45 = 0.70710678f;

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    // Rotate -45 deg into airplane forward (+Y) axis.
                    var ax = px * cos45 - py * sin45;
                    var ay = px * sin45 + py * cos45;
                    var p = new Vector2(ax, ay);

                    var body = SdCapsule(p, new Vector2(0f, -0.58f), new Vector2(0f, 0.62f), 0.11f);
                    var wingLeft = SdCapsule(p, new Vector2(-0.04f, 0.18f), new Vector2(-0.74f, -0.22f), 0.11f);
                    var wingRight = SdCapsule(p, new Vector2(0.04f, 0.18f), new Vector2(0.74f, -0.22f), 0.11f);
                    var tailLeft = SdCapsule(p, new Vector2(-0.02f, -0.40f), new Vector2(-0.34f, -0.62f), 0.08f);
                    var tailRight = SdCapsule(p, new Vector2(0.02f, -0.40f), new Vector2(0.34f, -0.62f), 0.08f);

                    var sd = Mathf.Min(body, Mathf.Min(Mathf.Min(wingLeft, wingRight), Mathf.Min(tailLeft, tailRight)));
                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 Travel Plane";
            return sprite;
        }

        // Analytical SDF silhouette of a front-view car for Travel Mode toggle tiles.
        public static Sprite CreateTravelCar()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Travel Car",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    var p = new Vector2(px, py);

                    var chassis = SdRoundedBox(p - new Vector2(0f, -0.14f), new Vector2(0.70f, 0.24f), 0.14f);
                    // Tapered cabin roof.
                    var cabinQ = new Vector2(Mathf.Abs(px) + 0.14f * Mathf.Clamp01((py - 0.04f) * 2.2f), py - 0.24f);
                    var cabin = SdRoundedBox(cabinQ, new Vector2(0.54f, 0.22f), 0.12f);
                    var leftWheel = SdRoundedBox(p - new Vector2(-0.46f, -0.44f), new Vector2(0.14f, 0.16f), 0.07f);
                    var rightWheel = SdRoundedBox(p - new Vector2(0.46f, -0.44f), new Vector2(0.14f, 0.16f), 0.07f);
                    var body = Mathf.Min(Mathf.Min(chassis, cabin), Mathf.Min(leftWheel, rightWheel));

                    // Cutouts for windshield and left/right circular headlights.
                    var wQ = new Vector2(Mathf.Abs(px) + 0.10f * Mathf.Clamp01((py - 0.08f) * 2.4f), py - 0.22f);
                    var windshield = SdRoundedBox(wQ, new Vector2(0.42f, 0.13f), 0.06f);
                    var leftLight = Vector2.Distance(p, new Vector2(-0.44f, -0.14f)) - 0.095f;
                    var rightLight = Vector2.Distance(p, new Vector2(0.44f, -0.14f)) - 0.095f;
                    var cutouts = Mathf.Min(windshield, Mathf.Min(leftLight, rightLight));

                    var sd = Mathf.Max(body, -cutouts);
                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 Travel Car";
            return sprite;
        }

        // Analytical SDF concentric record icon (outer ring + solid center dot) for Screen Recording toggle.
        public static Sprite CreateScreenRecord()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Screen Record",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    var r = Mathf.Sqrt(px * px + py * py);
                    var outerRing = Mathf.Abs(r - 0.72f) - 0.085f;
                    var innerDot = r - 0.42f;
                    var sd = Mathf.Min(outerRing, innerDot);
                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 Screen Record";
            return sprite;
        }

        // Analytical SDF 6-branch symmetrical snowflake for Thermal Cooling toggle.
        public static Sprite CreateSnowflake()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Snowflake",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;
            const float sector = Mathf.PI / 3f;

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    var r = Mathf.Sqrt(px * px + py * py);
                    var angle = Mathf.Atan2(py, px);
                    var folded = Mathf.Abs(Mathf.Repeat(angle + sector * 0.5f, sector) - sector * 0.5f);
                    var fp = new Vector2(r * Mathf.Cos(folded), r * Mathf.Sin(folded));

                    var stem = SdCapsule(fp, Vector2.zero, new Vector2(0.78f, 0f), 0.068f);
                    var tipBranch = SdCapsule(fp, new Vector2(0.46f, 0f), new Vector2(0.68f, 0.22f), 0.056f);
                    var midBranch = SdCapsule(fp, new Vector2(0.26f, 0f), new Vector2(0.42f, 0.16f), 0.048f);
                    var centerHub = r - 0.12f;

                    var sd = Mathf.Min(Mathf.Min(stem, tipBranch), Mathf.Min(midBranch, centerHub));
                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 Snowflake";
            return sprite;
        }

        // Analytical SDF battery outline + centered plus sign for Battery Saver toggle.
        public static Sprite CreateBatterySaver()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Battery Saver",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    var p = new Vector2(px, py);

                    var outerBody = SdRoundedBox(p - new Vector2(0f, -0.05f), new Vector2(0.42f, 0.68f), 0.14f);
                    var bodyRing = Mathf.Abs(outerBody) - 0.068f;
                    var cap = SdRoundedBox(p - new Vector2(0f, 0.72f), new Vector2(0.18f, 0.09f), 0.05f);
                    var plusH = SdCapsule(p - new Vector2(0f, -0.05f), new Vector2(-0.18f, 0f), new Vector2(0.18f, 0f), 0.068f);
                    var plusV = SdCapsule(p - new Vector2(0f, -0.05f), new Vector2(0f, -0.18f), new Vector2(0f, 0.18f), 0.068f);

                    var sd = Mathf.Min(Mathf.Min(bodyRing, cap), Mathf.Min(plusH, plusV));
                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 Battery Saver";
            return sprite;
        }

        // Analytical SDF optical prism / dual-lens focus symbol for Chromatic Aberration Fix toggle.
        public static Sprite CreateChromaticFix()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Chromatic Fix",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    var p = new Vector2(px, py);

                    // Crisp convex lens outline + centered sharp crosshair star representing aligned RGB focus.
                    var dL = Vector2.Distance(p, new Vector2(0.42f, 0f)) - 0.86f;
                    var dR = Vector2.Distance(p, new Vector2(-0.42f, 0f)) - 0.86f;
                    var lensInterior = Mathf.Max(dL, dR);
                    var lensRing = Mathf.Abs(lensInterior) - 0.068f;
                    var hBar = SdCapsule(p, new Vector2(-0.24f, 0f), new Vector2(0.24f, 0f), 0.055f);
                    var vBar = SdCapsule(p, new Vector2(0f, -0.24f), new Vector2(0f, 0.24f), 0.055f);
                    var centerDot = p.magnitude - 0.12f;

                    var sd = Mathf.Min(lensRing, Mathf.Min(hBar, Mathf.Min(vBar, centerDot)));
                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 Chromatic Fix";
            return sprite;
        }

        // Analytical SDF visionOS-style rounded folder silhouette with top-left tab and subtle fold seam.
        public static Sprite CreateFolder()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, true)
            {
                name = "M3 Folder",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            var pxSize = 2f / k_Size;

            for (var y = 0; y < k_Size; y++)
            {
                var py = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var px = (x + 0.5f) / k_Size * 2f - 1f;
                    var p = new Vector2(px, py);

                    var body = SdRoundedBox(p - new Vector2(0f, -0.09f), new Vector2(0.72f, 0.48f), 0.16f);
                    var tab = SdRoundedBox(p - new Vector2(-0.34f, 0.34f), new Vector2(0.36f, 0.22f), 0.11f);
                    var shape = Mathf.Min(body, tab);
                    var seam = SdCapsule(p - new Vector2(0f, 0.20f), new Vector2(-0.56f, 0f), new Vector2(0.56f, 0f), 0.028f);
                    var sd = Mathf.Max(shape, -seam);
                    var coverage = Mathf.Clamp01(0.5f - sd / pxSize);
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(coverage * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, k_Size, k_Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = "M3 Folder";
            return sprite;
        }

        static float SdRoundedBox(Vector2 p, Vector2 halfSize, float radius)
        {
            var q = new Vector2(Mathf.Abs(p.x) - (halfSize.x - radius), Mathf.Abs(p.y) - (halfSize.y - radius));
            return new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - radius;
        }

        static float SdCapsule(Vector2 p, Vector2 a, Vector2 b, float radius)
        {
            var pa = p - a;
            var ba = b - a;
            var denom = Vector2.Dot(ba, ba);
            var h = denom > 1e-6f ? Mathf.Clamp01(Vector2.Dot(pa, ba) / denom) : 0f;
            return (pa - ba * h).magnitude - radius;
        }

        static float SmoothMax(float a, float b, float k)
        {
            var h = Mathf.Clamp01(0.5f - 0.5f * (a - b) / Mathf.Max(k, 1e-5f));
            return Mathf.Lerp(a, b, h) + k * h * (1f - h);
        }

        // Soft black oval radial falloff texture for zero-cost floor blob shadows under spatial windows.
        public static Texture2D CreateBlobShadowTexture()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, false)
            {
                name = "M3 Blob Shadow",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            for (var y = 0; y < k_Size; y++)
            {
                var ny = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var nx = (x + 0.5f) / k_Size * 2f - 1f;
                    var r = Mathf.Sqrt(nx * nx + ny * ny);
                    var t = Mathf.Clamp01(1f - r);
                    var smooth = t * t * (3f - 2f * t);
                    var alpha = smooth * Mathf.Exp(-1.10f * r * r);
                    pixels[y * k_Size + x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture;
        }

        // Seamless periodic diagonal reflection streaks for 2D UV-shifted fake glass glint.
        public static Texture2D CreateGlassReflectionTexture()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, false)
            {
                name = "M3 Glass Reflection",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            for (var y = 0; y < k_Size; y++)
            {
                var v = (y + 0.5f) / k_Size;
                for (var x = 0; x < k_Size; x++)
                {
                    var u = (x + 0.5f) / k_Size;
                    var d = (u + v) % 1f;
                    var p1 = WrappedDist(d, 0.28f);
                    var p2 = WrappedDist(d, 0.54f);
                    var primary = Mathf.Exp(-p1 * p1 / (2f * 0.11f * 0.11f)) * 0.85f;
                    var secondary = Mathf.Exp(-p2 * p2 / (2f * 0.032f * 0.032f)) * 0.42f;
                    var val = Mathf.Clamp01(primary + secondary);
                    var b = (byte)Mathf.RoundToInt(val * 255f);
                    pixels[y * k_Size + x] = new Color32(b, b, b, b);
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture;
        }

        static float WrappedDist(float a, float b)
        {
            var diff = Mathf.Abs(a - b);
            return Mathf.Min(diff, 1f - diff);
        }

        // Translucent vertical silk thread connecting floating windows downward to their floor shadow.
        public static Texture2D CreateSilkTetherTexture()
        {
            const int width = 64;
            const int height = 256;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "M3 Silk Tether",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[width * height];
            for (var y = 0; y < height; y++)
            {
                var v = (y + 0.5f) / height;
                var bottomFade = SmoothStep(0.0f, 0.035f, v);
                var topFade = 1f - SmoothStep(0.86f, 1.0f, v);
                var verticalShade = Mathf.Lerp(1.0f, 0.72f, v);
                for (var x = 0; x < width; x++)
                {
                    var u = (x + 0.5f) / width;
                    var dx = Mathf.Abs(u * 2f - 1f);
                    var core = Mathf.Exp(-26f * dx * dx);
                    var halo = 0.24f * Mathf.Exp(-5.0f * dx * dx);
                    var edgeClamp = Mathf.Clamp01((1f - dx) * 3f);
                    var alpha = (core + halo) * edgeClamp * bottomFade * topFade * verticalShade;
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture;
        }

        // Delicate floor anchor dot + concentric halo where the silk tether meets the blob shadow center.
        public static Texture2D CreateTetherAnchorTexture()
        {
            var texture = new Texture2D(k_Size, k_Size, TextureFormat.RGBA32, false)
            {
                name = "M3 Tether Anchor",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color32[k_Size * k_Size];
            for (var y = 0; y < k_Size; y++)
            {
                var ny = (y + 0.5f) / k_Size * 2f - 1f;
                for (var x = 0; x < k_Size; x++)
                {
                    var nx = (x + 0.5f) / k_Size * 2f - 1f;
                    var r = Mathf.Sqrt(nx * nx + ny * ny);
                    var dot = Mathf.Exp(-34f * r * r);
                    var ring = 0.42f * Mathf.Exp(-Mathf.Pow((r - 0.56f) / 0.095f, 2f));
                    var pool = 0.16f * Mathf.Exp(-4.5f * r * r);
                    var edgeClamp = Mathf.Clamp01((1f - r) * 4f);
                    var alpha = (dot + ring + pool) * edgeClamp;
                    pixels[y * k_Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false);
            return texture;
        }

        static float SmoothStep(float edge0, float edge1, float x)
        {
            var t = Mathf.Clamp01((x - edge0) / Mathf.Max(1e-5f, edge1 - edge0));
            return t * t * (3f - 2f * t);
        }
    }
}
