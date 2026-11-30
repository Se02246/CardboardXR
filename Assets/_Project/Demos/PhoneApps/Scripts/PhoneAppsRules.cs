using System;
using System.Collections.Generic;
using UnityEngine;

namespace CardboardXR.Demos.PhoneApps
{
    public enum PhoneAppAspectRatio
    {
        Ratio16x9 = 0,
        Ratio3x4 = 1,
        Ratio4x3 = 2,
        Ratio9x16 = 3,
    }

    // Pure layout, orientation, coordinate-mapping, and sorting rules for Shizuku phone app windows.
    public static class PhoneAppsRules
    {
        public const int AspectBit16x9 = 1 << 0;
        public const int AspectBit3x4 = 1 << 1;
        public const int AspectBit4x3 = 1 << 2;
        public const int AspectBit9x16 = 1 << 3;
        public const int AllAspectsMask = AspectBit16x9 | AspectBit3x4 | AspectBit4x3 | AspectBit9x16;
        public const int PortraitOnlyMask = AspectBit3x4 | AspectBit9x16;
        public const int LandscapeOnlyMask = AspectBit16x9 | AspectBit4x3;
        public const int MaxWindows = 3;

        public static bool ShouldPromptReplaceWindow(int openCount, bool targetAlreadyOpen, bool unlimited = false) =>
            !unlimited && !targetAlreadyOpen && openCount >= MaxWindows;

        public static string FormatOpenCountBadge(int openCount, bool unlimited) =>
            unlimited ? $"{openCount} / ∞ aperte" : $"{openCount} / {MaxWindows} aperte";
        public const int AppsPerPage = 12;
        public const int MaxBufferBytes = 1280 * 720 * 4;
        public const float FullscreenExitShowPitchDeg = 46f;
        public const float FullscreenExitHidePitchDeg = 34f;
        public const float FullscreenExitButtonPitchDeg = 58f;
        public const float FullscreenExitButtonDistance = 1.15f;
        public const float FullscreenCaptureInterval = 1f / 30f;

        public static readonly Vector2 VrFullscreenTapPoint = new(0.25f, 0.50f);

        public static readonly Vector2 PortraitPanelSize = new(424f, 796f);
        public static readonly Vector2 PortraitScreenSize = new(400f, 772f);
        public static readonly Vector2 LandscapePanelSize = new(984f, 564f);
        public static readonly Vector2 LandscapeScreenSize = new(960f, 540f);

        static readonly Dictionary<string, int> s_FeaturedRanks = new()
        {
            ["com.android.chrome"] = 0,
            ["com.zhiliaoapp.musically"] = 1,
            ["com.ss.android.ugc.trill"] = 2,
            ["com.whatsapp"] = 3,
            ["com.instagram.android"] = 4,
            ["com.google.android.youtube"] = 5,
            ["com.spotify.music"] = 6,
            ["org.telegram.messenger"] = 7,
            ["com.twitter.android"] = 8,
            ["com.reddit.frontpage"] = 9,
            ["com.google.android.gm"] = 10,
            ["com.google.android.apps.maps"] = 11,
            ["com.discord"] = 12,
            ["com.google.android.apps.photos"] = 13,
            ["com.android.settings"] = 14,
        };

        public static Vector2 PanelSize(bool landscape) => PanelSize(landscape ? PhoneAppAspectRatio.Ratio16x9 : PhoneAppAspectRatio.Ratio9x16);

        public static Vector2 PanelSize(PhoneAppAspectRatio aspect) => ScreenSize(aspect) + new Vector2(24f, 24f);

        public static Vector2 ScreenSize(bool landscape) => ScreenSize(landscape ? PhoneAppAspectRatio.Ratio16x9 : PhoneAppAspectRatio.Ratio9x16);

        public static Vector2 ScreenSize(PhoneAppAspectRatio aspect) => aspect switch
        {
            PhoneAppAspectRatio.Ratio16x9 => new Vector2(960f, 540f),
            PhoneAppAspectRatio.Ratio3x4 => new Vector2(564f, 752f),
            PhoneAppAspectRatio.Ratio4x3 => new Vector2(768f, 576f),
            _ => new Vector2(405f, 720f),
        };

        public static float TopBarWidth(bool landscape) => TopBarWidth(landscape ? PhoneAppAspectRatio.Ratio16x9 : PhoneAppAspectRatio.Ratio9x16);

        public static float TopBarWidth(PhoneAppAspectRatio aspect) => aspect switch
        {
            PhoneAppAspectRatio.Ratio16x9 => 820f,
            PhoneAppAspectRatio.Ratio4x3 => 720f,
            PhoneAppAspectRatio.Ratio3x4 => 540f,
            _ => 420f,
        };

        public static bool ShouldShowFullscreenExit(bool currentlyShown, float pitchDownDeg) =>
            currentlyShown
                ? pitchDownDeg >= FullscreenExitHidePitchDeg
                : pitchDownDeg >= FullscreenExitShowPitchDeg;

        public static float TopBarY(bool landscape) => TopBarY(landscape ? PhoneAppAspectRatio.Ratio16x9 : PhoneAppAspectRatio.Ratio9x16);

        public static float TopBarY(PhoneAppAspectRatio aspect) => PanelSize(aspect).y * 0.5f + 38f;

        public static Vector2Int DisplaySize(bool landscape) => DisplaySize(landscape ? PhoneAppAspectRatio.Ratio16x9 : PhoneAppAspectRatio.Ratio9x16);

        public static Vector2Int DisplaySize(PhoneAppAspectRatio aspect) => aspect switch
        {
            PhoneAppAspectRatio.Ratio16x9 => new Vector2Int(1280, 720),
            PhoneAppAspectRatio.Ratio3x4 => new Vector2Int(672, 896),
            PhoneAppAspectRatio.Ratio4x3 => new Vector2Int(1024, 768),
            _ => new Vector2Int(432, 768),
        };

        public static bool IsLandscapeAspect(PhoneAppAspectRatio aspect) =>
            aspect == PhoneAppAspectRatio.Ratio16x9 || aspect == PhoneAppAspectRatio.Ratio4x3;

        public static string AspectLabel(PhoneAppAspectRatio aspect) => aspect switch
        {
            PhoneAppAspectRatio.Ratio16x9 => "16:9",
            PhoneAppAspectRatio.Ratio3x4 => "3:4",
            PhoneAppAspectRatio.Ratio4x3 => "4:3",
            _ => "9:16",
        };

        public static bool IsAspectSupported(PhoneAppAspectRatio aspect, int supportedMask) =>
            (supportedMask & (1 << (int)aspect)) != 0;

        public static int CountSupportedAspects(int supportedMask)
        {
            var masked = supportedMask & AllAspectsMask;
            var count = 0;
            for (var i = 0; i < 4; i++)
            {
                if ((masked & (1 << i)) != 0)
                    count++;
            }
            return count;
        }

        public static PhoneAppAspectRatio DefaultInitialAspect(int supportedMask)
        {
            var masked = supportedMask & AllAspectsMask;
            if ((masked & AspectBit16x9) != 0) return PhoneAppAspectRatio.Ratio16x9;
            if ((masked & AspectBit4x3) != 0) return PhoneAppAspectRatio.Ratio4x3;
            if ((masked & AspectBit9x16) != 0) return PhoneAppAspectRatio.Ratio9x16;
            if ((masked & AspectBit3x4) != 0) return PhoneAppAspectRatio.Ratio3x4;
            return PhoneAppAspectRatio.Ratio9x16;
        }

        public static PhoneAppAspectRatio NextSupportedAspect(PhoneAppAspectRatio current, int supportedMask)
        {
            var masked = supportedMask & AllAspectsMask;
            if (masked == 0)
                return current;
            var cur = (int)current;
            for (var step = 1; step <= 4; step++)
            {
                var candidate = (PhoneAppAspectRatio)((cur + step) % 4);
                if (IsAspectSupported(candidate, masked))
                    return candidate;
            }
            return current;
        }

        // Android ActivityInfo.SCREEN_ORIENTATION_* values that strictly lock an app to portrait.
        public static bool IsPortraitOnlyAndroidOrientation(int androidScreenOrientation) =>
            androidScreenOrientation is 1 or 7 or 9 or 12;

        // Android ActivityInfo.SCREEN_ORIENTATION_* values that strictly lock an app to landscape.
        public static bool IsLandscapeOnlyAndroidOrientation(int androidScreenOrientation) =>
            androidScreenOrientation is 0 or 6 or 8 or 11;

        public static int ComputeSupportedAspectMask(int androidScreenOrientation, float minAspectRatio, float maxAspectRatio,
            bool resizeable)
        {
            var mask = AllAspectsMask;
            if (IsPortraitOnlyAndroidOrientation(androidScreenOrientation))
            {
                mask &= ~(AspectBit16x9 | AspectBit4x3);
                if (!resizeable)
                    mask &= ~AspectBit3x4;
            }
            else if (IsLandscapeOnlyAndroidOrientation(androidScreenOrientation))
            {
                mask &= ~(AspectBit3x4 | AspectBit9x16);
                if (!resizeable)
                    mask &= ~AspectBit4x3;
            }

            if (maxAspectRatio > 0.01f && maxAspectRatio < 1.65f)
            {
                var without169 = mask & ~(AspectBit16x9 | AspectBit9x16);
                if (without169 != 0)
                    mask = without169;
            }
            if (minAspectRatio > 0.01f && minAspectRatio > 1.45f)
            {
                var without43 = mask & ~(AspectBit4x3 | AspectBit3x4);
                if (without43 != 0)
                    mask = without43;
            }

            return mask != 0 ? mask : AspectBit9x16;
        }

        // Opens in zoomed-out tablet landscape whenever the app supports it; portrait-only apps open vertically.
        public static bool DefaultInitialLandscape(bool supportsLandscape) => supportsLandscape;

        // Icon shown on the view-mode button: shows the target mode to switch into.
        public static string ViewModeToggleIcon(bool isLandscape) => isLandscape ? "smartphone" : "tablet";

        // Editor preview fallback capability for apps known to be portrait-only on phones.
        public static bool DefaultSupportsLandscapeInEditor(string packageName) =>
            packageName is not ("com.zhiliaoapp.musically" or "com.ss.android.ugc.trill" or "com.instagram.android");

        public static int DefaultSupportedAspectMaskInEditor(string packageName) =>
            DefaultSupportsLandscapeInEditor(packageName) ? AllAspectsMask : PortraitOnlyMask;

        // Converts a local point on a centered RectTransform into normalized Android display
        // coordinates (u: 0 left to 1 right, v: 0 top to 1 bottom).
        public static Vector2 RectToNormalized(Rect rect, Vector2 localPoint)
        {
            if (rect.width <= 0f || rect.height <= 0f)
                return new Vector2(0.5f, 0.5f);
            var u = Mathf.Clamp01((localPoint.x - rect.xMin) / rect.width);
            var v = Mathf.Clamp01(1f - (localPoint.y - rect.yMin) / rect.height);
            return new Vector2(u, v);
        }

        // Places up to 3 windows clearly around the centered launcher without occlusion.
        public static float WindowSlotYaw(int index) => index switch
        {
            0 => 34f,
            1 => -34f,
            2 => 58f,
            _ => 0f,
        };

        public const float RecenterGapDeg = 5.5f;

        public static float ComputeAngularWidthDeg(float worldWidthMeters, float distanceMeters)
        {
            var d = Mathf.Max(0.4f, distanceMeters);
            return 2f * Mathf.Atan2(Mathf.Max(0f, worldWidthMeters) * 0.5f, d) * Mathf.Rad2Deg;
        }

        // Distributes N windows in an ordered left-to-right arc directly in front of the user without overlap.
        public static float[] ComputeOrderedRecenterYaws(IReadOnlyList<float> angularWidthsDeg, float gapDeg = RecenterGapDeg)
        {
            if (angularWidthsDeg == null || angularWidthsDeg.Count == 0)
                return Array.Empty<float>();

            var count = angularWidthsDeg.Count;
            var yaws = new float[count];
            var gap = Mathf.Max(0f, gapDeg);
            var totalSpan = gap * (count - 1);
            for (var i = 0; i < count; i++)
                totalSpan += Mathf.Max(0f, angularWidthsDeg[i]);

            var cursor = -totalSpan * 0.5f;
            for (var i = 0; i < count; i++)
            {
                var w = Mathf.Max(0f, angularWidthsDeg[i]);
                yaws[i] = cursor + w * 0.5f;
                cursor += w + gap;
            }
            return yaws;
        }

        public static int PageCount(int totalApps, int perPage = AppsPerPage)
        {
            if (perPage <= 0 || totalApps <= 0)
                return 1;
            return (totalApps + perPage - 1) / perPage;
        }

        public static int ClampPage(int page, int totalApps, int perPage = AppsPerPage)
        {
            var max = PageCount(totalApps, perPage) - 1;
            return Mathf.Clamp(page, 0, max);
        }

        public static int FeaturedPriority(string packageName)
        {
            if (string.IsNullOrEmpty(packageName))
                return int.MaxValue;
            return s_FeaturedRanks.TryGetValue(packageName, out var rank) ? rank : int.MaxValue;
        }

        public static string Initials(string label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return "AP";
            var parts = label.Trim().Split(new[] { ' ', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return (char.ToUpperInvariant(parts[0][0]).ToString() + char.ToUpperInvariant(parts[1][0]));
            var word = parts[0];
            return word.Length >= 2
                ? word.Substring(0, 2).ToUpperInvariant()
                : word.ToUpperInvariant();
        }

        public static float CaptureIntervalForWindowCount(int windowCount) => windowCount switch
        {
            <= 1 => 1f / 24f,
            2 => 1f / 18f,
            3 => 1f / 14f,
            <= 5 => 1f / 10f,
            _ => 1f / 8f,
        };
    }
}
