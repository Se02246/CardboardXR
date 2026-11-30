using System.Collections.Generic;
using CardboardXR.Stereo;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEngine;

namespace CardboardXR.Demos.PhoneApps.Tests
{
    public class PhoneAppsTests
    {
        [Test]
        public void DefaultPortraitDimensionsAreTallerThanWide()
        {
            var panel = PhoneAppsRules.PanelSize(landscape: false);
            var screen = PhoneAppsRules.ScreenSize(landscape: false);
            var display = PhoneAppsRules.DisplaySize(landscape: false);

            Assert.Greater(panel.y, panel.x);
            Assert.Greater(screen.y, screen.x);
            Assert.Greater(display.y, display.x);
            Assert.Less(screen.x, panel.x);
            Assert.Less(screen.y, panel.y);
        }

        [Test]
        public void LandscapeDimensionsAreWiderThanTallAndFitDirectBuffer()
        {
            var panel = PhoneAppsRules.PanelSize(landscape: true);
            var screen = PhoneAppsRules.ScreenSize(landscape: true);
            var displayPortrait = PhoneAppsRules.DisplaySize(landscape: false);
            var displayLandscape = PhoneAppsRules.DisplaySize(landscape: true);

            Assert.Greater(panel.x, panel.y);
            Assert.Greater(screen.x, screen.y);
            Assert.Greater(displayLandscape.x, displayLandscape.y);

            Assert.LessOrEqual(displayPortrait.x * displayPortrait.y * 4, PhoneAppsRules.MaxBufferBytes);
            Assert.LessOrEqual(displayLandscape.x * displayLandscape.y * 4, PhoneAppsRules.MaxBufferBytes);
        }

        [Test]
        public void TopBarClearsTopEdgeInBothOrientations()
        {
            Assert.Greater(PhoneAppsRules.TopBarY(false) - 28f, PhoneAppsRules.PanelSize(false).y * 0.5f);
            Assert.Greater(PhoneAppsRules.TopBarY(true) - 28f, PhoneAppsRules.PanelSize(true).y * 0.5f);
        }

        [Test]
        public void RectToNormalizedMapsCornersAndClamps()
        {
            var rect = new Rect(-200f, -386f, 400f, 772f);

            var topLeft = PhoneAppsRules.RectToNormalized(rect, new Vector2(-200f, 386f));
            var center = PhoneAppsRules.RectToNormalized(rect, Vector2.zero);
            var bottomRight = PhoneAppsRules.RectToNormalized(rect, new Vector2(200f, -386f));
            var clamped = PhoneAppsRules.RectToNormalized(rect, new Vector2(-999f, 999f));

            Assert.AreEqual(0f, topLeft.x, 1e-4f);
            Assert.AreEqual(0f, topLeft.y, 1e-4f);
            Assert.AreEqual(0.5f, center.x, 1e-4f);
            Assert.AreEqual(0.5f, center.y, 1e-4f);
            Assert.AreEqual(1f, bottomRight.x, 1e-4f);
            Assert.AreEqual(1f, bottomRight.y, 1e-4f);
            Assert.AreEqual(0f, clamped.x, 1e-4f);
            Assert.AreEqual(0f, clamped.y, 1e-4f);
        }

        [Test]
        public void WindowSlotYawsAreDistinctAndClearCenterLauncher()
        {
            var y0 = PhoneAppsRules.WindowSlotYaw(0);
            var y1 = PhoneAppsRules.WindowSlotYaw(1);
            var y2 = PhoneAppsRules.WindowSlotYaw(2);

            Assert.AreNotEqual(0f, y0);
            Assert.AreNotEqual(0f, y1);
            Assert.AreNotEqual(y0, y1);
            Assert.AreNotEqual(y0, y2);
            Assert.AreNotEqual(y1, y2);
            Assert.GreaterOrEqual(Mathf.Abs(y0), 28f);
            Assert.GreaterOrEqual(Mathf.Abs(y1), 28f);
        }

        [Test]
        public void PaginationCountsAndClampsSafely()
        {
            Assert.AreEqual(1, PhoneAppsRules.PageCount(0));
            Assert.AreEqual(1, PhoneAppsRules.PageCount(1));
            Assert.AreEqual(1, PhoneAppsRules.PageCount(12));
            Assert.AreEqual(2, PhoneAppsRules.PageCount(13));
            Assert.AreEqual(4, PhoneAppsRules.PageCount(37));

            Assert.AreEqual(0, PhoneAppsRules.ClampPage(-3, 25));
            Assert.AreEqual(2, PhoneAppsRules.ClampPage(2, 25));
            Assert.AreEqual(2, PhoneAppsRules.ClampPage(99, 25));
            Assert.AreEqual(0, PhoneAppsRules.ClampPage(5, 0));
        }

        [Test]
        public void FeaturedPriorityRanksPopularAppsAheadOfOthers()
        {
            Assert.Less(PhoneAppsRules.FeaturedPriority("com.android.chrome"), PhoneAppsRules.FeaturedPriority("com.example.unknown"));
            Assert.Less(PhoneAppsRules.FeaturedPriority("com.zhiliaoapp.musically"), PhoneAppsRules.FeaturedPriority("com.example.unknown"));
            Assert.Less(PhoneAppsRules.FeaturedPriority("com.whatsapp"), PhoneAppsRules.FeaturedPriority("com.example.unknown"));
        }

        [Test]
        public void InitialsFormatsLabelsCleanly()
        {
            Assert.AreEqual("CH", PhoneAppsRules.Initials("Chrome"));
            Assert.AreEqual("GP", PhoneAppsRules.Initials("Google Photos"));
            Assert.AreEqual("X", PhoneAppsRules.Initials("X"));
            Assert.AreEqual("AP", PhoneAppsRules.Initials(""));
        }

        [Test]
        public void PhoneAppsIsRegisteredAsConcurrentWindowedApp()
        {
            var entry = new DemoCatalog.Entry { Id = "phoneapps", Title = "App Telefono" };
            Assert.IsTrue(DemoManager.IsWindowedApp(entry));
        }

        [Test]
        public void ShortcutStoreRoundTripsStarredAppsAndDeduplicates()
        {
            var input = new List<StarredPhoneApp>
            {
                new() { PackageName = "com.android.chrome", ActivityName = "Main", Label = "Chrome", ColorRgb = 0x1A73E8 },
                new() { PackageName = "com.whatsapp", ActivityName = "", Label = "WhatsApp", ColorRgb = 0x25D366 },
            };

            var serialized = PhoneAppShortcutStore.Serialize(input);
            var restored = PhoneAppShortcutStore.Deserialize(serialized + "\n" + serialized + "\nbadline");

            Assert.AreEqual(2, restored.Count);
            Assert.AreEqual("com.android.chrome", restored[0].PackageName);
            Assert.AreEqual("Main", restored[0].ActivityName);
            Assert.AreEqual("Chrome", restored[0].Label);
            Assert.AreEqual(0x1A73E8, restored[0].ColorRgb);
            Assert.AreEqual("com.whatsapp", restored[1].PackageName);
            Assert.AreEqual("phoneapp:com.whatsapp", restored[1].ItemId);
        }

        [Test]
        public void AppLibraryOrderAppliesSavedCsvRemovesObsoleteAndAppendsNew()
        {
            var defaults = new[] { "lobby", "browser", "video", "phoneapp:com.whatsapp" };
            var ordered = AppLibrary.ApplySavedOrder(defaults, "phoneapp:com.whatsapp,sandbox,browser,rush");

            CollectionAssert.AreEqual(new[] { "phoneapp:com.whatsapp", "browser", "lobby", "video" }, ordered);
        }

        [Test]
        public void MoveItemShiftsEntriesAndRejectsOutOfBounds()
        {
            var items = new List<string> { "a", "b", "c", "d" };

            Assert.IsFalse(AppLibrary.MoveItem(items, 0, -1));
            Assert.IsFalse(AppLibrary.MoveItem(items, 3, 1));
            Assert.IsTrue(AppLibrary.MoveItem(items, 1, 1));
            CollectionAssert.AreEqual(new[] { "a", "c", "b", "d" }, items);
            Assert.IsTrue(AppLibrary.MoveItem(items, 2, -2));
            CollectionAssert.AreEqual(new[] { "b", "a", "c", "d" }, items);
        }

        [Test]
        public void FullscreenExitLookDownHysteresis_ShowsAndHidesCleanly()
        {
            Assert.IsFalse(PhoneAppsRules.ShouldShowFullscreenExit(false, 30f));
            Assert.IsFalse(PhoneAppsRules.ShouldShowFullscreenExit(false, 45f));
            Assert.IsTrue(PhoneAppsRules.ShouldShowFullscreenExit(false, 46f));

            // Hysteresis band keeps the button open between 34 and 46 deg once shown.
            Assert.IsTrue(PhoneAppsRules.ShouldShowFullscreenExit(true, 40f));
            Assert.IsTrue(PhoneAppsRules.ShouldShowFullscreenExit(true, 34f));
            Assert.IsFalse(PhoneAppsRules.ShouldShowFullscreenExit(true, 33f));
        }

        [Test]
        public void TopBarWidthFitsAllFourButtonsWithoutOverlap()
        {
            Assert.GreaterOrEqual(PhoneAppsRules.TopBarWidth(landscape: true), 748f);
            Assert.GreaterOrEqual(PhoneAppsRules.TopBarWidth(landscape: false), 420f);
            Assert.Less(PhoneAppsRules.VrFullscreenTapPoint.x, 0.45f);
            Assert.Greater(PhoneAppsRules.VrFullscreenTapPoint.x, 0.05f);
            Assert.AreEqual(0.5f, PhoneAppsRules.VrFullscreenTapPoint.y, 1e-4f);
        }

        [Test]
        public void ReplacePopupPromptsOnlyAtMaxCapacityForNewPackage()
        {
            Assert.IsFalse(PhoneAppsRules.ShouldPromptReplaceWindow(0, targetAlreadyOpen: false));
            Assert.IsFalse(PhoneAppsRules.ShouldPromptReplaceWindow(2, targetAlreadyOpen: false));
            Assert.IsTrue(PhoneAppsRules.ShouldPromptReplaceWindow(3, targetAlreadyOpen: false));
            Assert.IsFalse(PhoneAppsRules.ShouldPromptReplaceWindow(3, targetAlreadyOpen: true));
        }

        [Test]
        public void DirectLaunchPackageRejectsEmptyAndDispatchesTrimmedPackage()
        {
            var prevHandler = PhoneAppShortcutStore.DirectLaunchHandler;
            var prevPending = PhoneAppShortcutStore.PendingDirectLaunch;
            try
            {
                PhoneAppShortcutStore.DirectLaunchHandler = null;
                PhoneAppShortcutStore.PendingDirectLaunch = null;

                Assert.IsFalse(PhoneAppShortcutStore.LaunchPackage(null, ""));
                Assert.IsFalse(PhoneAppShortcutStore.LaunchPackage(null, "com.whatsapp", "WhatsApp"));

                StarredPhoneApp? received = null;
                PhoneAppShortcutStore.DirectLaunchHandler = app => { received = app; return true; };

                Assert.IsTrue(PhoneAppShortcutStore.LaunchPackage(null, " com.whatsapp ", "WhatsApp"));
                Assert.IsTrue(received.HasValue);
                Assert.AreEqual("com.whatsapp", received.Value.PackageName);
                Assert.AreEqual("WhatsApp", received.Value.Label);
            }
            finally
            {
                PhoneAppShortcutStore.DirectLaunchHandler = prevHandler;
                PhoneAppShortcutStore.PendingDirectLaunch = prevPending;
            }
        }

        [Test]
        public void VrBrowserRouterNormalizesUrlAndRoutesInsideVr()
        {
            var prevHandler = PhoneAppShortcutStore.VrBrowserRouter.DirectOpenUrlHandler;
            var prevPending = PhoneAppShortcutStore.VrBrowserRouter.PendingUrl;
            try
            {
                PhoneAppShortcutStore.VrBrowserRouter.DirectOpenUrlHandler = null;
                PhoneAppShortcutStore.VrBrowserRouter.PendingUrl = null;

                Assert.IsFalse(PhoneAppShortcutStore.VrBrowserRouter.OpenUrl(null, ""));
                Assert.IsFalse(PhoneAppShortcutStore.VrBrowserRouter.OpenUrl(null, "   "));

                string opened = null;
                PhoneAppShortcutStore.VrBrowserRouter.DirectOpenUrlHandler = url => { opened = url; return true; };

                Assert.IsTrue(PhoneAppShortcutStore.VrBrowserRouter.OpenUrl(null, "sketchfab.com/settings/password"));
                Assert.AreEqual("https://sketchfab.com/settings/password", opened);
            }
            finally
            {
                PhoneAppShortcutStore.VrBrowserRouter.DirectOpenUrlHandler = prevHandler;
                PhoneAppShortcutStore.VrBrowserRouter.PendingUrl = prevPending;
            }
        }

        [Test]
        public void WidgetEntryIsRemovedFromWindowedCatalog()
        {
            Assert.IsFalse(DemoManager.IsWindowedApp(new DemoCatalog.Entry { Id = "widget" }));
        }

        [Test]
        public void TabletLandscapeDisplayQualifiesAsAndroidTabletAndFitsBuffer()
        {
            var display = PhoneAppsRules.DisplaySize(landscape: true);
            Assert.AreEqual(new Vector2Int(1280, 720), display);
            Assert.AreEqual(0, (display.x * 4) % 64, "Stride should remain 64-byte aligned");
            Assert.LessOrEqual(display.x * display.y * 4, PhoneAppsRules.MaxBufferBytes);

            // At 180 dpi (scale 1.125), 1280x720 yields sw640dp (>= 600dp tablet threshold).
            var smallestWidthDp = Mathf.Min(display.x, display.y) * 160f / 180f;
            Assert.GreaterOrEqual(smallestWidthDp, 600f);

            var panel = PhoneAppsRules.PanelSize(landscape: true);
            var screen = PhoneAppsRules.ScreenSize(landscape: true);
            Assert.AreEqual(16f / 9f, screen.x / screen.y, 1e-3f);
            Assert.Greater(panel.x, screen.x);
            Assert.Greater(panel.y, screen.y);
        }

        [Test]
        public void PortraitOnlyOrientationDetectionAndViewModeToggleRules()
        {
            // Android ActivityInfo.SCREEN_ORIENTATION_PORTRAIT(1), SENSOR_PORTRAIT(7), REVERSE_PORTRAIT(9), USER_PORTRAIT(12)
            Assert.IsTrue(PhoneAppsRules.IsPortraitOnlyAndroidOrientation(1));
            Assert.IsTrue(PhoneAppsRules.IsPortraitOnlyAndroidOrientation(7));
            Assert.IsTrue(PhoneAppsRules.IsPortraitOnlyAndroidOrientation(9));
            Assert.IsTrue(PhoneAppsRules.IsPortraitOnlyAndroidOrientation(12));
            Assert.IsFalse(PhoneAppsRules.IsPortraitOnlyAndroidOrientation(-1)); // UNSPECIFIED
            Assert.IsFalse(PhoneAppsRules.IsPortraitOnlyAndroidOrientation(4));  // SENSOR
            Assert.IsFalse(PhoneAppsRules.IsPortraitOnlyAndroidOrientation(0));  // LANDSCAPE

            Assert.IsTrue(PhoneAppsRules.DefaultInitialLandscape(supportsLandscape: true));
            Assert.IsFalse(PhoneAppsRules.DefaultInitialLandscape(supportsLandscape: false));

            Assert.AreEqual("smartphone", PhoneAppsRules.ViewModeToggleIcon(isLandscape: true));
            Assert.AreEqual("tablet", PhoneAppsRules.ViewModeToggleIcon(isLandscape: false));

            Assert.IsFalse(PhoneAppsRules.DefaultSupportsLandscapeInEditor("com.zhiliaoapp.musically"));
            Assert.IsFalse(PhoneAppsRules.DefaultSupportsLandscapeInEditor("com.instagram.android"));
            Assert.IsTrue(PhoneAppsRules.DefaultSupportsLandscapeInEditor("com.android.chrome"));
        }

        [Test]
        public void PhoneAppWindow_OpensInTabletLandscapeWhenSupportedAndHidesToggleWhenPortraitOnly()
        {
            var root = new GameObject("PhoneAppWindowTestRoot");
            try
            {
                var tabletWin = PhoneAppWindow.Create(
                    root.transform, () => null, () => 1, null,
                    "com.android.chrome", "", "Chrome", Color.blue,
                    null, null, null, null, supportsLandscape: true);

                Assert.IsTrue(tabletWin.IsLandscape);
                Assert.IsTrue(tabletWin.SupportsLandscape);
                Assert.AreEqual(PhoneAppAspectRatio.Ratio16x9, tabletWin.AspectRatio);
                Assert.AreEqual(PhoneAppsRules.PanelSize(PhoneAppAspectRatio.Ratio16x9), tabletWin.Panel.sizeDelta);
                Assert.IsNotNull(tabletWin.ViewModeButton);
                Assert.IsTrue(tabletWin.ViewModeButton.gameObject.activeSelf);
                Assert.AreEqual("16:9", tabletWin.ViewModeButton.Text);
                Assert.IsNotNull(tabletWin.VrFullscreenButton.IconImage, "VR button should use procedural VR goggles sprite");
                Assert.IsNull(tabletWin.VrFullscreenButton.IconGraphic, "VR button should not use circular 360 TMP icon");
                Assert.IsNotNull(tabletWin.CinemaButton, "Cinema Mode button must replace Keyboard inside Top Ornament.");
                Assert.AreEqual("Top Ornament", tabletWin.CinemaButton.transform.parent.name);
                Assert.IsNull(tabletWin.Panel.Find("Top Ornament/Keyboard"),
                    "Keyboard button must be removed from Top Ornament when replaced by Cinema Mode.");
                var topCinemaPill = tabletWin.Panel.Find("Top Cinema Pill");
                Assert.IsNotNull(topCinemaPill);
                Assert.IsFalse(topCinemaPill.gameObject.activeSelf,
                    "External Top Cinema Pill must stay hidden when Cinema Mode is embedded inside Top Ornament.");

                // Cycling through all 4 formats: 16:9 -> 3:4 -> 4:3 -> 9:16 -> 16:9.
                tabletWin.CycleAspectRatio();
                Assert.AreEqual(PhoneAppAspectRatio.Ratio3x4, tabletWin.AspectRatio);
                Assert.IsFalse(tabletWin.IsLandscape);
                Assert.AreEqual(PhoneAppsRules.PanelSize(PhoneAppAspectRatio.Ratio3x4), tabletWin.Panel.sizeDelta);
                Assert.AreEqual("3:4", tabletWin.ViewModeButton.Text);

                tabletWin.CycleAspectRatio();
                Assert.AreEqual(PhoneAppAspectRatio.Ratio4x3, tabletWin.AspectRatio);
                Assert.IsTrue(tabletWin.IsLandscape);
                Assert.AreEqual(PhoneAppsRules.PanelSize(PhoneAppAspectRatio.Ratio4x3), tabletWin.Panel.sizeDelta);
                Assert.AreEqual("4:3", tabletWin.ViewModeButton.Text);

                tabletWin.CycleAspectRatio();
                Assert.AreEqual(PhoneAppAspectRatio.Ratio9x16, tabletWin.AspectRatio);
                Assert.IsFalse(tabletWin.IsLandscape);
                Assert.AreEqual(PhoneAppsRules.PanelSize(PhoneAppAspectRatio.Ratio9x16), tabletWin.Panel.sizeDelta);
                Assert.AreEqual("9:16", tabletWin.ViewModeButton.Text);

                tabletWin.CycleAspectRatio();
                Assert.AreEqual(PhoneAppAspectRatio.Ratio16x9, tabletWin.AspectRatio);
                Assert.IsTrue(tabletWin.IsLandscape);
                Assert.AreEqual("16:9", tabletWin.ViewModeButton.Text);

                // All 4 display sizes must stay 64-byte RGBA aligned and within MaxBufferBytes.
                foreach (PhoneAppAspectRatio ar in System.Enum.GetValues(typeof(PhoneAppAspectRatio)))
                {
                    var ds = PhoneAppsRules.DisplaySize(ar);
                    Assert.AreEqual(0, (ds.x * 4) % 64, $"{ar} stride must align to 64 bytes");
                    Assert.LessOrEqual(ds.x * ds.y * 4, PhoneAppsRules.MaxBufferBytes, $"{ar} must fit in VirtualDisplay buffer");
                }

                // Portrait-only app skips landscape formats (only 9:16 and 3:4 active).
                var portraitMaskWin = PhoneAppWindow.Create(
                    root.transform, () => null, () => 2, null,
                    "com.zhiliaoapp.musically", "", "TikTok", Color.black,
                    null, null, null, null, supportsLandscape: false,
                    supportedAspectMask: PhoneAppsRules.PortraitOnlyMask);

                Assert.IsFalse(portraitMaskWin.IsLandscape);
                Assert.IsFalse(portraitMaskWin.SupportsLandscape);
                Assert.AreEqual(PhoneAppAspectRatio.Ratio9x16, portraitMaskWin.AspectRatio);
                Assert.AreEqual(PhoneAppsRules.PanelSize(PhoneAppAspectRatio.Ratio9x16), portraitMaskWin.Panel.sizeDelta);
                Assert.IsTrue(portraitMaskWin.ViewModeButton.gameObject.activeSelf,
                    "View-Mode toggle stays visible when multiple portrait ratios (9:16 / 3:4) are supported.");
                portraitMaskWin.CycleAspectRatio();
                Assert.AreEqual(PhoneAppAspectRatio.Ratio3x4, portraitMaskWin.AspectRatio);
                Assert.IsFalse(portraitMaskWin.IsLandscape);
                portraitMaskWin.CycleAspectRatio();
                Assert.AreEqual(PhoneAppAspectRatio.Ratio9x16, portraitMaskWin.AspectRatio);

                // Single-format mask hides the aspect button completely.
                var singleAspectWin = PhoneAppWindow.Create(
                    root.transform, () => null, () => 3, null,
                    "com.single.aspect", "", "Single", Color.gray,
                    null, null, null, null, supportsLandscape: false,
                    supportedAspectMask: PhoneAppsRules.AspectBit9x16);
                Assert.IsFalse(singleAspectWin.ViewModeButton.gameObject.activeSelf,
                    "Aspect switcher must hide when only one aspect ratio is supported.");
                singleAspectWin.ToggleOrientation();
                Assert.IsFalse(singleAspectWin.IsLandscape);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void OrderedRecenterYaws_NeverOverlapAndStayCenteredFor1To3Windows()
        {
            var single = PhoneAppsRules.ComputeOrderedRecenterYaws(new[] { 40f });
            Assert.AreEqual(1, single.Length);
            Assert.AreEqual(0f, single[0], 1e-4f);

            var pair = PhoneAppsRules.ComputeOrderedRecenterYaws(new[] { 40f, 40f }, 6f);
            Assert.AreEqual(-23f, pair[0], 1e-4f);
            Assert.AreEqual(23f, pair[1], 1e-4f);
            Assert.AreEqual(6f, (pair[1] - 20f) - (pair[0] + 20f), 1e-4f);

            // Asymmetric mix (portrait + tablet + landscape) stays centered, strictly increasing, non-overlapping.
            var widths = new[] { 16f, 36f, 24f };
            var trio = PhoneAppsRules.ComputeOrderedRecenterYaws(widths, 5.5f);
            Assert.AreEqual(3, trio.Length);
            for (var i = 0; i < trio.Length - 1; i++)
            {
                var leftEdge = trio[i] + widths[i] * 0.5f;
                var rightEdge = trio[i + 1] - widths[i + 1] * 0.5f;
                Assert.AreEqual(5.5f, rightEdge - leftEdge, 1e-4f,
                    $"Gap between windows {i} and {i + 1} must match configured angular gap.");
            }
            // Outer edges remain symmetric around 0 deg in front of the user.
            Assert.AreEqual(-(trio[2] + widths[2] * 0.5f), trio[0] - widths[0] * 0.5f, 1e-4f);

            var ang = PhoneAppsRules.ComputeAngularWidthDeg(1.0f, 1.85f);
            Assert.Greater(ang, 25f);
            Assert.Less(ang, 35f);
        }

        [Test]
        public void UnlimitedPhoneAppsSetting_DisablesReplacePromptAndFormatsBadge()
        {
            Assert.IsTrue(PhoneAppsRules.ShouldPromptReplaceWindow(3, targetAlreadyOpen: false, unlimited: false));
            Assert.IsFalse(PhoneAppsRules.ShouldPromptReplaceWindow(3, targetAlreadyOpen: false, unlimited: true));
            Assert.IsFalse(PhoneAppsRules.ShouldPromptReplaceWindow(10, targetAlreadyOpen: false, unlimited: true));

            Assert.AreEqual("2 / 3 aperte", PhoneAppsRules.FormatOpenCountBadge(2, unlimited: false));
            Assert.AreEqual("5 / ∞ aperte", PhoneAppsRules.FormatOpenCountBadge(5, unlimited: true));
            Assert.Greater(PhoneAppsRules.CaptureIntervalForWindowCount(6), PhoneAppsRules.CaptureIntervalForWindowCount(3));

            var prev = SettingsPanelHub.UnlimitedPhoneApps;
            var events = new List<bool>();
            void OnChanged(bool value) => events.Add(value);
            SettingsPanelHub.UnlimitedPhoneAppsChanged += OnChanged;
            try
            {
                SettingsPanelHub.SetUnlimitedPhoneApps(!prev);
                Assert.AreEqual(!prev, SettingsPanelHub.UnlimitedPhoneApps);
                CollectionAssert.AreEqual(new[] { !prev }, events);

                SettingsPanelHub.SetUnlimitedPhoneApps(true);
                Assert.IsTrue(SettingsPanelHub.UnlimitedPhoneApps);

                SettingsPanelHub.SetUnlimitedPhoneApps(false);
                Assert.IsFalse(SettingsPanelHub.UnlimitedPhoneApps);
            }
            finally
            {
                SettingsPanelHub.UnlimitedPhoneAppsChanged -= OnChanged;
                SettingsPanelHub.SetUnlimitedPhoneApps(prev);
            }
        }

        [Test]
        public void PhoneAppKeyboard_OpensInVoiceModeWithoutPreviewBarAndSwitchesToKeys()
        {
            var host = new GameObject("PhoneKbHost");
            PhoneAppKeyboard kb = null;
            try
            {
                kb = PhoneAppKeyboard.Create(host.transform, () => host.transform, () => null);
                kb.Show();

                Assert.IsFalse(kb.IsKeysMode);
                Assert.IsTrue(kb.VoiceRoot.gameObject.activeSelf);
                Assert.IsFalse(kb.KeysRoot.gameObject.activeSelf);
                Assert.IsNull(kb.Panel.Find("Preview Pill"));
                Assert.IsNotNull(kb.VoiceMicButton);
                Assert.AreEqual(kb.VoiceMicButton.GetComponent<RectTransform>().sizeDelta.x,
                    kb.VoiceMicButton.GetComponent<RectTransform>().sizeDelta.y, 1e-3f);
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_ToKeys"));
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_Spazio"));
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_Canc"));
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_ACapo"));

                var voiceSize = kb.Panel.sizeDelta;
                kb.SwitchToKeysMode();
                Assert.IsTrue(kb.IsKeysMode);
                Assert.IsTrue(kb.KeysRoot.gameObject.activeSelf);
                Assert.IsFalse(kb.VoiceRoot.gameObject.activeSelf);
                Assert.Greater(kb.Panel.sizeDelta.x, voiceSize.x + 200f);

                // Reopening always returns directly to compact Voice Mode.
                kb.Hide();
                kb.Show();
                Assert.IsFalse(kb.IsKeysMode);
                Assert.AreEqual(voiceSize, kb.Panel.sizeDelta);
            }
            finally
            {
                VoiceDictation.Stop();
                if (kb != null)
                    Object.DestroyImmediate(kb.gameObject);
                Object.DestroyImmediate(host);
            }
        }
    }
}
