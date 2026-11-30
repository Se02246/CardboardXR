using System.Collections.Generic;
using CardboardXR.Demos;
using CardboardXR.Demos.Settings;
using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Stereo.Tests
{
    public class SpatialOsFeaturesTests
    {
        [Test]
        public void PassthroughReprojection_IsExactWithinLinearBandAndSmoothlySaturatesWithoutSnap()
        {
            var captureRot = Quaternion.Euler(10f, 20f, 0f);

            // Exact 1:1 world-lock inside 0..16 deg band.
            for (var deg = 0; deg <= 16; deg += 4)
            {
                var headRot = captureRot * Quaternion.Euler(0f, deg, 0f);
                var result = PassthroughController.ComputeReprojectedRotation(
                    headRot, captureRot, hasCaptureRot: true, secondsSinceFrame: 0.03f);
                Assert.Less(Quaternion.Angle(result, captureRot), 0.01f,
                    $"Expected 1:1 world-lock at {deg} deg offset.");
            }

            // Above 16 deg: C1-smooth monotonic saturation < 26 deg, never snaps back to headRot.
            var prevLag = 16f;
            foreach (var deg in new[] { 20f, 30f, 45f, 90f })
            {
                var headRot = captureRot * Quaternion.Euler(deg, 0f, 0f);
                var result = PassthroughController.ComputeReprojectedRotation(
                    headRot, captureRot, hasCaptureRot: true, secondsSinceFrame: 0.03f);
                var lagFromHead = Quaternion.Angle(headRot, result);
                Assert.Greater(lagFromHead, prevLag, $"Reprojection should increase smoothly at {deg} deg.");
                Assert.Less(lagFromHead, 26f, $"Reprojection must stay clamped below 26 deg at {deg} deg.");
                prevLag = lagFromHead;
            }

            // Continuous sweep 0 -> 60 -> 0 deg in 1 deg increments has zero snap/hysteresis jump.
            var sweepCapture = Quaternion.identity;
            var prevSweep = PassthroughController.ComputeReprojectedRotation(
                Quaternion.identity, sweepCapture, hasCaptureRot: true, secondsSinceFrame: 0.02f);
            for (var deg = 1; deg <= 60; deg++)
            {
                var headRot = Quaternion.Euler(0f, deg, 0f);
                var curr = PassthroughController.ComputeReprojectedRotation(
                    headRot, sweepCapture, hasCaptureRot: true, secondsSinceFrame: 0.02f);
                Assert.LessOrEqual(Quaternion.Angle(prevSweep, curr), 1.01f,
                    $"Discontinuity detected going forward at {deg} deg.");
                prevSweep = curr;
            }
            for (var deg = 59; deg >= 0; deg--)
            {
                var headRot = Quaternion.Euler(0f, deg, 0f);
                var curr = PassthroughController.ComputeReprojectedRotation(
                    headRot, sweepCapture, hasCaptureRot: true, secondsSinceFrame: 0.02f);
                Assert.LessOrEqual(Quaternion.Angle(prevSweep, curr), 1.01f,
                    $"Discontinuity detected returning at {deg} deg.");
                prevSweep = curr;
            }

            // Stale frames fade smoothly between 0.25s and 0.50s back to headRot.
            var headTen = Quaternion.Euler(0f, 10f, 0f);
            var halfStale = PassthroughController.ComputeReprojectedRotation(
                headTen, Quaternion.identity, hasCaptureRot: true, secondsSinceFrame: 0.375f);
            Assert.AreEqual(5f, Quaternion.Angle(headTen, halfStale), 0.05f);

            var fullStale = PassthroughController.ComputeReprojectedRotation(
                headTen, Quaternion.identity, hasCaptureRot: true, secondsSinceFrame: 0.50f);
            Assert.Less(Quaternion.Angle(headTen, fullStale), 0.01f);

            // Missing capture rotation safely tracks current head rotation.
            var noCapture = PassthroughController.ComputeReprojectedRotation(
                headTen, Quaternion.identity, hasCaptureRot: false, secondsSinceFrame: 0.01f);
            Assert.Less(Quaternion.Angle(headTen, noCapture), 0.01f);
        }

        [Test]
        public void PalmPhonePose3D_SitsOnPalmAndStaysOrientedTowardUserWhenHandRotates()
        {
            var joints = BuildHand3D(Quaternion.identity);
            var upright = SettingsSummoner.ComputePalmPhonePose3D(joints, rightHand: true, eyes: Vector3.zero);

            var palmMid = joints[0] * 0.30f + joints[5] * 0.25f + joints[9] * 0.25f + joints[17] * 0.20f;
            Assert.Greater(upright.position.y, palmMid.y, "Menu should sit over the palm/proximal fingers rather than low wrist.");
            Assert.Greater(Vector3.Dot(upright.rotation * Vector3.forward, upright.position.normalized), 0.99f,
                "Front (-Z) of the palm canvas must face directly toward the eyes.");
            Assert.Greater(Vector3.Dot(upright.rotation * Vector3.up, Vector3.up), 0.85f);

            var rotated90 = BuildHand3D(Quaternion.Euler(0f, 0f, 90f));
            var pose90 = SettingsSummoner.ComputePalmPhonePose3D(rotated90, rightHand: true, eyes: Vector3.zero);
            Assert.Greater(Vector3.Dot(pose90.rotation * Vector3.forward, pose90.position.normalized), 0.99f);
            Assert.Greater(Vector3.Dot(pose90.rotation * Vector3.up, Vector3.up), 0.85f,
                "Twisting hand 90 deg must keep the palm menu anchored upright toward the user.");

            var rotated180 = BuildHand3D(Quaternion.Euler(0f, 0f, 180f));
            var pose180 = SettingsSummoner.ComputePalmPhonePose3D(rotated180, rightHand: true, eyes: Vector3.zero);
            Assert.Greater(Vector3.Dot(pose180.rotation * Vector3.forward, pose180.position.normalized), 0.99f);
            Assert.Greater(Vector3.Dot(pose180.rotation * Vector3.up, Vector3.up), 0.85f,
                "Turning hand 180 deg must keep the palm menu bottom oriented toward the user instead of flipping upside down.");

            // Looking nearly straight down at a low open palm: front (-Z) faces up toward the eyes
            // and bottom (-Y) points back toward the user.
            var lowRot = SettingsSummoner.ComputePalmFacingRotation(
                new Vector3(0f, -0.4f, 0.02f), Vector3.zero, Quaternion.Euler(88f, 0f, 0f));
            Assert.Greater((lowRot * Vector3.back).y, 0.95f);
            Assert.Less((lowRot * Vector3.down).z, -0.95f);
        }

        [Test]
        public void PalmPhonePose2D_StaysOrientedTowardUserWhenHandTwists()
        {
            var upright2D = BuildHand2D(0f);
            var poseUpright = SettingsSummoner.ComputePalmPhonePose2D(
                upright2D, new Vector2(640f, 480f), 64f, 50f, 0.42f, Vector3.zero, Quaternion.identity, flipImage: false);
            Assert.Greater(Vector3.Dot(poseUpright.rotation * Vector3.forward, poseUpright.position.normalized), 0.99f);
            Assert.Greater(Vector3.Dot(poseUpright.rotation * Vector3.up, Vector3.up), 0.9f);

            var rotated90 = BuildHand2D(90f);
            var pose90 = SettingsSummoner.ComputePalmPhonePose2D(
                rotated90, new Vector2(640f, 480f), 64f, 50f, 0.42f, Vector3.zero, Quaternion.identity, flipImage: false);
            Assert.Greater(Vector3.Dot(pose90.rotation * Vector3.forward, pose90.position.normalized), 0.99f);
            Assert.Greater(Vector3.Dot(pose90.rotation * Vector3.up, Vector3.up), 0.9f);

            var rotated180 = BuildHand2D(180f);
            var pose180 = SettingsSummoner.ComputePalmPhonePose2D(
                rotated180, new Vector2(640f, 480f), 64f, 50f, 0.42f, Vector3.zero, Quaternion.identity, flipImage: false);
            Assert.Greater(Vector3.Dot(pose180.rotation * Vector3.forward, pose180.position.normalized), 0.99f);
            Assert.Greater(Vector3.Dot(pose180.rotation * Vector3.up, Vector3.up), 0.9f);
        }

        [Test]
        public void LookUpBarHysteresis_PreventsFlicker()
        {
            Assert.IsFalse(SettingsSummoner.ShouldShowLookUpBar(false, 25f));
            Assert.IsTrue(SettingsSummoner.ShouldShowLookUpBar(false, 34f));
            Assert.IsTrue(SettingsSummoner.ShouldShowLookUpBar(true, 26f));
            Assert.IsTrue(SettingsSummoner.ShouldShowLookUpBar(true, 22f));
            Assert.IsFalse(SettingsSummoner.ShouldShowLookUpBar(true, 21.5f));
        }

        [Test]
        public void NotificationBannerRules_FloatsHighDocksAboveLookUpBarAndPausesTimeout()
        {
            var headPos = new Vector3(0f, 1.6f, 0f);
            var state = NotificationBannerRules.CreateInitial(0f, 18f, headPos);
            Assert.AreEqual(NotificationBannerPhase.HudFollow, state.Phase);

            // Phase 1: HUD rearview-mirror follows yaw and pitch both up and down.
            NotificationBannerRules.Step(ref state, headPitchUpDeg: 0f, headYawDeg: 18f, headPos, 0.5f, isHovered: false);
            Assert.AreEqual(NotificationBannerPhase.HudFollow, state.Phase);
            Assert.AreEqual(NotificationBannerRules.k_TopFovOffsetDeg, state.PitchDeg, 1e-3f);
            Assert.AreEqual(18f, state.YawDeg, 1e-3f);

            NotificationBannerRules.Step(ref state, headPitchUpDeg: -25f, headYawDeg: -42f, headPos, 0.5f, isHovered: false);
            Assert.AreEqual(NotificationBannerPhase.HudFollow, state.Phase);
            Assert.AreEqual(-25f + NotificationBannerRules.k_TopFovOffsetDeg, state.PitchDeg, 1e-3f);
            Assert.AreEqual(-42f, state.YawDeg, 1e-3f);

            // Hovering prevents 4s silent absorb timeout.
            NotificationBannerRules.Step(ref state, headPitchUpDeg: 0f, headYawDeg: 10f, headPos, 4.5f, isHovered: true);
            Assert.AreEqual(NotificationBannerPhase.HudFollow, state.Phase);

            // Phase 2: Raising gaze >= 25 deg freezes banner in 3D space at 30 deg & 1.40m.
            NotificationBannerRules.Step(ref state, headPitchUpDeg: 25f, headYawDeg: 35f, new Vector3(0.4f, 1.6f, 0.2f), 0.1f, isHovered: false);
            Assert.AreEqual(NotificationBannerPhase.Frozen, state.Phase);
            Assert.AreEqual(NotificationBannerRules.k_FreezeAnchorPitchDeg, state.PitchDeg, 1e-3f);
            Assert.AreEqual(35f, state.FrozenYawDeg, 1e-3f);
            Assert.AreEqual(NotificationBannerRules.k_FreezeAnchorDistanceMeters, state.DistanceMeters, 1e-3f);

            // Turning head sideways or looking slightly higher while Frozen never moves the anchored banner.
            NotificationBannerRules.Step(ref state, headPitchUpDeg: 34f, headYawDeg: 85f, new Vector3(1.2f, 1.6f, 0.5f), 0.5f, isHovered: false);
            Assert.AreEqual(NotificationBannerPhase.Frozen, state.Phase);
            Assert.AreEqual(35f, state.YawDeg, 1e-3f);
            Assert.AreEqual(30f, state.PitchDeg, 1e-3f);

            // Phase 3a: Lowering gaze < 15 deg keeps banner fixed up at 30 deg for 1s, then absorbs into pill.
            NotificationBannerRules.Step(ref state, headPitchUpDeg: 5f, headYawDeg: 95f, headPos, 0.6f, isHovered: false);
            Assert.AreEqual(NotificationBannerPhase.Frozen, state.Phase);
            Assert.AreEqual(30f, state.PitchDeg, 1e-3f);
            Assert.AreEqual(35f, state.YawDeg, 1e-3f);

            NotificationBannerRules.Step(ref state, headPitchUpDeg: 5f, headYawDeg: 95f, headPos, 0.5f, isHovered: false);
            Assert.AreEqual(NotificationBannerPhase.AbsorbingToPill, state.Phase);
            Assert.IsFalse(state.IgnoredIntoPill);

            // Phase 3b: Ignoring notification for 4s without looking up silently re-absorbs & marks unread dot.
            var ignored = NotificationBannerRules.CreateInitial(0f, 0f, headPos);
            NotificationBannerRules.Step(ref ignored, headPitchUpDeg: 2f, headYawDeg: 10f, headPos, 4.1f, isHovered: false);
            Assert.AreEqual(NotificationBannerPhase.AbsorbingToPill, ignored.Phase);
            Assert.IsTrue(ignored.IgnoredIntoPill);
            Assert.IsTrue(ignored.ShouldMarkUnreadDot);

            NotificationBannerRules.Step(ref ignored, headPitchUpDeg: 2f, headYawDeg: 10f, headPos, 0.4f, isHovered: false);
            Assert.AreEqual(NotificationBannerPhase.Hidden, ignored.Phase);
        }

        [Test]
        public void FormatDuration_FormatsSecondsMinutesAndHours()
        {
            Assert.AreEqual("0:00", SystemBridge.FormatDuration(-500));
            Assert.AreEqual("0:05", SystemBridge.FormatDuration(5000));
            Assert.AreEqual("3:05", SystemBridge.FormatDuration(185000));
            Assert.AreEqual("1:02:05", SystemBridge.FormatDuration(3725000));
        }

        [Test]
        public void FloatingSlots_ClearCenterConeWhileStayingVisibleInFov()
        {
            var smallOffset = SpatialWindowAnchor.IdealSideOffsetDeg(10f);
            Assert.GreaterOrEqual(smallOffset, 18f);
            Assert.LessOrEqual(smallOffset + 10f, 39f + 1e-3f);

            var mediumOffset = SpatialWindowAnchor.IdealSideOffsetDeg(15f);
            Assert.GreaterOrEqual(mediumOffset - 15f, 9f - 1e-3f);
            Assert.LessOrEqual(mediumOffset + 15f, 39f + 1e-3f);
        }

        [Test]
        public void FloatingSlots_NeverOverlapAcrossMultipleWindowsOrManualCenter()
        {
            var sameSide = new[]
            {
                new SpatialWindowAnchor.FloatingSlotInput { PreferredYawDeg = 18f, HalfWidthDeg = 12f },
                new SpatialWindowAnchor.FloatingSlotInput { PreferredYawDeg = 20f, HalfWidthDeg = 12f },
                new SpatialWindowAnchor.FloatingSlotInput { PreferredYawDeg = 21f, HalfWidthDeg = 10f },
            };
            var sameSideOut = SpatialWindowAnchor.ResolveFloatingYawSlots(sameSide);
            AssertPairwiseClearance(sameSide, sameSideOut);

            var mixedWithManualCenter = new[]
            {
                new SpatialWindowAnchor.FloatingSlotInput { PreferredYawDeg = 0f, HalfWidthDeg = 12f, KeepCenterAllowed = true },
                new SpatialWindowAnchor.FloatingSlotInput { PreferredYawDeg = 12f, HalfWidthDeg = 11f, KeepCenterAllowed = false },
                new SpatialWindowAnchor.FloatingSlotInput { PreferredYawDeg = -14f, HalfWidthDeg = 11f, KeepCenterAllowed = false },
                new SpatialWindowAnchor.FloatingSlotInput { PreferredYawDeg = 28f, HalfWidthDeg = 10f, KeepCenterAllowed = false },
            };
            var mixedOut = SpatialWindowAnchor.ResolveFloatingYawSlots(mixedWithManualCenter);
            AssertPairwiseClearance(mixedWithManualCenter, mixedOut);
        }

        [Test]
        public void FloatingGazeBrake_StopsWhenGazedOrHeldAndRampsSmoothlyOnApproach()
        {
            Assert.AreEqual(0f, SpatialWindowAnchor.ComputeGazeBrakeFactor(true, 15f, 5f), 1e-4f);
            Assert.AreEqual(0f, SpatialWindowAnchor.ComputeGazeBrakeFactor(false, 20f, 0.2f), 1e-4f);
            Assert.AreEqual(0f, SpatialWindowAnchor.ComputeGazeBrakeFactor(false, 1.5f, 5f), 1e-4f);

            var mid = SpatialWindowAnchor.ComputeGazeBrakeFactor(false, 5.75f, 5f);
            Assert.Greater(mid, 0.1f);
            Assert.Less(mid, 0.9f);

            Assert.AreEqual(1f, SpatialWindowAnchor.ComputeGazeBrakeFactor(false, 10f, 5f), 1e-4f);
        }

        [Test]
        public void FloatingWorldYawStep_PausesInDeadzoneOrUnderGazeAndRespectsMaxSpeed()
        {
            var catching = false;

            // Within 14 deg deadzone -> stationary
            var stayed = SpatialWindowAnchor.StepFloatingWorldYaw(20f, 12f, 20f, 1f, 0.016f, ref catching);
            Assert.AreEqual(20f, stayed, 1e-4f);
            Assert.IsFalse(catching);

            // Past deadzone, but followGain == 0 (user looking at window) -> frozen completely
            var frozen = SpatialWindowAnchor.StepFloatingWorldYaw(20f, 35f, 20f, 0f, 0.016f, ref catching);
            Assert.AreEqual(20f, frozen, 1e-4f);
            Assert.IsFalse(catching);

            // Free to catch up -> smooth clamped speed step
            var stepped = SpatialWindowAnchor.StepFloatingWorldYaw(20f, 60f, 20f, 1f, 0.1f, ref catching);
            Assert.IsTrue(catching);
            Assert.Greater(stepped, 20f);
            Assert.LessOrEqual(stepped - 20f, 55f * 0.1f + 1e-3f);

            // Settles cleanly within 1.5 deg and clears catchingUp
            var yaw = stepped;
            for (var i = 0; i < 120 && catching; i++)
                yaw = SpatialWindowAnchor.StepFloatingWorldYaw(yaw, 60f, 20f, 1f, 0.05f, ref catching);
            Assert.IsFalse(catching);
            Assert.LessOrEqual(Mathf.Abs(Mathf.DeltaAngle(yaw, 80f)), 1.51f);
        }

        [Test]
        public void FloatingCenterFocus_GlidesGazedAppIntoCenterAndReopensGapOnEmptyGaze()
        {
            var gazeTimes = new float[2];
            var emptyTime = 0f;
            var focused = -1;

            // Brief glance does not pull window 0 into center yet
            focused = SpatialWindowAnchor.StepCenterFocusState(0, focused, gazeTimes, ref emptyTime, 0.30f);
            Assert.AreEqual(-1, focused);

            // Sustained gaze promotes window 0 into center slot
            focused = SpatialWindowAnchor.StepCenterFocusState(0, focused, gazeTimes, ref emptyTime, 0.40f);
            Assert.AreEqual(0, focused);
            Assert.AreEqual(0f, emptyTime, 1e-5f);

            // Gazing window 1 long enough switches center focus to window 1
            focused = SpatialWindowAnchor.StepCenterFocusState(1, focused, gazeTimes, ref emptyTime, 0.35f);
            Assert.AreEqual(0, focused);
            focused = SpatialWindowAnchor.StepCenterFocusState(1, focused, gazeTimes, ref emptyTime, 0.35f);
            Assert.AreEqual(1, focused);

            // Brief look into empty space keeps window 1 centered
            focused = SpatialWindowAnchor.StepCenterFocusState(-1, focused, gazeTimes, ref emptyTime, 0.40f);
            Assert.AreEqual(1, focused);

            // Prolonged look into empty space clears focus and re-opens the center gap
            focused = SpatialWindowAnchor.StepCenterFocusState(-1, focused, gazeTimes, ref emptyTime, 0.50f);
            Assert.AreEqual(-1, focused);
            Assert.AreEqual(0f, emptyTime, 1e-5f);
        }

        [Test]
        public void FloatingSidePark_ClearsCenterCorridorEvenForWideWindows()
        {
            var smallPark = SpatialWindowAnchor.SideParkOffsetDeg(10f);
            Assert.GreaterOrEqual(smallPark - 10f, 13f - 1e-3f);

            var widePark = SpatialWindowAnchor.SideParkOffsetDeg(22f);
            Assert.GreaterOrEqual(widePark - 22f, 13f - 1e-3f);

            var clampedPark = SpatialWindowAnchor.SideParkOffsetDeg(28f);
            Assert.LessOrEqual(clampedPark, 54f + 1e-3f);
        }

        [Test]
        public void SupportPad_TransfersOntoNewAnchorBeforeOldDestroyedAndAlignsToCubeBottom()
        {
            var oldAnchor = new GameObject("OldAnchor");
            var newAnchor = new GameObject("NewAnchor");
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                cube.transform.SetParent(newAnchor.transform, false);
                cube.transform.position = new Vector3(1.25f, -0.75f, 0.80f);
                cube.transform.rotation = Quaternion.Euler(25f, 40f, 18f);
                cube.transform.localScale = Vector3.one * 0.1f;

                var oldPad = new GameObject("Surface Support");
                oldPad.layer = 2;
                oldPad.AddComponent<BoxCollider>().size = AnchorPlacer.k_SupportPadSize;
                oldPad.transform.SetParent(oldAnchor.transform, false);

                Physics.SyncTransforms();
                var cubeCol = cube.GetComponent<Collider>();
                var expectedBottomY = cubeCol.bounds.min.y;

                var transferred = AnchorPlacer.TransferOrCreateSupportPad(newAnchor.transform, cube, oldPad, -1f);
                Assert.IsNotNull(transferred);
                Assert.AreSame(newAnchor.transform, transferred.transform.parent);
                Assert.AreEqual(2, transferred.layer);

                // Removing the old anchor must not destroy the transferred support collider.
                Object.DestroyImmediate(oldAnchor);
                Assert.IsTrue(transferred != null);

                Physics.SyncTransforms();
                var padBox = transferred.GetComponent<BoxCollider>();
                Assert.IsTrue(padBox != null && padBox.enabled);
                Assert.AreEqual(AnchorPlacer.k_SupportPadSize, padBox.size);
                Assert.Less(Quaternion.Angle(Quaternion.identity, transferred.transform.rotation), 0.1f);
                Assert.AreEqual(expectedBottomY, padBox.bounds.max.y, 1e-3f);
            }
            finally
            {
                if (oldAnchor != null) Object.DestroyImmediate(oldAnchor);
                if (newAnchor != null) Object.DestroyImmediate(newAnchor);
                if (cube != null) Object.DestroyImmediate(cube);
            }
        }

        [Test]
        public void WatchWindowGyroSetting_SwitchesBetweenWatchGyroAndGaze()
        {
            Assert.IsTrue(WatchGrabController.UseWatchGyroForWindows(watchConnected: true, gyroWindowControlEnabled: true));
            Assert.IsFalse(WatchGrabController.UseWatchGyroForWindows(watchConnected: true, gyroWindowControlEnabled: false));
            Assert.IsFalse(WatchGrabController.UseWatchGyroForWindows(watchConnected: false, gyroWindowControlEnabled: true));
            Assert.IsFalse(WatchGrabController.UseWatchGyroForWindows(watchConnected: false, gyroWindowControlEnabled: false));
        }

        [Test]
        public void ClickLockoutAndQuickTap_PreventsDroppedKeyboardAndPhoneAppClicks()
        {
            var headGo = new GameObject("Head");
            var canvasGo = new GameObject("KeyboardCanvas", typeof(RectTransform), typeof(Canvas), typeof(GazeCanvas));
            var btnGo = new GameObject("KeyButton", typeof(RectTransform), typeof(Image), typeof(Button));
            var emptyGo = new GameObject("EmptySurface");
            try
            {
                Assert.LessOrEqual(PinchRouter.LockoutForSource(PinchSource.Watch, btnGo), 0.08f);
                Assert.LessOrEqual(PinchRouter.LockoutForSource(PinchSource.Watch, emptyGo), 0.08f);
                Assert.LessOrEqual(PinchRouter.LockoutForSource(PinchSource.Camera, btnGo), 0.20f);
                Assert.LessOrEqual(PinchRouter.LockoutForSource(PinchSource.Hand, btnGo), 0.20f);

                var canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.WorldSpace;
                var canvasRt = (RectTransform)canvasGo.transform;
                canvasRt.position = new Vector3(0f, 0f, 1.5f);
                canvasRt.rotation = Quaternion.identity;
                canvasRt.sizeDelta = new Vector2(200f, 200f);
                canvasRt.localScale = Vector3.one * 0.002f;

                var btnRt = (RectTransform)btnGo.transform;
                btnRt.SetParent(canvasRt, false);
                btnRt.anchoredPosition = Vector2.zero;
                btnRt.sizeDelta = new Vector2(30f, 30f);

                var clicked = 0;
                var btn = btnGo.GetComponent<Button>();
                btn.targetGraphic = btnGo.GetComponent<Image>();
                btn.onClick.AddListener(() => clicked++);

                GraphicRegistry.RegisterRaycastGraphicForCanvas(canvas, btnGo.GetComponent<Image>());
                Canvas.ForceUpdateCanvases();

                var gaze = headGo.AddComponent<GazePointer>();
                gaze.UpdateGaze();
                Assert.AreSame(btnGo, gaze.Target);

                gaze.TriggerDown();
                // Micro head drift onto gap between keys during a quick tap (within 3.5 deg grace).
                headGo.transform.eulerAngles = new Vector3(0f, 2.0f, 0f);
                gaze.UpdateGaze();
                Assert.IsNull(gaze.Target);
                gaze.TriggerUp();

                Assert.AreEqual(1, clicked, "Quick tap should still fire if gaze drifts briefly onto empty gap.");

                // Deliberately looking far away before release must still cancel the click.
                headGo.transform.eulerAngles = Vector3.zero;
                gaze.UpdateGaze();
                Assert.AreSame(btnGo, gaze.Target);
                gaze.TriggerDown();
                headGo.transform.eulerAngles = new Vector3(0f, 25f, 0f);
                gaze.UpdateGaze();
                Assert.IsNull(gaze.Target);
                gaze.TriggerUp();

                Assert.AreEqual(1, clicked, "Deliberately looking far away before release must still cancel the click.");
            }
            finally
            {
                Object.DestroyImmediate(emptyGo);
                Object.DestroyImmediate(canvasGo);
                Object.DestroyImmediate(headGo);
            }
        }

        [Test]
        public void VoiceDictation_FormatsAppendedTextAndAnimatesGlowWhileListening()
        {
            Assert.AreEqual("ciao", VoiceDictation.FormatDictatedAppend("", "  ciao  "));
            Assert.AreEqual(" mondo", VoiceDictation.FormatDictatedAppend("ciao", "mondo"));
            Assert.AreEqual("mondo", VoiceDictation.FormatDictatedAppend("ciao ", "mondo"));
            Assert.AreEqual("", VoiceDictation.FormatDictatedAppend("ciao", "   "));

            var off = VoiceDictation.ComputeButtonVisuals(listening: false, voiceLevel01: 0.9f, timeSec: 1f);
            Assert.AreEqual(0f, off.haloColor.a, 1e-4f);
            Assert.AreEqual(1f, off.haloScale, 1e-4f);

            var on = VoiceDictation.ComputeButtonVisuals(listening: true, voiceLevel01: 0.8f, timeSec: 1f);
            Assert.Greater(on.haloColor.a, 0.3f);
            Assert.Greater(on.haloScale, 1.04f);
        }

        [Test]
        public void PassthroughMovingCameraSetting_DisablesReprojectionWhenFixedToScreen()
        {
            Assert.IsTrue(PassthroughController.ShouldReprojectCamera(sixDof: true, isMono: false, movingCamera: true));
            Assert.IsFalse(PassthroughController.ShouldReprojectCamera(sixDof: true, isMono: false, movingCamera: false));
            Assert.IsFalse(PassthroughController.ShouldReprojectCamera(sixDof: false, isMono: false, movingCamera: true));
            Assert.IsFalse(PassthroughController.ShouldReprojectCamera(sixDof: true, isMono: true, movingCamera: true));
        }

        [Test]
        public void WatchRotary_ScrollsLookedAtScreenAndNeverResizes()
        {
            WatchGrabController.Release();
            var root = new GameObject("ScrollParent", typeof(RectTransform));
            var child = new GameObject("ScrollChild", typeof(RectTransform));
            var srGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect));
            var contentGo = new GameObject("Content", typeof(RectTransform));
            var headGo = new GameObject("Head");
            var canvasGo = new GameObject("FloatingWindow", typeof(RectTransform), typeof(Canvas), typeof(GazeCanvas));
            try
            {
                child.transform.SetParent(root.transform, false);
                var stub = root.AddComponent<StubWatchScrollable>();
                Assert.IsTrue(PinchRouter.TryScrollTarget(child, 0.5f));
                Assert.AreEqual(0.5f, stub.LastSteps, 1e-4f);

                var srRect = (RectTransform)srGo.transform;
                srRect.sizeDelta = new Vector2(100f, 200f);
                var contentRect = (RectTransform)contentGo.transform;
                contentRect.SetParent(srRect, false);
                contentRect.sizeDelta = new Vector2(100f, 500f);
                contentRect.anchoredPosition = Vector2.zero;
                var sr = srGo.GetComponent<ScrollRect>();
                sr.viewport = srRect;
                sr.content = contentRect;
                sr.vertical = true;
                sr.horizontal = false;

                Assert.IsTrue(PinchRouter.TryScrollTarget(contentGo, 0.5f));
                Assert.AreEqual(70f, contentRect.anchoredPosition.y, 1e-2f);
                Assert.IsTrue(PinchRouter.TryScrollTarget(contentGo, -2f));
                Assert.AreEqual(0f, contentRect.anchoredPosition.y, 1e-2f);

                var initialScale = Vector3.one * 0.62f;
                canvasGo.transform.localScale = initialScale;
                Assert.IsFalse(WatchGrabController.TryHandleRotary(1f, headGo.transform));
                Assert.IsFalse(PinchRouter.TryScrollTarget(canvasGo, 1f));
                Assert.AreEqual(initialScale, canvasGo.transform.localScale, "Crown must never resize windows.");
            }
            finally
            {
                Object.DestroyImmediate(canvasGo);
                Object.DestroyImmediate(headGo);
                Object.DestroyImmediate(srGo);
                Object.DestroyImmediate(root);
            }
        }

        sealed class StubWatchScrollable : MonoBehaviour, IWatchScrollable
        {
            public float LastSteps { get; private set; }

            public bool TryHandleWatchScroll(float rotarySteps)
            {
                LastSteps = rotarySteps;
                return true;
            }
        }

        [Test]
        public void RoomBoundary_SuppressesPlaneDetectionAndCrossesWhenScanDisabled()
        {
            Assert.IsFalse(RoomBoundary.ShouldRunPlaneDetection(
                sixDof: true, roomScanEnabled: false, scanning: true, continuousPlacement: true, showAll: false));
            Assert.IsFalse(RoomBoundary.ShouldShowScanGrid(
                roomScanEnabled: false, showAll: false, scanning: true, continuousPlacement: false, manualGrid: true));

            Assert.IsTrue(RoomBoundary.ShouldRunPlaneDetection(
                sixDof: true, roomScanEnabled: false, scanning: false, continuousPlacement: false, showAll: true));
            Assert.IsTrue(RoomBoundary.ShouldShowScanGrid(
                roomScanEnabled: false, showAll: true, scanning: false, continuousPlacement: false, manualGrid: false));
            Assert.IsTrue(RoomBoundary.ShouldRunPlaneDetection(
                sixDof: true, roomScanEnabled: true, scanning: false, continuousPlacement: true, showAll: false));
            Assert.IsTrue(RoomBoundary.ShouldShowScanGrid(
                roomScanEnabled: true, showAll: false, scanning: true, continuousPlacement: false, manualGrid: false));
        }

        [Test]
        public void EnvironmentBubblePicker_UsesVisionPro454HoneycombAndSwitchesWithoutActivatingFirst()
        {
            var rows = AppLibrary.EnvironmentRowCounts(13);
            CollectionAssert.AreEqual(new[] { 4, 5, 4 }, rows);

            var gridSize = AppLibrary.EnvironmentGridSize(13);
            var positions = new Vector2[13];
            for (var i = 0; i < 13; i++)
            {
                positions[i] = AppLibrary.EnvironmentBubblePosition(i, 13);
                Assert.LessOrEqual(Mathf.Abs(positions[i].x) + AppLibrary.k_EnvCellWidth * 0.5f,
                    gridSize.x * 0.5f - 15.9f, $"Bubble {i} overflowed horizontally.");
                Assert.LessOrEqual(Mathf.Abs(positions[i].y) + AppLibrary.k_EnvCellHeight * 0.5f,
                    gridSize.y * 0.5f - 15.9f, $"Bubble {i} overflowed vertically.");
            }

            // Center-row middle bubble stays centered, and no two circular bubbles overlap.
            Assert.AreEqual(Vector2.zero, positions[6]);
            for (var i = 0; i < 13; i++)
            {
                for (var j = i + 1; j < 13; j++)
                {
                    Assert.GreaterOrEqual(Vector2.Distance(positions[i], positions[j]), AppLibrary.k_EnvBubbleSize,
                        $"Bubbles {i} and {j} overlapped.");
                }
            }

            // Clicking Ambienti opens the picker instead of entering 360 isolation immediately.
            var envHost = new GameObject("EnvHost");
            var pickerToggleCount = 0;
            void OnToggle() => pickerToggleCount++;
            try
            {
                SettingsPanelHub.EnvironmentsToggleRequested += OnToggle;
                var env = envHost.AddComponent<EnvironmentManager>();
                env.EnsureInitialized();
                Assert.IsFalse(EnvironmentManager.IsIsolated);

                env.OpenPicker();
                Assert.AreEqual(1, pickerToggleCount);
                Assert.IsFalse(EnvironmentManager.IsIsolated,
                    "Ambienti button should show the bubble picker first before activating an environment.");
            }
            finally
            {
                SettingsPanelHub.EnvironmentsToggleRequested -= OnToggle;
                Object.DestroyImmediate(envHost);
            }
        }

        [Test]
        public void NotificationCenter_FocusLayerGazeFollowAndBlurLifecycle()
        {
            var host = new GameObject("NotifCenterHost");
            var rigGo = new GameObject("StereoRigHost");
            var head = new GameObject("Head");
            try
            {
                head.transform.position = new Vector3(0.5f, 1.6f, -0.2f);
                head.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
                var fusion = head.AddComponent<HeadPoseFusion>();
                var rig = rigGo.AddComponent<StereoRig>();
                var notif = host.AddComponent<NotificationCenterWindow>();

                typeof(NotificationCenterWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(notif, fusion);
                typeof(NotificationCenterWindow)
                    .GetField("m_Rig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(notif, rig);

                notif.OpenOrBringToFront();

                Assert.IsTrue(notif.IsShown);
                Assert.IsTrue(SettingsPanelHub.IsNotificationCenterOpen);
                Assert.IsTrue(GazePointer.OverlayCanvasesOnly);
                Assert.AreEqual((1 << StereoRig.FocusOverlayLayer) | (1 << StereoRig.FullscreenOverlayLayer),
                    GazeCanvas.AllowedLayerMask);
                Assert.IsNotNull(notif.Panel);
                Assert.AreEqual(StereoRig.FocusOverlayLayer, notif.Panel.gameObject.layer);
                Assert.IsTrue(FloatingWindowHandle.IsExcluded(notif.Panel));
                Assert.IsNotNull(notif.Panel.Find("Close"), "Notification Center should provide a bottom Close button");

                // Placed directly ahead of the head along its facing direction.
                var toPanel = (notif.Panel.position - head.transform.position).normalized;
                Assert.Greater(Vector3.Dot(toPanel, head.transform.forward), 0.98f);

                // Closing releases focus lock and resets NotificationCenterOpen flag.
                notif.Hide();
                Assert.IsFalse(notif.IsShown);
                Assert.IsFalse(SettingsPanelHub.IsNotificationCenterOpen);
                Assert.IsFalse(GazePointer.OverlayCanvasesOnly);
                Assert.AreEqual(~0, GazeCanvas.AllowedLayerMask);
            }
            finally
            {
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyNotificationCenterOpen(false);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(rigGo);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void StereoRig_BackgroundBlurClampsAndDefersToFullscreenBackdrop()
        {
            var rigGo = new GameObject("StereoRigBlurTest");
            var tex = new Texture2D(4, 4);
            var distortionShader = Shader.Find("CardboardXR/Distortion");
            Material[] mats = null;
            try
            {
                var rig = rigGo.AddComponent<StereoRig>();
                if (distortionShader != null)
                {
                    mats = new[]
                    {
                        new Material(distortionShader),
                        new Material(distortionShader),
                    };
                    var matsField = typeof(StereoRig).GetField("m_Materials",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    var backing = matsField?.GetValue(rig) as Material[];
                    if (backing != null && backing.Length >= 2)
                    {
                        backing[0] = mats[0];
                        backing[1] = mats[1];
                    }
                }

                void AssertNoCompositorBlur()
                {
                    if (mats == null)
                        return;
                    foreach (var m in mats)
                        Assert.AreEqual(0f, m.GetFloat("_BlurAmount"), 1e-5f,
                            "Compositor distortion shader must never sample unassigned _BlurTex.");
                }

                // Multi-frame consecutive fade updates must keep driving SpatialFocusBackdrop and never _BlurAmount.
                rig.SetBackgroundBlur(0.25f);
                Assert.AreEqual(0.25f, SpatialFocusBackdrop.Amount, 1e-5f);
                AssertNoCompositorBlur();

                rig.SetBackgroundBlur(1.8f);
                Assert.AreEqual(1f, rig.BackgroundBlur, 1e-5f);
                Assert.IsTrue(rig.IsBackgroundBlurActive);
                Assert.AreEqual(1f, SpatialFocusBackdrop.Amount, 1e-5f);
                AssertNoCompositorBlur();

                // Fullscreen backdrop takes precedence over background blur.
                rig.SetFullscreenBackdrop(tex);
                Assert.IsFalse(rig.IsBackgroundBlurActive);
                Assert.AreEqual(0f, SpatialFocusBackdrop.Amount, 1e-5f);
                AssertNoCompositorBlur();

                rig.ClearFullscreenBackdrop();
                Assert.IsTrue(rig.IsBackgroundBlurActive);
                Assert.AreEqual(1f, SpatialFocusBackdrop.Amount, 1e-5f);
                AssertNoCompositorBlur();

                rig.SetBackgroundBlur(-0.5f);
                Assert.AreEqual(0f, rig.BackgroundBlur, 1e-5f);
                Assert.IsFalse(rig.IsBackgroundBlurActive);
                Assert.AreEqual(0f, SpatialFocusBackdrop.Amount, 1e-5f);
                AssertNoCompositorBlur();
            }
            finally
            {
                SpatialFocusBackdrop.ResetAll();
                if (mats != null)
                {
                    foreach (var m in mats)
                    {
                        if (m != null)
                            Object.DestroyImmediate(m);
                    }
                }
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void SpatialWindowVisuals_BlobShadowScalesAndFadesWithWindowHeight()
        {
            const float floorY = -1.6f;
            SpatialWindowVisuals.EvaluateBlobShadow(-1.2f, -0.7f, floorY, 1.4f, out var lowW, out var lowD, out var lowA);
            SpatialWindowVisuals.EvaluateBlobShadow(0.6f, 1.1f, floorY, 1.4f, out var highW, out var highD, out var highA);

            Assert.Greater(highW, lowW, "Higher window should cast a wider shadow");
            Assert.Greater(highD, lowD);
            Assert.Greater(lowA, highA, "Lower window should cast a darker shadow");
            Assert.Greater(highA, 0.02f);

            SpatialWindowVisuals.EvaluateBlobShadow(-2.0f, -1.7f, floorY, 1.4f, out _, out _, out var belowA);
            Assert.AreEqual(0f, belowA, 1e-5f);

            var head = new GameObject("Head");
            var panel = M3.Canvas("Shadow Window", null, new Vector2(800f, 450f), 1.75f, M3Theme.SurfaceContainer);
            var visuals = SpatialWindowVisuals.Attach(panel);
            try
            {
                panel.position = new Vector3(0.3f, -0.4f, 1.8f);
                visuals.UpdateVisuals(head.transform, floorY, 0f);
                Assert.IsNotNull(visuals.ShadowObject);
                var shadowRenderer = visuals.ShadowObject.GetComponent<MeshRenderer>();
                Assert.IsTrue(shadowRenderer.enabled);
                Assert.AreEqual(floorY + SpatialWindowVisuals.k_ShadowFloorLift, visuals.ShadowObject.transform.position.y, 1e-4f);
                var lowLiveW = visuals.ShadowObject.transform.localScale.x;
                var lowLiveA = visuals.CurrentShadowAlpha;

                panel.position = new Vector3(0.3f, 0.9f, 1.8f);
                visuals.UpdateVisuals(head.transform, floorY, 0f);
                Assert.Greater(visuals.ShadowObject.transform.localScale.x, lowLiveW);
                Assert.Less(visuals.CurrentShadowAlpha, lowLiveA);

                panel.gameObject.SetActive(false);
                visuals.UpdateVisuals(head.transform, floorY, 0f);
                Assert.IsFalse(shadowRenderer.enabled);
                Assert.AreEqual(0f, visuals.CurrentShadowAlpha, 1e-5f);
            }
            finally
            {
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void SpatialWindowVisuals_DepthDimmingDimsDistantWindowsAndKeepsForegroundBright()
        {
            Assert.AreEqual(1f, SpatialWindowVisuals.ComputeDepthBrightness(0.8f), 1e-5f);
            Assert.AreEqual(1f, SpatialWindowVisuals.ComputeDepthBrightness(1.5f), 1e-5f);
            var mid = SpatialWindowVisuals.ComputeDepthBrightness(2.7f);
            var far = SpatialWindowVisuals.ComputeDepthBrightness(4.5f);
            Assert.That(mid, Is.InRange(0.80f, 0.94f));
            Assert.AreEqual(SpatialWindowVisuals.k_MinDepthBrightness, far, 1e-4f);
            Assert.Less(far, mid);

            var head = new GameObject("Head");
            var panel = M3.Canvas("Dimming Window", null, new Vector2(800f, 450f), 1.75f, M3Theme.SurfaceContainer);
            var card = M3.Surface("Card", panel, Vector2.zero, new Vector2(200f, 100f), M3Theme.SurfaceContainerHigh, 16f);
            var visuals = SpatialWindowVisuals.Attach(panel);
            try
            {
                panel.position = new Vector3(0f, 0f, 1.2f);
                visuals.UpdateVisuals(head.transform, -1.6f, 0f);
                Assert.AreEqual(1f, visuals.CurrentDepthBrightness, 1e-4f);
                Assert.AreEqual(1f, card.canvasRenderer.GetColor().r, 1e-4f);

                panel.position = new Vector3(0f, 0f, 4.2f);
                visuals.UpdateVisuals(head.transform, -1.6f, 0f);
                Assert.AreEqual(SpatialWindowVisuals.k_MinDepthBrightness, visuals.CurrentDepthBrightness, 1e-4f);
                Assert.AreEqual(SpatialWindowVisuals.k_MinDepthBrightness, card.canvasRenderer.GetColor().r, 1e-4f);
            }
            finally
            {
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void SpatialWindowVisuals_PerspectiveScaleBoostsFarWindowsBy20To30Percent()
        {
            Assert.AreEqual(1f, SpatialWindowVisuals.ComputePerspectiveScale(1.0f, 1.75f), 1e-5f);
            Assert.AreEqual(1f, SpatialWindowVisuals.ComputePerspectiveScale(1.75f, 1.75f), 1e-5f);
            var atDouble = SpatialWindowVisuals.ComputePerspectiveScale(3.50f, 1.75f);
            var veryFar = SpatialWindowVisuals.ComputePerspectiveScale(12.0f, 1.75f);
            Assert.That(atDouble, Is.InRange(1.20f, 1.30f));
            Assert.Greater(veryFar, atDouble);
            Assert.LessOrEqual(veryFar, 1f + SpatialWindowVisuals.k_MaxPerspectiveBoost + 1e-4f);

            var head = new GameObject("Head");
            var panel = M3.Canvas("Perspective Window", null, new Vector2(800f, 450f), 1.75f, M3Theme.SurfaceContainer);
            var visuals = SpatialWindowVisuals.Attach(panel);
            try
            {
                var baseUnit = M3Theme.DpToMeters(1f, 1.75f);
                panel.position = new Vector3(0f, 0f, 3.50f);
                visuals.UpdateVisuals(head.transform, -1.6f, 0f);

                Assert.That(visuals.CurrentPerspectiveScale, Is.InRange(1.20f, 1.30f));
                Assert.AreEqual(baseUnit * visuals.CurrentPerspectiveScale, panel.localScale.x, 1e-5f);
                Assert.AreEqual(baseUnit, M3Fade.GetBaseScale(panel.gameObject).x, 1e-5f);
            }
            finally
            {
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void SpatialWindowVisuals_GyroReflectionOffsetIsContinuousAcrossFullTurn()
        {
            var a = SpatialWindowVisuals.ComputeGyroReflectionOffset(Quaternion.Euler(0f, 179.9f, 0f));
            var b = SpatialWindowVisuals.ComputeGyroReflectionOffset(Quaternion.Euler(0f, -179.9f, 0f));
            var wrappedXDiff = Mathf.Abs(Mathf.Repeat(a.x - b.x + 0.5f, 1f) - 0.5f);
            Assert.Less(wrappedXDiff, 0.01f, "Horizontal gyro reflection UV should wrap seamlessly across +-180 yaw");

            var flat = SpatialWindowVisuals.ComputeGyroReflectionOffset(Quaternion.identity);
            var pitched = SpatialWindowVisuals.ComputeGyroReflectionOffset(Quaternion.Euler(-30f, 0f, 0f));
            Assert.Greater(Mathf.Abs(pitched.y - flat.y), 0.1f);
        }

        [Test]
        public void WatchGrabController_ClampsDragDistanceTo06To35MetersOnlyWhileDragging()
        {
            Assert.AreEqual(0.60f, WatchGrabController.ClampDragDistance(0.15f), 1e-5f);
            Assert.AreEqual(2.00f, WatchGrabController.ClampDragDistance(2.00f), 1e-5f);
            Assert.AreEqual(3.50f, WatchGrabController.ClampDragDistance(9.00f), 1e-5f);

            var head = new GameObject("Head");
            var panel = M3.Canvas("Drag Clamp Window", null, new Vector2(800f, 450f), 1.75f, M3Theme.SurfaceContainer);
            try
            {
                WatchGrabController.Release();
                panel.position = new Vector3(0f, 0f, 0.25f);
                WatchGrabController.ToggleGrabPanel(panel, head.transform);
                Assert.IsTrue(WatchGrabController.IsGrabbing);

                // Push way past 3.5m -> clamped at 3.50m while dragging.
                WatchGrabController.TryHandleRotary(100f, head.transform);
                Assert.AreEqual(3.50f, Vector3.Distance(head.transform.position, panel.position), 1e-3f);

                // Pull way closer than 0.6m -> clamped at 0.60m while dragging.
                WatchGrabController.TryHandleRotary(-100f, head.transform);
                Assert.AreEqual(0.60f, Vector3.Distance(head.transform.position, panel.position), 1e-3f);

                // Position at 2.20m and release (anchor in space).
                WatchGrabController.TryHandleRotary((2.20f - 0.60f) / 0.18f, head.transform);
                var pinnedPos = panel.position;
                WatchGrabController.Release();
                Assert.IsFalse(WatchGrabController.IsGrabbing);

                // Walking far away (8.2m) after releasing does NOT pull or clamp the anchored window.
                head.transform.position = new Vector3(0f, 0f, -6.0f);
                Assert.AreEqual(pinnedPos, panel.position);
                Assert.Greater(Vector3.Distance(head.transform.position, panel.position), 8.0f);
            }
            finally
            {
                WatchGrabController.Release();
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void SpatialAudioEngine_BinauralHrtfProducesCorrectItdIldHeadShadowAndRearCue()
        {
            var listenerPos = Vector3.zero;
            var listenerRot = Quaternion.identity;

            var rightParams = SpatialAudioEngine.ComputeBinauralParams(listenerPos, listenerRot, new Vector3(1.5f, 0f, 0.2f), 48000f);
            Assert.Greater(rightParams.RightGain, rightParams.LeftGain);
            Assert.Greater(rightParams.LeftDelaySamples, rightParams.RightDelaySamples);
            Assert.Greater(rightParams.LeftDelaySamples, 5f);
            Assert.Less(rightParams.LeftCutoffHz, rightParams.RightCutoffHz);

            var leftParams = SpatialAudioEngine.ComputeBinauralParams(listenerPos, listenerRot, new Vector3(-1.5f, 0f, 0.2f), 48000f);
            Assert.Greater(leftParams.LeftGain, leftParams.RightGain);
            Assert.Greater(leftParams.RightDelaySamples, leftParams.LeftDelaySamples);
            Assert.Less(leftParams.RightCutoffHz, leftParams.LeftCutoffHz);

            var frontParams = SpatialAudioEngine.ComputeBinauralParams(listenerPos, listenerRot, new Vector3(0f, 0f, 1.5f), 48000f);
            var backParams = SpatialAudioEngine.ComputeBinauralParams(listenerPos, listenerRot, new Vector3(0f, 0f, -1.5f), 48000f);
            Assert.AreEqual(1f, frontParams.RearPresence, 1e-4f);
            Assert.Less(backParams.RearPresence, 0.8f);

            var farParams = SpatialAudioEngine.ComputeBinauralParams(listenerPos, listenerRot, new Vector3(0f, 0f, 5.0f), 48000f);
            Assert.Less(farParams.DistanceAttenuation, frontParams.DistanceAttenuation);

            var notifSamples = SpatialAudioEngine.BuildClipSamples(SpatialUiSound.Notification, 44100);
            Assert.Greater(notifSamples.Length, 4410);

            foreach (var envSound in new[] { SpatialUiSound.EnvironmentEnter, SpatialUiSound.EnvironmentExit, SpatialUiSound.EnvironmentChange })
            {
                var samples = SpatialAudioEngine.BuildClipSamples(envSound, 44100);
                Assert.Greater(samples.Length, 4410);
                var maxAbs = 0f;
                for (var i = 0; i < samples.Length; i++)
                    maxAbs = Mathf.Max(maxAbs, Mathf.Abs(samples[i]));
                Assert.Greater(maxAbs, 0.01f);
                Assert.LessOrEqual(maxAbs, 1f);
            }
        }

        [Test]
        public void StereoRig_FixedFoveatedRenderingComputesExactUvTransformAndSavesGpuShading()
        {
            var lens = new LensDistortion(ViewerParams.CardboardV1, 0.1466f, 0.0657f);
            var fullFov = lens.GetFieldOfView(Eye.Left);
            var rect = StereoRig.ComputeFoveaUvTransform(fullFov, StereoRig.k_DefaultFoveaRatio, out var foveaFov);

            Assert.Less(foveaFov.x, fullFov.x);
            Assert.Less(foveaFov.y, fullFov.y);
            Assert.Greater(rect.z, 1.5f);
            Assert.Greater(rect.w, 1.5f);

            // Optical center in peripheral UV maps identically onto optical center of fovea UV.
            var tanL = Mathf.Tan(fullFov.x);
            var tanR = Mathf.Tan(fullFov.y);
            var uOpticalPeriph = tanL / (tanL + tanR);
            var uOpticalFovea = (uOpticalPeriph - rect.x) * rect.z;
            Assert.AreEqual(uOpticalPeriph, uOpticalFovea, 1e-4f);

            var shadingRatio = StereoRig.EstimateFoveatedShadingRatio(
                StereoRig.k_DefaultPeripheralScale, StereoRig.k_DefaultFoveaRatio, 2);
            Assert.LessOrEqual(shadingRatio, 0.65f, "FFR should cut GPU fragment shading by >= 35%");
        }

        [Test]
        public void ThermalFramePacer_CapsFpsAndStepsDownUnderThermalLoadWithHysteresis()
        {
            // Cool 120 Hz screen in 3DoF caps at 90 FPS (never uncapped 120).
            var cool90 = ThermalFramePacer.ComputeTargetPacing(120f, 0, 0.1f, "nominal", isSixDof: false, 0, 60, 60f);
            Assert.AreEqual(90, cool90.TargetFps);
            Assert.AreEqual(1.0f, cool90.PeripheralScaleMultiplier, 1e-4f);

            // 6DoF stays capped at 60 FPS for battery & camera thermal balance.
            var sixDofCool = ThermalFramePacer.ComputeTargetPacing(120f, 0, 0.1f, "nominal", isSixDof: true, 0, 60, 60f);
            Assert.AreEqual(60, sixDofCool.TargetFps);

            // Light thermal warning drops 90 -> 60 FPS.
            var warm = ThermalFramePacer.ComputeTargetPacing(120f, 1, 0.70f, "fair", isSixDof: false, 0, 90, 0f);
            Assert.AreEqual(60, warm.TargetFps);

            // Moderate/severe thermal warning also trims peripheral FFR scale.
            var hot = ThermalFramePacer.ComputeTargetPacing(120f, 2, 0.90f, "serious", isSixDof: false, 0, 60, 0f);
            Assert.AreEqual(60, hot.TargetFps);
            Assert.Less(hot.PeripheralScaleMultiplier, 0.90f);

            // Cooldown hysteresis holds 60 FPS below 45s and steps back up afterwards.
            var recovering = ThermalFramePacer.ComputeTargetPacing(120f, 0, 0.20f, "nominal", isSixDof: false, 0, 60, 20f);
            Assert.AreEqual(60, recovering.TargetFps);
            var recovered = ThermalFramePacer.ComputeTargetPacing(120f, 0, 0.20f, "nominal", isSixDof: false, 0, 60, 50f);
            Assert.AreEqual(90, recovered.TargetFps);
        }

        [Test]
        public void PhoneAppShortcutStore_LaunchNotificationCarriesNotificationKey()
        {
            var prevHandler = PhoneAppShortcutStore.DirectLaunchHandler;
            var prevPending = PhoneAppShortcutStore.PendingDirectLaunch;
            try
            {
                PhoneAppShortcutStore.DirectLaunchHandler = null;
                PhoneAppShortcutStore.PendingDirectLaunch = null;

                StarredPhoneApp? received = null;
                PhoneAppShortcutStore.DirectLaunchHandler = app => { received = app; return true; };

                Assert.IsTrue(PhoneAppShortcutStore.LaunchNotification(
                    null, " com.whatsapp ", "WhatsApp", "0|com.whatsapp|123|null|1000"));
                Assert.IsTrue(received.HasValue);
                Assert.AreEqual("com.whatsapp", received.Value.PackageName);
                Assert.AreEqual("WhatsApp", received.Value.Label);
                Assert.AreEqual("0|com.whatsapp|123|null|1000", received.Value.NotificationKey);
            }
            finally
            {
                PhoneAppShortcutStore.DirectLaunchHandler = prevHandler;
                PhoneAppShortcutStore.PendingDirectLaunch = prevPending;
            }
        }

        [Test]
        public void DynamicPill_RestToExpandedSpringOpacityAndDownwardHitboxHysteresis()
        {
            Assert.AreEqual(40f, SettingsSummoner.k_LookUpBarPitchDeg, 1e-3f);
            Assert.AreEqual(30f, NotificationBannerRules.k_FreezeAnchorPitchDeg, 1e-3f);
            Assert.Less(NotificationBannerRules.k_FreezeAnchorPitchDeg, SettingsSummoner.k_LookUpBarPitchDeg);
            Assert.AreEqual(SettingsSummoner.k_PillRestOpacity, SettingsSummoner.ComputeDynamicPillOpacity(0f), 1e-3f);
            Assert.AreEqual(SettingsSummoner.k_PillExpandedOpacity, SettingsSummoner.ComputeDynamicPillOpacity(1f), 1e-3f);
            Assert.GreaterOrEqual(SettingsSummoner.k_PillRestOpacity, 0.70f);
            Assert.GreaterOrEqual(SettingsSummoner.k_PillExpandedOpacity, 0.94f);

            var v = 0f;
            var vel = 0f;
            var dt = 1f / 60f;
            for (var i = 0; i < 60; i++)
                SettingsSummoner.StepDynamicPillSpring(ref v, ref vel, 1f, dt);
            Assert.Greater(v, 0.94f);
            Assert.Less(v, 1.12f);

            SettingsSummoner.ComputeDynamicPillHitbox(new Vector2(186f, 52f), expanded: false, out var restSize, out var restOffset);
            SettingsSummoner.ComputeDynamicPillHitbox(new Vector2(540f, 72f), expanded: true, out var expSize, out var expOffset);
            Assert.AreEqual(0f, restOffset.y, 1e-3f);
            Assert.Greater(expSize.y, restSize.y);
            Assert.Less(expOffset.y, -15f);

            // Procedural iOS switches icon sprite is valid and non-empty.
            var switchesSprite = M3Shapes.ControlCenterSwitches;
            Assert.IsNotNull(switchesSprite);
            Assert.Greater(switchesSprite.texture.width, 32);
        }

        [Test]
        public void ControlCenter_ThreeColumnLayoutDropTransitionAndDualCloseMethods()
        {
            var pillPos = new Vector3(0f, 2.24f, 1.10f);
            var targetPos = new Vector3(0f, 1.55f, ControlCenterWindow.k_Distance);
            ControlCenterWindow.EvaluateDropTransition(0f, pillPos, targetPos, out var pos0, out var scale0, out var alpha0);
            ControlCenterWindow.EvaluateDropTransition(1f, pillPos, targetPos, out var pos1, out var scale1, out var alpha1);
            Assert.Less(Vector3.Distance(pos0, pillPos), 1e-4f);
            Assert.Less(Vector3.Distance(pos1, targetPos), 1e-4f);
            Assert.Less(scale0, 0.35f);
            Assert.AreEqual(1f, scale1, 1e-4f);
            Assert.AreEqual(0f, alpha0, 1e-4f);
            Assert.AreEqual(1f, alpha1, 1e-4f);

            var host = new GameObject("ControlCenterHost");
            var head = new GameObject("Head");
            var rigGo = new GameObject("Rig");
            try
            {
                head.transform.position = new Vector3(0f, 1.6f, 0f);
                var fusion = head.AddComponent<HeadPoseFusion>();
                var rig = rigGo.AddComponent<StereoRig>();
                var cc = host.AddComponent<ControlCenterWindow>();

                typeof(ControlCenterWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, fusion);
                typeof(ControlCenterWindow)
                    .GetField("m_Rig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, rig);

                cc.OpenOrBringToFront();
                Assert.IsTrue(cc.IsShown);
                Assert.IsTrue(SettingsPanelHub.IsControlCenterOpen);
                Assert.IsNotNull(cc.LeftPanel);
                Assert.IsNotNull(cc.Panel);
                Assert.IsNotNull(cc.RightPanel);
                Assert.AreNotSame(cc.LeftPanel, cc.Panel);
                Assert.AreNotSame(cc.Panel, cc.RightPanel);
                Assert.AreEqual(StereoRig.FocusOverlayLayer, cc.LeftPanel.gameObject.layer);
                Assert.AreEqual(StereoRig.FocusOverlayLayer, cc.Panel.gameObject.layer);
                Assert.AreEqual(StereoRig.FocusOverlayLayer, cc.RightPanel.gameObject.layer);

                // Verify all 3 separate windows sit on an arc facing the head (side windows angle inward).
                ControlCenterWindow.EvaluateArcPanelPose(head.transform.position, 0f, ControlCenterWindow.k_LeftYawOffsetDeg,
                    out var arcLeftPos, out var arcLeftRot);
                ControlCenterWindow.EvaluateArcPanelPose(head.transform.position, 0f, 0f,
                    out var arcCenterPos, out var arcCenterRot);
                ControlCenterWindow.EvaluateArcPanelPose(head.transform.position, 0f, ControlCenterWindow.k_RightYawOffsetDeg,
                    out var arcRightPos, out var arcRightRot);
                Assert.Greater(Vector3.Dot(arcLeftRot * Vector3.forward, (arcLeftPos - head.transform.position).normalized), 0.999f);
                Assert.Greater(Vector3.Dot(arcCenterRot * Vector3.forward, (arcCenterPos - head.transform.position).normalized), 0.999f);
                Assert.Greater(Vector3.Dot(arcRightRot * Vector3.forward, (arcRightPos - head.transform.position).normalized), 0.999f);
                Assert.AreEqual(Mathf.Abs(ControlCenterWindow.k_LeftYawOffsetDeg), Quaternion.Angle(arcLeftRot, arcCenterRot), 0.25f);
                Assert.AreEqual(Mathf.Abs(ControlCenterWindow.k_RightYawOffsetDeg), Quaternion.Angle(arcRightRot, arcCenterRot), 0.25f);

                // Ensure the 3 arc windows have clean air gap without overlapping edges.
                var mPerDp = M3Theme.DpToMeters(1f, ControlCenterWindow.k_Distance);
                var leftRightEdge = arcLeftPos + (arcLeftRot * Vector3.right) * (ControlCenterWindow.k_LeftPanelWidth * 0.5f * mPerDp);
                var centerLeftEdge = arcCenterPos - (arcCenterRot * Vector3.right) * (ControlCenterWindow.k_CenterPanelWidth * 0.5f * mPerDp);
                var centerRightEdge = arcCenterPos + (arcCenterRot * Vector3.right) * (ControlCenterWindow.k_CenterPanelWidth * 0.5f * mPerDp);
                var rightLeftEdge = arcRightPos - (arcRightRot * Vector3.right) * (ControlCenterWindow.k_RightPanelWidth * 0.5f * mPerDp);
                Assert.GreaterOrEqual(centerLeftEdge.x - leftRightEdge.x, 0.06f,
                    "Left and Center Control Center panels must have clean gap without overlapping.");
                Assert.GreaterOrEqual(rightLeftEdge.x - centerRightEdge.x, 0.06f,
                    "Center and Right Control Center panels must have clean gap without overlapping.");

                // Verify widgets live in their own 3 separate windows and sit left / center / right in world space.
                Assert.IsNotNull(cc.VolumeSlider);
                Assert.IsNotNull(cc.BrightnessSlider);
                Assert.IsTrue(cc.VolumeSlider.transform.IsChildOf(cc.LeftPanel));
                Assert.IsTrue(cc.BrightnessSlider.transform.IsChildOf(cc.LeftPanel));
                Assert.IsNotNull(cc.WifiButton);
                Assert.IsNotNull(cc.BluetoothButton);
                Assert.IsNotNull(cc.DndButton);
                Assert.IsNotNull(cc.NightLightButton);
                Assert.IsNotNull(cc.PassthroughButton);
                Assert.IsNotNull(cc.TravelModeButton);
                Assert.IsNotNull(cc.RecenterButton);
                Assert.IsNotNull(cc.TorchButton);
                Assert.IsTrue(cc.WifiButton.transform.IsChildOf(cc.Panel));
                Assert.IsTrue(cc.NightLightButton.transform.IsChildOf(cc.Panel));
                Assert.IsTrue(cc.TravelModeButton.transform.IsChildOf(cc.Panel));
                Assert.IsTrue(cc.RecenterButton.transform.IsChildOf(cc.Panel));
                Assert.IsNotNull(cc.PrevMediaButton);
                Assert.IsNotNull(cc.PlayPauseMediaButton);
                Assert.IsNotNull(cc.NextMediaButton);
                Assert.IsTrue(cc.PlayPauseMediaButton.transform.IsChildOf(cc.RightPanel));
                Assert.Greater(cc.RightPanel.sizeDelta.x, cc.RightPanel.sizeDelta.y,
                    "Control Center Media card must be a horizontal rectangle.");
                Assert.IsNotNull(cc.MediaArtRect);
                Assert.AreEqual(cc.MediaArtRect.sizeDelta.x, cc.MediaArtRect.sizeDelta.y, 1e-3f,
                    "Album art container inside the horizontal media card must be square (1:1).");

                var volRt = (RectTransform)cc.VolumeSlider.transform;
                var wifiRt = (RectTransform)cc.WifiButton.transform;
                var playRt = (RectTransform)cc.PlayPauseMediaButton.transform;
                var volX = cc.Panel.InverseTransformPoint(volRt.position).x;
                var wifiX = cc.Panel.InverseTransformPoint(wifiRt.position).x;
                var playX = cc.Panel.InverseTransformPoint(playRt.position).x;
                Assert.Less(volX, wifiX - 100f);
                Assert.Greater(playX, wifiX + 100f);

                // Close Method 1: toggling again via the expanded Dynamic Pill icon.
                SettingsPanelHub.ToggleControlCenter();
                Assert.IsFalse(cc.IsShown);
                Assert.IsFalse(SettingsPanelHub.IsControlCenterOpen);

                // Close Method 2: clicking anywhere on the empty/dimmed background outside Control Center.
                cc.OpenOrBringToFront();
                Assert.IsTrue(cc.IsShown);
                typeof(ControlCenterWindow)
                    .GetField("m_OpenedAt", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, Time.unscaledTime - 1f);
                GazePointer.InvokeEmptySpaceClick();
                Assert.IsFalse(cc.IsShown);
                Assert.IsFalse(SettingsPanelHub.IsControlCenterOpen);
            }
            finally
            {
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyControlCenterOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void ControlCenter_TravelModeNightLightAndHorizontalMediaCard()
        {
            var prevTravel = SettingsPanelHub.TravelMode;
            var prevNight = SettingsPanelHub.NightLightEnabled;
            Assert.IsNotNull(M3Shapes.TravelPlane);
            Assert.Greater(M3Shapes.TravelPlane.texture.width, 32);

            var host = new GameObject("ControlCenterTravelHost");
            var head = new GameObject("Head");
            var rigGo = new GameObject("Rig");
            try
            {
                SettingsPanelHub.SetTravelMode(false);
                SettingsPanelHub.SetNightLightEnabled(false);

                head.transform.localPosition = new Vector3(0.4f, 1.6f, -0.3f);
                var fusion = head.AddComponent<HeadPoseFusion>();
                fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);

                var rig = rigGo.AddComponent<StereoRig>();
                var cc = host.AddComponent<ControlCenterWindow>();
                typeof(ControlCenterWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, fusion);
                typeof(ControlCenterWindow)
                    .GetField("m_Rig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, rig);

                cc.OpenOrBringToFront();
                Assert.IsFalse(cc.TravelModeButton.Selected);
                Assert.IsFalse(cc.NightLightButton.Selected);

                Assert.AreEqual("OnTravelModeClicked", cc.TravelModeButton.Button.onClick.GetPersistentMethodName(0));
                Assert.AreEqual("OnNightLightClicked", cc.NightLightButton.Button.onClick.GetPersistentMethodName(0));

                // Toggle Travel Mode ON -> switches HeadPoseFusion to rotational-only 3DoF, preserves head position,
                // and blocks re-entering 6DoF positional tracking until Travel Mode is disabled.
                cc.ToggleTravelMode();
                Assert.IsTrue(SettingsPanelHub.TravelMode);
                Assert.IsTrue(cc.TravelModeButton.Selected);
                fusion.ApplyTravelMode(true);
                Assert.AreEqual(HeadPoseFusion.Mode.ThreeDof, fusion.CurrentMode);
                Assert.Less(Vector3.Distance(head.transform.localPosition, new Vector3(0.4f, 1.6f, -0.3f)), 1e-4f);

                fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                Assert.AreEqual(HeadPoseFusion.Mode.ThreeDof, fusion.CurrentMode,
                    "Travel Mode must prevent 6DoF spatial tracking from re-engaging.");

                // Toggle Night Light ON and verify StereoRig shader warmth tracking.
                cc.ToggleNightLight();
                Assert.IsTrue(SettingsPanelHub.NightLightEnabled);
                Assert.IsTrue(cc.NightLightButton.Selected);
                rig.ApplyNightLight(1f);
                Assert.AreEqual(1f, rig.NightLightAmount, 1e-4f);

                // Toggle Travel Mode OFF -> cleanly restores 6DoF.
                cc.ToggleTravelMode();
                Assert.IsFalse(SettingsPanelHub.TravelMode);
                fusion.ApplyTravelMode(false);
                Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);
            }
            finally
            {
                SettingsPanelHub.SetTravelMode(prevTravel);
                SettingsPanelHub.SetNightLightEnabled(prevNight);
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyControlCenterOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void SpatialFocusBackdrop_RecedesBackgroundWindows15CmAndDimsWithoutDrift()
        {
            var head = new GameObject("Head");
            var bgWindow = new GameObject("BgWindow", typeof(RectTransform), typeof(Canvas));
            var focusWindow = new GameObject("FocusWindow", typeof(RectTransform), typeof(Canvas));
            try
            {
                head.transform.position = Vector3.zero;
                bgWindow.transform.position = new Vector3(0f, 0f, 1.80f);
                focusWindow.transform.position = new Vector3(0f, 0f, 1.40f);
                focusWindow.layer = StereoRig.FocusOverlayLayer;

                var bgVis = bgWindow.AddComponent<SpatialWindowVisuals>();
                var focusVis = focusWindow.AddComponent<SpatialWindowVisuals>();

                SpatialFocusBackdrop.SetAmount(1f);
                for (var i = 0; i < 4; i++)
                {
                    bgVis.UpdateVisuals(head.transform, SpatialWindowVisuals.k_DefaultFloorY, 0f);
                    focusVis.UpdateVisuals(head.transform, SpatialWindowVisuals.k_DefaultFloorY, 0f);
                }

                // Background window recedes exactly 15 cm without drifting frame-over-frame.
                Assert.AreEqual(1.80f + SpatialFocusBackdrop.k_WindowRecedeMeters, bgWindow.transform.position.z, 1e-3f);
                Assert.AreEqual(SpatialFocusBackdrop.k_WindowRecedeMeters, bgVis.CurrentRecedeMeters, 1e-3f);
                Assert.AreEqual(1f, bgVis.CurrentFocusDim, 1e-3f);

                // Focus overlay window stays un-receded and bright.
                Assert.AreEqual(1.40f, focusWindow.transform.position.z, 1e-4f);
                Assert.AreEqual(0f, focusVis.CurrentRecedeMeters, 1e-4f);
                Assert.AreEqual(0f, focusVis.CurrentFocusDim, 1e-4f);

                // Closing backdrop restores the exact original Z distance.
                SpatialFocusBackdrop.SetAmount(0f);
                bgVis.UpdateVisuals(head.transform, SpatialWindowVisuals.k_DefaultFloorY, 0f);
                Assert.AreEqual(1.80f, bgWindow.transform.position.z, 1e-3f);
                Assert.AreEqual(0f, bgVis.CurrentRecedeMeters, 1e-4f);
            }
            finally
            {
                SpatialFocusBackdrop.ResetAll();
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(bgWindow);
                Object.DestroyImmediate(focusWindow);
            }
        }

        [Test]
        public void SpatialFocusBackdrop_PassthroughDimAndDndStateSync()
        {
            SpatialFocusBackdrop.EvaluatePassthroughDim(1f, out var mult, out var blurMix, out var freezeBlur);
            Assert.AreEqual(1f - SpatialFocusBackdrop.k_PassthroughVeilAlpha, mult, 1e-3f);
            Assert.GreaterOrEqual(mult, 0.75f);
            Assert.AreEqual(SpatialFocusBackdrop.k_PassthroughBlurMix, blurMix, 1e-3f);
            Assert.IsTrue(freezeBlur);

            SpatialFocusBackdrop.EvaluateWindowDim(1f, 1f, out var winBright, out var winDesat, out var winRecede);
            Assert.GreaterOrEqual(winBright, 0.75f);
            Assert.LessOrEqual(winDesat, 0.25f);
            Assert.AreEqual(SpatialFocusBackdrop.k_WindowRecedeMeters, winRecede, 1e-4f);

            SpatialFocusBackdrop.EvaluatePassthroughDim(0f, out var multOff, out var blurMixOff, out var freezeOff);
            Assert.AreEqual(1f, multOff, 1e-3f);
            Assert.AreEqual(0f, blurMixOff, 1e-3f);
            Assert.IsFalse(freezeOff);

            var bridgeGo = new GameObject("SysBridgeTest");
            try
            {
                var bridge = bridgeGo.AddComponent<SystemBridge>();
                bridge.SetWifiEnabled(false);
                bridge.SetBluetoothEnabled(false);
                bridge.SetDoNotDisturbEnabled(true);
                bridge.SetMediaVolume(0.35f);
                bridge.SetScreenBrightness(0.60f);

                Assert.IsFalse(bridge.WifiEnabled);
                Assert.IsFalse(bridge.BluetoothEnabled);
                Assert.IsTrue(bridge.DoNotDisturbEnabled);
                Assert.AreEqual(0.35f, bridge.MediaVolume01, 1e-3f);
                Assert.AreEqual(0.60f, bridge.ScreenBrightness01, 1e-3f);
            }
            finally
            {
                Object.DestroyImmediate(bridgeGo);
            }
        }

        [Test]
        public void SpatialWindowVisuals_SilkTetherAndAnchorConnectWindowToFloorShadow()
        {
            Assert.AreEqual(-1.60f, SpatialWindowVisuals.ResolveFloorY(true, false, -1.60f), 1e-4f);
            Assert.AreEqual(-1.60f, SpatialWindowVisuals.ResolveFloorY(false, true, -1.60f), 1e-4f);
            Assert.AreEqual(SpatialWindowVisuals.k_PassthroughFloorY,
                SpatialWindowVisuals.ResolveFloorY(false, false, -1.60f), 1e-4f);

            SpatialWindowVisuals.EvaluateSilkTether(0.05f, -1.15f, 1.8f, isGrabbed: false,
                out var len, out var width, out var alphaRest, out var anchorSize, out var anchorRest);
            SpatialWindowVisuals.EvaluateSilkTether(0.05f, -1.15f, 1.8f, isGrabbed: true,
                out _, out _, out var alphaGrab, out _, out var anchorGrab);
            Assert.Greater(len, 1.0f);
            Assert.Greater(width, 0.008f);
            Assert.Greater(alphaGrab, alphaRest);
            Assert.Greater(anchorSize, 0.08f);
            Assert.Greater(anchorGrab, anchorRest);

            SpatialWindowVisuals.EvaluateSilkTether(-1.30f, -1.15f, 1.8f, isGrabbed: false,
                out var belowLen, out _, out var belowAlpha, out _, out var belowAnchorA);
            Assert.AreEqual(0f, belowLen, 1e-5f);
            Assert.AreEqual(0f, belowAlpha, 1e-5f);
            Assert.AreEqual(0f, belowAnchorA, 1e-5f);

            var head = new GameObject("Head");
            var panel = M3.Canvas("Tether Test Window", null, new Vector2(800f, 450f), 1.75f, M3Theme.SurfaceContainer);
            var visuals = SpatialWindowVisuals.Attach(panel);
            try
            {
                const float floorY = SpatialWindowVisuals.k_PassthroughFloorY;
                head.transform.position = Vector3.zero;
                panel.position = new Vector3(0.45f, 0.05f, 1.90f);

                visuals.UpdateVisuals(head.transform, floorY, 0f);
                Assert.IsNotNull(visuals.ShadowObject);
                Assert.IsNotNull(visuals.TetherObject);
                Assert.IsNotNull(visuals.AnchorObject);

                var shadowR = visuals.ShadowObject.GetComponent<MeshRenderer>();
                var tetherR = visuals.TetherObject.GetComponent<MeshRenderer>();
                var anchorR = visuals.AnchorObject.GetComponent<MeshRenderer>();
                Assert.IsTrue(shadowR.enabled);
                Assert.IsTrue(tetherR.enabled);
                Assert.IsTrue(anchorR.enabled);

                // Tether spans vertically from floor shadow center up toward window bottom edge.
                Assert.AreEqual(0.45f, visuals.TetherObject.transform.position.x, 1e-4f);
                Assert.AreEqual(1.90f, visuals.TetherObject.transform.position.z, 1e-4f);
                Assert.AreEqual(floorY + SpatialWindowVisuals.k_ShadowFloorLift,
                    visuals.TetherObject.transform.position.y, 1e-4f);
                Assert.That(visuals.TetherObject.transform.localScale.y, Is.InRange(0.55f, 0.70f));
                Assert.AreEqual(floorY + SpatialWindowVisuals.k_AnchorFloorLift,
                    visuals.AnchorObject.transform.position.y, 1e-4f);

                // Overlay layer modals suppress floor shadow & silk tether cues.
                panel.gameObject.layer = StereoRig.FocusOverlayLayer;
                visuals.UpdateVisuals(head.transform, floorY, 0f);
                Assert.IsFalse(shadowR.enabled);
                Assert.IsFalse(tetherR.enabled);
                Assert.IsFalse(anchorR.enabled);
                Assert.AreEqual(0f, visuals.CurrentTetherAlpha, 1e-5f);
            }
            finally
            {
                SpatialWindowVisuals.SetActiveGrabbedPanel(null);
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void StereoRig_CompositorLivesInRigSceneAndSelfHealsIfDestroyed()
        {
            var rigGo = new GameObject("StereoRigSceneOwnershipTest");
            rigGo.SetActive(false);
            try
            {
                var shader = Shader.Find("CardboardXR/Distortion");
                Assert.IsNotNull(shader, "Expected CardboardXR/Distortion shader.");

                var rig = rigGo.AddComponent<StereoRig>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(StereoRig).GetField("m_DistortionShader", flags)?.SetValue(rig, shader);
                typeof(StereoRig).GetField("m_ScreenSizeOverride", flags)?.SetValue(rig, new Vector2(0.14f, 0.065f));
                typeof(StereoRig).GetField("m_AlignmentMarker", flags)?.SetValue(rig, false);

                rigGo.SetActive(true);
                typeof(StereoRig).GetMethod("Rebuild", flags)?.Invoke(rig, null);

                var compField = typeof(StereoRig).GetField("m_Compositor", flags);
                var compositor = compField?.GetValue(rig) as GameObject;
                Assert.IsNotNull(compositor);
                Assert.AreEqual(rigGo.scene, compositor.scene,
                    "Distortion Compositor must always live in StereoRig's own scene so additive unloads cannot destroy it.");

                // Simulate external destruction (e.g. closing an additive app scene): watchdog self-heals immediately.
                Object.DestroyImmediate(compositor);
                Assert.IsTrue((compField?.GetValue(rig) as GameObject) == null);

                Assert.IsTrue(rig.EnsureCompositorAlive(), "EnsureCompositorAlive must rebuild when compositor is lost.");
                var rebuilt = compField?.GetValue(rig) as GameObject;
                Assert.IsNotNull(rebuilt);
                Assert.AreEqual(rigGo.scene, rebuilt.scene);
                Assert.IsFalse(rig.EnsureCompositorAlive(), "Second check must be a no-op once compositor is healthy.");
            }
            finally
            {
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void RecenterGlobal_OnlyRecentersPhoneAppsAndLeavesRoomPanelsUntouched()
        {
            var prevPhone = SettingsSummoner.PhoneAppsRecenterAction;
            var prevOther = SettingsSummoner.RecenterAction;
            var quadroPanel = M3.Canvas("Quadri Picker", null, new Vector2(400f, 300f), 1.75f, M3Theme.SurfaceContainer);
            var sidePos = new Vector3(-2.4f, 0.3f, -1.2f);
            quadroPanel.position = sidePos;
            var quadroRot = quadroPanel.rotation;
            try
            {
                var phoneCalls = 0;
                var otherCalls = 0;
                SettingsSummoner.PhoneAppsRecenterAction = () => phoneCalls++;
                SettingsSummoner.RecenterAction = () => otherCalls++;

                SettingsSummoner.RecenterAllGlobal();

                Assert.AreEqual(1, phoneCalls, "Recenter must invoke PhoneAppsRecenterAction.");
                Assert.AreEqual(0, otherCalls, "Recenter must NOT invoke non-phone-app RecenterAction.");
                Assert.AreEqual(sidePos, quadroPanel.position, "Room paintings/objects must stay where placed.");
                Assert.AreEqual(quadroRot, quadroPanel.rotation);
            }
            finally
            {
                SettingsSummoner.PhoneAppsRecenterAction = prevPhone;
                SettingsSummoner.RecenterAction = prevOther;
                Object.DestroyImmediate(quadroPanel.gameObject);
            }
        }

        [Test]
        public void AppLibrary_HomeExcludesLobbyAndPhoneApps_IncludesMediaAndPinsPlusButtonLast()
        {
            const string orderKey = "CardboardXR.AppLibraryOrder";
            const string starredKey = "CardboardXR.StarredPhoneApps";
            var prevOrder = PlayerPrefs.GetString(orderKey, "");
            var prevStarred = PlayerPrefs.GetString(starredKey, "");

            var catalog = CreateCatalog(
                new DemoCatalog.Entry { Id = AppLibrary.LobbyId, Title = "Lobby", Icon = "home" },
                new DemoCatalog.Entry { Id = AppLibrary.HiddenPhoneAppsId, Title = "App Telefono", Icon = "smartphone" },
                new DemoCatalog.Entry { Id = "browser", Title = "Web Cinema", Icon = "language" },
                new DemoCatalog.Entry { Id = "quadri", Title = "Quadri", Icon = "image" });
            var demosGo = new GameObject("DemosTest");
            var root = M3.Surface("App Library", null, Vector2.zero, new Vector2(560f, 360f), Color.clear,
                M3Theme.k_ShapePanel, raycastTarget: true);
            var grid = M3.Group("Grid", root.rectTransform, Vector2.zero, new Vector2(560f, 360f));
            var tagline = M3.Text("Tagline", root.rectTransform, "", M3Theme.Type.BodyMedium, Vector2.zero, new Vector2(500f, 28f), Color.white);

            try
            {
                PlayerPrefs.DeleteKey(orderKey);
                PhoneAppShortcutStore.RemoveStar("com.example.testapp");

                var demos = demosGo.AddComponent<DemoManager>();
                typeof(DemoManager).GetField("m_Catalog", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(demos, catalog);

                var lib = demosGo.AddComponent<AppLibrary>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(AppLibrary).GetField("m_Demos", flags)?.SetValue(lib, demos);
                typeof(AppLibrary).GetField("m_Root", flags)?.SetValue(lib, root.rectTransform);
                typeof(AppLibrary).GetField("m_Grid", flags)?.SetValue(lib, grid);
                typeof(AppLibrary).GetField("m_Tagline", flags)?.SetValue(lib, tagline);

                lib.Build();

                Assert.IsTrue(AppLibrary.IsHiddenFromHome("browser"), "Web Cinema must be hidden from the App Grid.");
                Assert.IsTrue(AppLibrary.IsHiddenFromHome(AppLibrary.LobbyId));
                Assert.IsTrue(AppLibrary.IsHiddenFromHome(AppLibrary.HiddenPhoneAppsId));

                Assert.AreEqual(2, lib.OrderedItemIds.Count);
                Assert.IsFalse(ContainsString(lib.OrderedItemIds, "browser"));
                Assert.IsFalse(ContainsString(lib.OrderedItemIds, AppLibrary.LobbyId));
                Assert.IsFalse(ContainsString(lib.OrderedItemIds, AppLibrary.HiddenPhoneAppsId));
                Assert.IsTrue(ContainsString(lib.OrderedItemIds, AppLibrary.MediaAppId));
                Assert.IsFalse(ContainsString(lib.OrderedItemIds, AppLibrary.AddPhoneAppId));

                // '+' button tile must be appended last in the grid hierarchy.
                Assert.AreEqual(3, grid.childCount);
                Assert.IsNull(grid.Find("App Web Cinema"), "Web Cinema must not appear in the App Grid.");
                Assert.IsNotNull(grid.Find("App Quadri"), "Built-in Quadri app must appear in the App Grid.");
                Assert.IsNotNull(grid.Find("App Media"), "Media player must be in the App Grid.");
                Assert.IsNull(grid.Find("App Lobby"), "Home/Lobby must not appear in the App Grid.");
                Assert.IsNull(grid.Find("App App Telefono"), "App Telefono must not appear in the App Grid.");
                var plusGo = grid.GetChild(grid.childCount - 1).gameObject;
                Assert.AreEqual("App Aggiungi", plusGo.name, "'+' tile must be pinned as the last tile.");
            }
            finally
            {
                PlayerPrefs.SetString(orderKey, prevOrder);
                PlayerPrefs.SetString(starredKey, prevStarred);
                PlayerPrefs.Save();
                Object.DestroyImmediate(demosGo);
                Object.DestroyImmediate(root.gameObject);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public void AppLibrary_ManageModeProtectsDefaultAppsAndAllowsRemovingPhoneApps()
        {
            const string orderKey = "CardboardXR.AppLibraryOrder";
            const string starredKey = "CardboardXR.StarredPhoneApps";
            const string hiddenSysKey = "CardboardXR.HiddenSystemApps";
            var prevOrder = PlayerPrefs.GetString(orderKey, "");
            var prevStarred = PlayerPrefs.GetString(starredKey, "");
            var prevHiddenSys = PlayerPrefs.GetString(hiddenSysKey, "");

            var catalog = CreateCatalog(
                new DemoCatalog.Entry { Id = "browser", Title = "Web Cinema", Icon = "language" },
                new DemoCatalog.Entry { Id = "quadri", Title = "Quadri", Icon = "image" });
            var demosGo = new GameObject("DemosManageTest");
            var root = M3.Surface("App Library", null, Vector2.zero, new Vector2(560f, 360f), Color.clear,
                M3Theme.k_ShapePanel, raycastTarget: true);
            var grid = M3.Group("Grid", root.rectTransform, Vector2.zero, new Vector2(560f, 360f));
            var tagline = M3.Text("Tagline", root.rectTransform, "", M3Theme.Type.BodyMedium, Vector2.zero, new Vector2(500f, 28f), Color.white);

            try
            {
                PlayerPrefs.DeleteKey(orderKey);
                PlayerPrefs.DeleteKey(hiddenSysKey);
                AppLibrary.ReloadHiddenSystemAppsForTests();
                PhoneAppShortcutStore.ToggleStar("com.example.removable", "", "Removable", 0x2563EB);
                Assert.IsTrue(PhoneAppShortcutStore.IsStarred("com.example.removable"));

                var demos = demosGo.AddComponent<DemoManager>();
                typeof(DemoManager).GetField("m_Catalog", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(demos, catalog);

                var lib = demosGo.AddComponent<AppLibrary>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(AppLibrary).GetField("m_Demos", flags)?.SetValue(lib, demos);
                typeof(AppLibrary).GetField("m_Root", flags)?.SetValue(lib, root.rectTransform);
                typeof(AppLibrary).GetField("m_Grid", flags)?.SetValue(lib, grid);
                typeof(AppLibrary).GetField("m_Tagline", flags)?.SetValue(lib, tagline);

                lib.Build();
                lib.ToggleReorderMode();
                Assert.IsTrue(lib.IsReorderMode);
                Assert.IsTrue(SettingsPanelHub.IsTrashBarActive, "Entering manage mode must activate bottom Trash Bar.");

                // Apple-style manage mode has no </>/X overlay buttons and allows removing system apps too (except '+').
                var quadriCell = grid.Find("App Quadri");
                var mediaCell = grid.Find("App Media");
                var phoneCell = grid.Find("App Removable");
                var plusCell = grid.Find("App Aggiungi");
                Assert.IsNull(grid.Find("App Web Cinema"));
                Assert.IsNotNull(quadriCell);
                Assert.IsNotNull(mediaCell);
                Assert.IsNotNull(phoneCell);
                Assert.IsNotNull(plusCell);

                Assert.IsNull(quadriCell.Find("Reorder Controls"), "Apple-style manage mode removes arrow/close overlay clutter.");
                Assert.IsNull(phoneCell.Find("Reorder Controls"), "Apple-style manage mode uses jiggle + Red Trash Bin instead of X button.");
                Assert.IsNull(plusCell.Find("Reorder Controls"), "'+' must not have reorder controls.");

                Assert.IsTrue(AppLibrary.CanRemoveApp("quadri"));
                Assert.IsTrue(AppLibrary.CanRemoveApp(AppLibrary.MediaAppId));
                Assert.IsFalse(AppLibrary.CanRemoveApp(AppLibrary.AddPhoneAppId));
                Assert.IsTrue(AppLibrary.CanRemoveApp("phoneapp:com.example.removable"));

                Assert.IsTrue(lib.RemoveAppFromHome("quadri"));
                Assert.IsTrue(AppLibrary.IsSystemAppHidden("quadri"));
                Assert.IsFalse(ContainsString(lib.OrderedItemIds, "quadri"));

                Assert.IsTrue(lib.RemoveAppFromHome(AppLibrary.MediaAppId));
                Assert.IsTrue(AppLibrary.IsSystemAppHidden(AppLibrary.MediaAppId));

                Assert.IsTrue(lib.RemoveAppFromHome("phoneapp:com.example.removable"));
                Assert.IsFalse(PhoneAppShortcutStore.IsStarred("com.example.removable"));

                // Restoring a deleted system app via '+' PhonePicker returns it to Home.
                lib.ShowPhonePicker(true);
                Assert.IsFalse(SettingsPanelHub.IsTrashBarActive, "Trash bar must deactivate while in '+' picker.");
                var restored = lib.TogglePhonePickerApp(new AppLibrary.PhoneAppPickerEntry
                {
                    SystemItemId = "quadri",
                    SystemIcon = "image",
                    Label = "Quadri",
                    Tint = Color.blue,
                    AndroidIndex = -1,
                });
                Assert.IsTrue(restored);
                Assert.IsFalse(AppLibrary.IsSystemAppHidden("quadri"));
                lib.ShowPhonePicker(false, returnToApps: true);
                Assert.IsTrue(ContainsString(lib.OrderedItemIds, "quadri"));
            }
            finally
            {
                PhoneAppShortcutStore.RemoveStar("com.example.removable");
                PlayerPrefs.SetString(orderKey, prevOrder);
                PlayerPrefs.SetString(starredKey, prevStarred);
                if (string.IsNullOrEmpty(prevHiddenSys))
                    PlayerPrefs.DeleteKey(hiddenSysKey);
                else
                    PlayerPrefs.SetString(hiddenSysKey, prevHiddenSys);
                PlayerPrefs.Save();
                AppLibrary.ReloadHiddenSystemAppsForTests();
                SettingsPanelHub.NotifyTrashBarActive(false);
                Object.DestroyImmediate(demosGo);
                Object.DestroyImmediate(root.gameObject);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public void AppLibrary_PlusOpens454PhonePickerAndTogglesAppOntoHome()
        {
            const string orderKey = "CardboardXR.AppLibraryOrder";
            const string starredKey = "CardboardXR.StarredPhoneApps";
            var prevOrder = PlayerPrefs.GetString(orderKey, "");
            var prevStarred = PlayerPrefs.GetString(starredKey, "");

            var catalog = CreateCatalog(
                new DemoCatalog.Entry { Id = "browser", Title = "Web Cinema", Icon = "language" });
            var demosGo = new GameObject("DemosPickerTest");
            var root = M3.Surface("App Library", null, Vector2.zero, new Vector2(560f, 360f), Color.clear,
                M3Theme.k_ShapePanel, raycastTarget: true);
            var grid = M3.Group("Grid", root.rectTransform, Vector2.zero, new Vector2(560f, 360f));
            var tagline = M3.Text("Tagline", root.rectTransform, "", M3Theme.Type.BodyMedium, Vector2.zero, new Vector2(500f, 28f), Color.white);

            try
            {
                PlayerPrefs.DeleteKey(orderKey);
                PhoneAppShortcutStore.RemoveStar("com.example.picked13");

                var demos = demosGo.AddComponent<DemoManager>();
                typeof(DemoManager).GetField("m_Catalog", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(demos, catalog);

                var lib = demosGo.AddComponent<AppLibrary>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(AppLibrary).GetField("m_Demos", flags)?.SetValue(lib, demos);
                typeof(AppLibrary).GetField("m_Root", flags)?.SetValue(lib, root.rectTransform);
                typeof(AppLibrary).GetField("m_Grid", flags)?.SetValue(lib, grid);
                typeof(AppLibrary).GetField("m_Tagline", flags)?.SetValue(lib, tagline);

                // Supply 15 phone apps so page 0 renders the exact 4-5-4 formation (13 per page) and paginates to 2 pages.
                var entries = new List<AppLibrary.PhoneAppPickerEntry>();
                for (var i = 0; i < 15; i++)
                {
                    entries.Add(new AppLibrary.PhoneAppPickerEntry
                    {
                        PackageName = i == 0 ? "com.example.picked13" : $"com.example.app{i}",
                        ActivityName = "",
                        Label = i == 0 ? "PickedApp" : $"App{i}",
                        ColorRgb = 0x2563EB,
                        Tint = new Color(0.15f, 0.39f, 0.92f, 1f),
                        AndroidIndex = i,
                    });
                }
                lib.SetPhonePickerCatalogForTests(entries);

                lib.Show(true);
                Assert.IsTrue(lib.IsShown);

                lib.ShowPhonePicker(true);
                Assert.IsTrue(lib.IsPhonePickerShown);
                Assert.AreEqual(2, lib.PhonePickerPageCount);

                var pickerGrid = root.rectTransform.Find("Phone Picker Grid");
                Assert.IsNotNull(pickerGrid);
                var rowYs = new HashSet<int>();
                for (var i = 0; i < pickerGrid.childCount; i++)
                {
                    var child = pickerGrid.GetChild(i);
                    if (child.name.StartsWith("PhoneApp "))
                        rowYs.Add(Mathf.RoundToInt(((RectTransform)child).anchoredPosition.y));
                }
                Assert.AreEqual(3, rowYs.Count, "First page of 13 phone apps must form 3 honeycomb rows (4-5-4).");

                Assert.IsTrue(lib.TogglePhonePickerApp(entries[0]));
                Assert.IsTrue(PhoneAppShortcutStore.IsStarred("com.example.picked13"));

                lib.ShowPhonePicker(false, returnToApps: true);
                Assert.IsFalse(lib.IsPhonePickerShown);
                Assert.IsTrue(lib.IsShown);
                Assert.IsTrue(ContainsString(lib.OrderedItemIds, "phoneapp:com.example.picked13"));
                Assert.AreEqual("App Aggiungi", grid.GetChild(grid.childCount - 1).gameObject.name);
            }
            finally
            {
                PhoneAppShortcutStore.RemoveStar("com.example.picked13");
                PlayerPrefs.SetString(orderKey, prevOrder);
                PlayerPrefs.SetString(starredKey, prevStarred);
                PlayerPrefs.Save();
                Object.DestroyImmediate(demosGo);
                Object.DestroyImmediate(root.gameObject);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public void CleanSpaceConfirmWindow_DimmsBackgroundCancelsCleanlyAndConfirmBroadcastsCleanup()
        {
            var host = new GameObject("CleanConfirmHost");
            var head = new GameObject("Head");
            var rigGo = new GameObject("Rig");
            try
            {
                head.transform.position = new Vector3(0f, 1.6f, 0f);
                var fusion = head.AddComponent<HeadPoseFusion>();
                var rig = rigGo.AddComponent<StereoRig>();
                var cleanWin = host.AddComponent<CleanSpaceConfirmWindow>();

                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(CleanSpaceConfirmWindow).GetField("m_Fusion", flags)?.SetValue(cleanWin, fusion);
                typeof(CleanSpaceConfirmWindow).GetField("m_Rig", flags)?.SetValue(cleanWin, rig);

                var clearedCalls = 0;
                void OnClear() => clearedCalls++;
                SettingsPanelHub.ClearSpaceContentRequested += OnClear;
                try
                {
                    cleanWin.OpenOrBringToFront();
                    Assert.IsTrue(cleanWin.IsShown);
                    Assert.IsTrue(SettingsPanelHub.IsCleanConfirmOpen);
                    Assert.IsNotNull(cleanWin.Panel);
                    Assert.AreEqual(StereoRig.FocusOverlayLayer, cleanWin.Panel.gameObject.layer);
                    Assert.Greater(SpatialFocusBackdrop.Amount, 0.9f, "Background must dim gently while modal is open.");

                    // Cancel button is wired and Hide() dismisses without clearing space.
                    Assert.IsNotNull(cleanWin.CancelButton);
                    Assert.IsNotNull(cleanWin.ConfirmButton);
                    Assert.AreEqual(1, cleanWin.CancelButton.Button.onClick.GetPersistentEventCount());
                    Assert.AreEqual("Hide", cleanWin.CancelButton.Button.onClick.GetPersistentMethodName(0));
                    Assert.AreEqual(1, cleanWin.ConfirmButton.Button.onClick.GetPersistentEventCount());
                    Assert.AreEqual("ConfirmCleanSpace", cleanWin.ConfirmButton.Button.onClick.GetPersistentMethodName(0));

                    cleanWin.Hide();
                    Assert.IsFalse(cleanWin.IsShown);
                    Assert.IsFalse(SettingsPanelHub.IsCleanConfirmOpen);
                    Assert.AreEqual(0, clearedCalls);
                    Assert.AreEqual(0f, SpatialFocusBackdrop.Amount, 1e-4f);

                    // Confirm via SettingsPanelHub must dismiss, restore dimming, and broadcast ClearSpaceContentRequested.
                    SettingsPanelHub.RequestCleanSpace();
                    Assert.IsTrue(cleanWin.IsShown);
                    cleanWin.ConfirmCleanSpace();
                    Assert.IsFalse(cleanWin.IsShown);
                    Assert.IsFalse(SettingsPanelHub.IsCleanConfirmOpen);
                    Assert.AreEqual(1, clearedCalls);
                    Assert.AreEqual(0f, SpatialFocusBackdrop.Amount, 1e-4f);
                }
                finally
                {
                    SettingsPanelHub.ClearSpaceContentRequested -= OnClear;
                }
            }
            finally
            {
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyCleanConfirmOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void SettingsSummoner_QuickTogglesRemoveMediaAndAddPulisci()
        {
            var origin = new GameObject("SettingsOriginTest");
            var head = new GameObject("HeadTest");
            try
            {
                var fusion = head.AddComponent<HeadPoseFusion>();
                var panel = M3.Canvas("Settings Panel", null, new Vector2(400f, 72f), 1.5f);
                var btn = M3.Canvas("Settings Btn", null, new Vector2(48f, 48f), 0.4f);

                var summoner = origin.AddComponent<SettingsSummoner>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(SettingsSummoner).GetField("m_Fusion", flags)?.SetValue(summoner, fusion);
                typeof(SettingsSummoner).GetField("m_Panel", flags)?.SetValue(summoner, panel);
                typeof(SettingsSummoner).GetField("m_Button", flags)?.SetValue(summoner, btn);

                typeof(SettingsSummoner).GetMethod("BuildLookUpBar", flags)?.Invoke(summoner, null);
                var lookUpBar = typeof(SettingsSummoner).GetField("m_LookUpBar", flags)?.GetValue(summoner) as RectTransform;
                Assert.IsNotNull(lookUpBar);
                try
                {
                    var icons = lookUpBar.Find("Center Icons");
                    Assert.IsNotNull(icons);
                    Assert.IsNull(icons.Find("Media"), "Media must no longer appear in Quick Toggles.");
                    Assert.IsNotNull(icons.Find("Pulisci"), "Pulisci must appear in Quick Toggles.");
                }
                finally
                {
                    Object.DestroyImmediate(lookUpBar.gameObject);
                    Object.DestroyImmediate(panel.gameObject);
                    Object.DestroyImmediate(btn.gameObject);
                }
            }
            finally
            {
                Object.DestroyImmediate(origin);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void SettingsSummoner_PalmMenuShowsFourQuickIconsAndTriggersFloatingViews()
        {
            var origin = new GameObject("PalmOriginTest");
            var head = new GameObject("PalmHeadTest");
            var panel = M3.Canvas("Settings Panel", null, new Vector2(400f, 72f), 1.5f);
            var btn = M3.Canvas("Settings Btn", null, new Vector2(48f, 48f), 0.4f);
            panel.gameObject.SetActive(false);
            btn.gameObject.SetActive(false);

            RectTransform palmMenu = null;
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var staticFlags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var prevInstance = typeof(SettingsSummoner).GetField("s_Instance", staticFlags)?.GetValue(null);
            try
            {
                var fusion = head.AddComponent<HeadPoseFusion>();
                var summoner = origin.AddComponent<SettingsSummoner>();
                typeof(SettingsSummoner).GetField("s_Instance", staticFlags)?.SetValue(null, summoner);
                typeof(SettingsSummoner).GetField("m_Fusion", flags)?.SetValue(summoner, fusion);
                typeof(SettingsSummoner).GetField("m_Panel", flags)?.SetValue(summoner, panel);
                typeof(SettingsSummoner).GetField("m_Button", flags)?.SetValue(summoner, btn);

                summoner.BuildPalmMenu();
                palmMenu = summoner.PalmMenu;
                Assert.IsNotNull(palmMenu);
                Assert.IsNotNull(summoner.PalmAppsButton);
                Assert.IsNotNull(summoner.PalmNotifButton);
                Assert.IsNotNull(summoner.PalmControlCenterButton);
                Assert.IsNotNull(summoner.PalmEnvButton);
                Assert.IsTrue(SettingsSummoner.IsPalmButtonTarget(summoner.PalmAppsButton.gameObject));

                var pose = new Pose(new Vector3(0f, 0f, 0.4f), Quaternion.identity);
                summoner.OpenOnPalm(pose, 0.09f);
                Assert.IsTrue(summoner.IsPalmMode);
                Assert.IsFalse(summoner.IsOpen, "Opening the palm must NOT show the App Library directly on the palm.");
                Assert.IsTrue(palmMenu.gameObject.activeSelf);

                var appsCount = 0;
                var notifCount = 0;
                var ccCount = 0;
                var envCount = 0;
                void OnApps() => appsCount++;
                void OnNotif() => notifCount++;
                void OnCc() => ccCount++;
                void OnEnv() => envCount++;

                SettingsPanelHub.AppsRequested += OnApps;
                SettingsPanelHub.NotificationCenterRequested += OnNotif;
                SettingsPanelHub.ControlCenterRequested += OnCc;
                SettingsPanelHub.EnvironmentsRequested += OnEnv;
                try
                {
                    summoner.OnPalmAppsClicked();
                    Assert.IsFalse(summoner.IsPalmMode);
                    Assert.IsFalse(palmMenu.gameObject.activeSelf);
                    Assert.AreEqual(1, appsCount);

                    summoner.OpenOnPalm(pose, 0.09f);
                    summoner.OnPalmNotifClicked();
                    Assert.IsFalse(summoner.IsPalmMode);
                    Assert.AreEqual(1, notifCount);

                    summoner.OpenOnPalm(pose, 0.09f);
                    summoner.OnPalmControlCenterClicked();
                    Assert.IsFalse(summoner.IsPalmMode);
                    Assert.AreEqual(1, ccCount);

                    summoner.OpenOnPalm(pose, 0.09f);
                    summoner.OnPalmEnvClicked();
                    Assert.IsFalse(summoner.IsPalmMode);
                    Assert.AreEqual(1, envCount);
                }
                finally
                {
                    SettingsPanelHub.AppsRequested -= OnApps;
                    SettingsPanelHub.NotificationCenterRequested -= OnNotif;
                    SettingsPanelHub.ControlCenterRequested -= OnCc;
                    SettingsPanelHub.EnvironmentsRequested -= OnEnv;
                }
            }
            finally
            {
                typeof(SettingsSummoner).GetField("s_Instance", staticFlags)?.SetValue(null, prevInstance);
                if (palmMenu != null)
                    Object.DestroyImmediate(palmMenu.gameObject);
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(btn.gameObject);
                Object.DestroyImmediate(origin);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void VoiceDictation_ComputeIncrementalDiffHandlesGrowthRevisionAndFinalMatch()
        {
            // Growing phrase: only append delta, zero backspaces.
            VoiceDictation.ComputeIncrementalDiff("ciao", "ciao mondo", out var bs1, out var app1);
            Assert.AreEqual(0, bs1);
            Assert.AreEqual(" mondo", app1);

            // ASR revision changing suffix: minimal backspaces + replacement suffix.
            VoiceDictation.ComputeIncrementalDiff("cerca casa", "cerca castello", out var bs2, out var app2);
            Assert.AreEqual(1, bs2);
            Assert.AreEqual("tello", app2);

            // Exact final match: zero backspaces and empty append (zero duplication).
            VoiceDictation.ComputeIncrementalDiff("apri youtube", "apri youtube", out var bs3, out var app3);
            Assert.AreEqual(0, bs3);
            Assert.AreEqual("", app3);
        }

        [Test]
        public void EnvironmentSearchKeyboard_LiveDictationStreamsPartialToBarAndTarget_AndSubmitStopsAndSends()
        {
            var host = new GameObject("KeyboardHost");
            string lastLiveQuery = "";
            string submittedQuery = null;
            EnvironmentSearchKeyboard kb = null;
            try
            {
                kb = EnvironmentSearchKeyboard.Create(
                    host.transform,
                    () => host.transform,
                    q => lastLiveQuery = q,
                    onSubmit: q => submittedQuery = q);
                kb.Show();

                // 0. Opens directly into compact Voice Mode with zero text preview bar.
                Assert.IsFalse(kb.IsKeysMode);
                Assert.IsTrue(kb.VoiceRoot.gameObject.activeSelf);
                Assert.IsFalse(kb.KeysRoot.gameObject.activeSelf);
                Assert.IsNull(kb.Panel.Find("Preview Pill"));
                Assert.IsTrue(string.IsNullOrEmpty(kb.PreviewTextValue));
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_Mic"));
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_ToKeys"));
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_Spazio"));
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_Canc"));
                Assert.IsNotNull(kb.VoiceRoot.Find("Voice_ACapo"));

                // 1. Start dictation: round mic illuminates.
                VoiceDictation.SimulateStartForTests(kb, kb.OnVoiceFinalText, kb.OnVoicePartialText);
                kb.RefreshDictationVisuals();
                Assert.IsTrue(VoiceDictation.IsListening);
                var activeContainer = kb.DictationButton.Container.color;
                Assert.AreNotEqual(M3Theme.SecondaryContainer, activeContainer);

                // 2. Live partial words stream directly to target callback without any preview bar.
                VoiceDictation.SimulatePartialForTests(kb, "tramonto");
                Assert.AreEqual("tramonto", lastLiveQuery);

                VoiceDictation.SimulatePartialForTests(kb, "tramonto sul mare");
                Assert.AreEqual("tramonto sul mare", lastLiveQuery);

                // 3. Switching to QWERTY keys widens panel & shows KeysRoot, and back returns to Voice Mode.
                var voiceWidth = kb.Panel.sizeDelta.x;
                kb.SwitchToKeysMode();
                Assert.IsTrue(kb.IsKeysMode);
                Assert.IsFalse(kb.VoiceRoot.gameObject.activeSelf);
                Assert.IsTrue(kb.KeysRoot.gameObject.activeSelf);
                Assert.Greater(kb.Panel.sizeDelta.x, voiceWidth + 200f);
                kb.SwitchToVoiceMode();
                Assert.IsFalse(kb.IsKeysMode);

                // 4. Clicking mic button again stops dictation cleanly without losing text and turns button off.
                kb.OnVoiceDictationClicked();
                Assert.IsFalse(VoiceDictation.IsListening);
                Assert.AreNotEqual(activeContainer, kb.DictationButton.Container.color);

                // 5. Resume dictation for a second partial phrase, then click Submit while mic is still active:
                //    must turn off mic, stop dictation, preserve full dictated text, and invoke Submit.
                VoiceDictation.SimulateStartForTests(kb, kb.OnVoiceFinalText, kb.OnVoicePartialText);
                kb.RefreshDictationVisuals();
                Assert.AreNotEqual(M3Theme.SecondaryContainer, kb.DictationButton.Container.color);
                VoiceDictation.SimulatePartialForTests(kb, "estivo");
                Assert.AreEqual("tramonto sul mare estivo", lastLiveQuery);

                kb.Submit();
                Assert.IsFalse(VoiceDictation.IsListening);
                Assert.AreNotEqual(activeContainer, kb.DictationButton.Container.color);
                Assert.AreEqual("tramonto sul mare estivo", submittedQuery);
            }
            finally
            {
                VoiceDictation.Stop();
                if (kb != null)
                    Object.DestroyImmediate(kb.gameObject);
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ControlCenter_ScreenRecordAndCoolingTogglesPresentAndWired()
        {
            Assert.IsNotNull(M3Shapes.ScreenRecord);
            Assert.Greater(M3Shapes.ScreenRecord.texture.width, 32);
            Assert.IsNotNull(M3Shapes.Snowflake);
            Assert.Greater(M3Shapes.Snowflake.texture.width, 32);

            ScreenRecorderController.ResetForTesting();
            SettingsPanelHub.SetCoolingMode(false);

            var host = new GameObject("ControlCenterRecCoolHost");
            var head = new GameObject("Head");
            var rigGo = new GameObject("Rig");
            try
            {
                var fusion = head.AddComponent<HeadPoseFusion>();
                var rig = rigGo.AddComponent<StereoRig>();
                var cc = host.AddComponent<ControlCenterWindow>();
                var confirm = host.AddComponent<CoolingConfirmWindow>();

                typeof(ControlCenterWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, fusion);
                typeof(ControlCenterWindow)
                    .GetField("m_Rig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, rig);
                typeof(CoolingConfirmWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(confirm, fusion);
                typeof(CoolingConfirmWindow)
                    .GetField("m_Rig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(confirm, rig);

                cc.OpenOrBringToFront();
                Assert.IsNotNull(cc.RecordButton);
                Assert.IsNotNull(cc.CoolingButton);
                Assert.IsTrue(cc.RecordButton.transform.IsChildOf(cc.Panel));
                Assert.IsTrue(cc.CoolingButton.transform.IsChildOf(cc.Panel));
                Assert.AreEqual("OnRecordClicked", cc.RecordButton.Button.onClick.GetPersistentMethodName(0));
                Assert.AreEqual("OnCoolingClicked", cc.CoolingButton.Button.onClick.GetPersistentMethodName(0));

                // Record toggle starts and stops full-screen mono recording.
                cc.ToggleScreenRecording();
                Assert.IsTrue(ScreenRecorderController.IsActive);
                Assert.IsTrue(ScreenRecorderController.IsRecording);
                Assert.IsTrue(cc.RecordButton.Selected);

                cc.ToggleScreenRecording();
                Assert.IsFalse(ScreenRecorderController.IsActive);
                Assert.IsFalse(cc.RecordButton.Selected);

                // Cooling toggle opens confirmation popup first when OFF, and disables directly when ON.
                Assert.IsFalse(SettingsPanelHub.CoolingMode);
                cc.ToggleCoolingMode();
                Assert.IsTrue(confirm.IsOpen);
                Assert.IsFalse(cc.IsShown);
                Assert.IsFalse(SettingsPanelHub.CoolingMode);

                confirm.ConfirmActivate();
                Assert.IsFalse(confirm.IsOpen);
                Assert.IsTrue(SettingsPanelHub.CoolingMode);

                cc.OpenOrBringToFront();
                Assert.IsTrue(cc.CoolingButton.Selected);
                cc.ToggleCoolingMode();
                Assert.IsFalse(SettingsPanelHub.CoolingMode);
                Assert.IsFalse(cc.CoolingButton.Selected);
            }
            finally
            {
                var ccComp = host.GetComponent<ControlCenterWindow>();
                if (ccComp != null)
                {
                    if (ccComp.LeftPanel != null) Object.DestroyImmediate(ccComp.LeftPanel.gameObject);
                    if (ccComp.Panel != null) Object.DestroyImmediate(ccComp.Panel.gameObject);
                    if (ccComp.RightPanel != null) Object.DestroyImmediate(ccComp.RightPanel.gameObject);
                }
                var confirmComp = host.GetComponent<CoolingConfirmWindow>();
                if (confirmComp != null && confirmComp.Panel != null)
                    Object.DestroyImmediate(confirmComp.Panel.gameObject);
                ScreenRecorderController.ResetForTesting();
                SettingsPanelHub.SetCoolingMode(false);
                if (ScreenRecorderController.Instance != null && ScreenRecorderController.Instance.gameObject != rigGo)
                    Object.DestroyImmediate(ScreenRecorderController.Instance.gameObject);
                if (ThermalCoolingController.Instance != null && ThermalCoolingController.Instance.gameObject != rigGo)
                    Object.DestroyImmediate(ThermalCoolingController.Instance.gameObject);
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyControlCenterOpen(false);
                SettingsPanelHub.NotifyCoolingConfirmOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void ScreenRecorder_DynamicPillRestIndicatorAndExpandedSecondaryControlsPill()
        {
            ScreenRecorderController.ResetForTesting();
            Assert.AreEqual(30, ScreenRecorderController.k_CaptureFps);
            Assert.AreEqual(0L, ScreenRecorderController.ComputeMonotonicPtsUs(0.0, 0L, false));
            Assert.AreEqual(1000000L, ScreenRecorderController.ComputeMonotonicPtsUs(1.0, 0L, true));
            Assert.AreEqual(1001000L, ScreenRecorderController.ComputeMonotonicPtsUs(1.0, 1000000L, true));
            Assert.AreEqual("00:00", ScreenRecorderController.FormatElapsed(0f));
            Assert.AreEqual("01:05", ScreenRecorderController.FormatElapsed(65.9f));
            Assert.Greater(SettingsSummoner.ComputePillRestWidth(true), SettingsSummoner.ComputePillRestWidth(false));

            var dotLow = SettingsSummoner.ComputeRecordingDotAlpha(paused: false, unscaledTime: 0.75f);
            var dotHigh = SettingsSummoner.ComputeRecordingDotAlpha(paused: false, unscaledTime: 0.25f);
            Assert.Greater(dotHigh, 0.95f);
            Assert.Less(dotLow, 0.30f);

            var host = new GameObject("PillRecordingHost");
            var rigGo = new GameObject("Rig");
            var panel = M3.Canvas("Panel", null, new Vector2(400f, 100f), 1.5f, M3Theme.SurfaceContainer);
            var gear = M3.Canvas("Gear", null, new Vector2(60f, 60f), 1.0f, M3Theme.SurfaceContainer);
            try
            {
                rigGo.AddComponent<StereoRig>();
                var summoner = host.AddComponent<SettingsSummoner>();
                typeof(SettingsSummoner)
                    .GetField("m_Panel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(summoner, panel);
                typeof(SettingsSummoner)
                    .GetField("m_Button", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(summoner, gear);

                // Trigger Awake-built LookUp bar.
                var lookUpBarField = typeof(SettingsSummoner)
                    .GetField("m_LookUpBar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                if (lookUpBarField?.GetValue(summoner) == null)
                {
                    typeof(SettingsSummoner)
                        .GetMethod("BuildLookUpBar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        ?.Invoke(summoner, null);
                }

                ScreenRecorderController.StartGlobal();
                summoner.RefreshLookUpVisualsForTesting(0f);
                Assert.IsTrue(summoner.LookUpRecGroup.gameObject.activeSelf);
                Assert.IsFalse(summoner.LookUpRecControlsPill.gameObject.activeSelf);
                Assert.IsNotNull(summoner.LookUpRecDot);
                Assert.AreEqual("00:00", summoner.LookUpRecTimeText.text);

                // Expanding top bar reveals the secondary pill with Pause/Play + red-square Stop button.
                summoner.RefreshLookUpVisualsForTesting(1f);
                Assert.IsTrue(summoner.LookUpRecControlsPill.gameObject.activeSelf);
                Assert.IsNotNull(summoner.LookUpRecPauseBtn);
                Assert.IsNotNull(summoner.LookUpRecStopBtn);
                Assert.AreEqual("OnLookUpRecPauseClicked", summoner.LookUpRecPauseBtn.Button.onClick.GetPersistentMethodName(0));
                Assert.AreEqual("OnLookUpRecStopClicked", summoner.LookUpRecStopBtn.Button.onClick.GetPersistentMethodName(0));

                ScreenRecorderController.TogglePauseGlobal();
                Assert.IsTrue(ScreenRecorderController.IsPaused);
                summoner.RefreshLookUpVisualsForTesting(1f);
                Assert.AreEqual(M3Icons.Glyph("play_arrow"), summoner.LookUpRecPauseBtn.IconGraphic.text);

                ScreenRecorderController.TogglePauseGlobal();
                Assert.IsTrue(ScreenRecorderController.IsRecording);
                summoner.RefreshLookUpVisualsForTesting(1f);
                Assert.AreEqual(M3Icons.Glyph("pause"), summoner.LookUpRecPauseBtn.IconGraphic.text);

                ScreenRecorderController.StopGlobal();
                Assert.IsFalse(ScreenRecorderController.IsActive);
                summoner.RefreshLookUpVisualsForTesting(1f);
                Assert.IsFalse(summoner.LookUpRecGroup.gameObject.activeSelf);
                Assert.IsFalse(summoner.LookUpRecControlsPill.gameObject.activeSelf);
            }
            finally
            {
                ScreenRecorderController.ResetForTesting();
                if (ScreenRecorderController.Instance != null && ScreenRecorderController.Instance.gameObject != rigGo)
                    Object.DestroyImmediate(ScreenRecorderController.Instance.gameObject);
                var lookUp = typeof(SettingsSummoner)
                    .GetField("m_LookUpBar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(host.GetComponent<SettingsSummoner>()) as RectTransform;
                if (lookUp != null)
                    Object.DestroyImmediate(lookUp.gameObject);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(rigGo);
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(gear.gameObject);
            }
        }

        [Test]
        public void DynamicPill_LowBatteryBlinksAndPulsesRedEvery3Seconds()
        {
            Assert.AreEqual(0f, SettingsSummoner.ComputeLowBatteryPulse(0.20f, charging: false, unscaledTime: 0.37f), 1e-4f);
            Assert.AreEqual(0f, SettingsSummoner.ComputeLowBatteryPulse(0.15f, charging: false, unscaledTime: 0.37f), 1e-4f);
            Assert.AreEqual(0f, SettingsSummoner.ComputeLowBatteryPulse(0.10f, charging: true, unscaledTime: 0.37f), 1e-4f);

            var peak0 = SettingsSummoner.ComputeLowBatteryPulse(0.12f, charging: false, unscaledTime: 0.375f);
            var quiet = SettingsSummoner.ComputeLowBatteryPulse(0.12f, charging: false, unscaledTime: 1.50f);
            var peak3 = SettingsSummoner.ComputeLowBatteryPulse(0.12f, charging: false, unscaledTime: 3.375f);
            Assert.Greater(peak0, 0.95f);
            Assert.AreEqual(0f, quiet, 1e-4f);
            Assert.Greater(peak3, 0.95f);

            var host = new GameObject("BatteryPulseHost");
            var panel = M3.Canvas("Panel", null, new Vector2(400f, 100f), 1.5f, M3Theme.SurfaceContainer);
            var gear = M3.Canvas("Gear", null, new Vector2(60f, 60f), 1.0f, M3Theme.SurfaceContainer);
            try
            {
                var summoner = host.AddComponent<SettingsSummoner>();
                typeof(SettingsSummoner)
                    .GetField("m_Panel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(summoner, panel);
                typeof(SettingsSummoner)
                    .GetField("m_Button", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(summoner, gear);
                if (summoner.LookUpBatteryGroup == null)
                {
                    typeof(SettingsSummoner)
                        .GetMethod("BuildLookUpBar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        ?.Invoke(summoner, null);
                }

                summoner.ApplyLowBatteryPulseForTesting(0.12f, charging: false, unscaledTime: 3.375f);
                Assert.Greater(summoner.LookUpBatteryGroup.localScale.x, 1.12f);
                Assert.Greater(summoner.LookUpBatteryIcon.color.r, 0.95f);
                Assert.Less(summoner.LookUpBatteryIcon.color.g, 0.20f);

                summoner.ApplyLowBatteryPulseForTesting(0.50f, charging: false, unscaledTime: 3.375f);
                Assert.AreEqual(1f, summoner.LookUpBatteryGroup.localScale.x, 1e-4f);
            }
            finally
            {
                var lookUp = typeof(SettingsSummoner)
                    .GetField("m_LookUpBar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(host.GetComponent<SettingsSummoner>()) as RectTransform;
                if (lookUp != null)
                    Object.DestroyImmediate(lookUp.gameObject);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(gear.gameObject);
            }
        }

        [Test]
        public void ThermalCooling_OverheatAlertBannerActionsAndAutoDisable()
        {
            // Pure rule evaluation: > 60 C triggers warning once, < 57 C re-arms, <= 36.5 C auto-disables Cooling Mode.
            Assert.AreEqual(60.0f, ThermalCoolingRules.k_OverheatThresholdC, 1e-4f);
            var normal = ThermalCoolingRules.Evaluate(60.0f, coolingActive: false, warningRearmed: true, secondsSinceLastWarning: 999f);
            Assert.IsFalse(normal.TriggerOverheatWarning);

            var hot = ThermalCoolingRules.Evaluate(60.6f, coolingActive: false, warningRearmed: true, secondsSinceLastWarning: 999f);
            Assert.IsTrue(hot.TriggerOverheatWarning);
            Assert.IsFalse(hot.NextWarningRearmed);

            var cooled = ThermalCoolingRules.Evaluate(36.4f, coolingActive: true, warningRearmed: false, secondsSinceLastWarning: 30f);
            Assert.IsTrue(cooled.TriggerAutoDisableCooling);

            SettingsPanelHub.SetCoolingMode(false);
            SettingsPanelHub.SetThermalAlertsEnabled(true);
            var host = new GameObject("ThermalCoolingTestHost");
            var head = new GameObject("Head");
            var camGo = new GameObject("ArCam");
            var screenGo = new GameObject("Screen");
            EnvironmentManager envMgr = null;
            try
            {
                var fusion = head.AddComponent<HeadPoseFusion>();
                fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                camGo.AddComponent<Camera>();
                screenGo.AddComponent<MeshRenderer>();

                envMgr = head.AddComponent<EnvironmentManager>();
                envMgr.EnsureInitialized();
                var cooling = head.AddComponent<ThermalCoolingController>();
                var overlay = host.AddComponent<NotificationOverlayController>();
                var confirm = host.AddComponent<CoolingConfirmWindow>();
                typeof(NotificationOverlayController)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(overlay, fusion);
                typeof(CoolingConfirmWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(confirm, fusion);

                // Subscribe overlay handler explicitly in EditMode.
                var openedControlCenter = false;
                System.Action onCc = () => openedControlCenter = true;
                SettingsPanelHub.ControlCenterRequested += onCc;
                try
                {
                    SettingsPanelHub.CoolingModeChanged += cooling.OnCoolingModeChanged;
                    SettingsPanelHub.ThermalAlertRequested += overlay.ShowThermalAlert;
                    SettingsPanelHub.CoolingExitConfirmRequested += confirm.OpenExitConfirm;

                    // When thermal alerts are disabled from Settings, even >= 65 C must stay silent.
                    SettingsPanelHub.SetThermalAlertsEnabled(false);
                    SettingsPanelHub.ResetThermalAlertsCacheForTesting();
                    Assert.IsFalse(SettingsPanelHub.ThermalAlertsEnabled);
                    cooling.ProcessTemperatureSample(65.0f, 5f);
                    Assert.IsFalse(overlay.IsThermalAlertShown);

                    SettingsPanelHub.SetThermalAlertsEnabled(true);
                    cooling.ProcessTemperatureSample(60.6f, 10f);
                    Assert.IsTrue(overlay.IsThermalAlertShown);
                    Assert.IsTrue(overlay.ThermalActivateButton.gameObject.activeSelf);

                    // 1. Clicking notification body itself opens Control Center and dismisses banner.
                    overlay.SimulateBannerClickForTesting();
                    Assert.IsTrue(openedControlCenter);
                    Assert.IsFalse(overlay.IsShown);
                    Assert.IsFalse(SettingsPanelHub.CoolingMode);

                    // 2. Clicking "Attiva" on the notification activates Cooling Mode immediately and switches to 3DoF.
                    overlay.ShowThermalAlert(61.0f);
                    Assert.IsTrue(overlay.IsThermalAlertShown);
                    overlay.OnThermalActivateClicked();
                    Assert.IsFalse(overlay.IsShown);
                    Assert.IsTrue(SettingsPanelHub.CoolingMode);
                    Assert.IsTrue(EnvironmentManager.IsIsolated);
                    Assert.AreEqual(HeadPoseFusion.Mode.ThreeDof, fusion.CurrentMode);

                    // 3. Trying to exit environment ("Esci") while Cooling Mode is active prompts confirmation first.
                    envMgr.ExitEnvironment();
                    Assert.IsTrue(confirm.IsExitConfirm);
                    var expectedExitPrompt = AppLocalization.Current == AppLanguage.Italian
                        ? "Disattiverai la modalità raffreddamento, vuoi continuare?"
                        : "You are about to exit Cooling Mode, continue?";
                    StringAssert.Contains(expectedExitPrompt, confirm.MessageText);
                    confirm.Close();
                    Assert.IsTrue(SettingsPanelHub.CoolingMode);
                    Assert.IsTrue(EnvironmentManager.IsIsolated);

                    // 4. Confirming exit disables Cooling Mode and restores normal view/tracking.
                    envMgr.ExitEnvironment();
                    Assert.IsTrue(confirm.IsExitConfirm);
                    confirm.ConfirmExitCooling();
                    Assert.IsFalse(confirm.IsOpen);
                    Assert.IsFalse(SettingsPanelHub.CoolingMode);
                    Assert.IsFalse(EnvironmentManager.IsIsolated);
                    Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);

                    // 5. Re-activate Cooling Mode and verify auto-disable once cooled <= 36.5 C.
                    confirm.ConfirmActivate();
                    Assert.IsTrue(SettingsPanelHub.CoolingMode);
                    cooling.ProcessTemperatureSample(36.0f, 120f);
                    Assert.IsFalse(SettingsPanelHub.CoolingMode);
                    Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);
                }
                finally
                {
                    SettingsPanelHub.CoolingExitConfirmRequested -= confirm.OpenExitConfirm;
                    SettingsPanelHub.ThermalAlertRequested -= overlay.ShowThermalAlert;
                    SettingsPanelHub.CoolingModeChanged -= cooling.OnCoolingModeChanged;
                    SettingsPanelHub.ControlCenterRequested -= onCc;
                }
            }
            finally
            {
                SettingsPanelHub.SetCoolingMode(false);
                SettingsPanelHub.SetThermalAlertsEnabled(true);
                EnvironmentManager.ExitEnvironmentGlobal();
                if (ThermalCoolingController.Instance != null && ThermalCoolingController.Instance.gameObject != head)
                    Object.DestroyImmediate(ThermalCoolingController.Instance.gameObject);
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.HasFocusOverlayYaw = false;
                var ovPanel = typeof(NotificationOverlayController)
                    .GetField("m_Panel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(host.GetComponent<NotificationOverlayController>()) as RectTransform;
                if (ovPanel != null)
                    Object.DestroyImmediate(ovPanel.gameObject);
                var cfPanel = host.GetComponent<CoolingConfirmWindow>()?.Panel;
                if (cfPanel != null)
                    Object.DestroyImmediate(cfPanel.gameObject);
                if (envMgr != null && envMgr.DomeObject != null)
                    Object.DestroyImmediate(envMgr.DomeObject);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(screenGo);
            }
        }

        [Test]
        public void ControlCenter_AllVolumeSlidersBatterySaverAndPhoneSettingsFloatingLaunch()
        {
            Assert.IsNotNull(M3Shapes.BatterySaver);
            Assert.Greater(M3Shapes.BatterySaver.texture.width, 32);

            var host = new GameObject("CcAllSlidersHost");
            var head = new GameObject("Head");
            var rigGo = new GameObject("Rig");
            var bridgeGo = new GameObject("SysBridge");
            var prevHandler = PhoneAppShortcutStore.DirectLaunchHandler;
            try
            {
                var bridge = bridgeGo.AddComponent<SystemBridge>();
                typeof(SystemBridge)
                    .GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(bridge, null);
                var fusion = head.AddComponent<HeadPoseFusion>();
                var rig = rigGo.AddComponent<StereoRig>();
                var cc = host.AddComponent<ControlCenterWindow>();

                typeof(ControlCenterWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, fusion);
                typeof(ControlCenterWindow)
                    .GetField("m_Rig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, rig);

                cc.OpenOrBringToFront();
                Assert.IsNotNull(cc.VolumeSlider);
                Assert.IsNotNull(cc.CallVolumeSlider);
                Assert.IsNotNull(cc.AlarmVolumeSlider);
                Assert.IsNotNull(cc.NotificationVolumeSlider);
                Assert.IsNotNull(cc.RingVolumeSlider);
                Assert.IsNotNull(cc.BrightnessSlider);
                Assert.IsTrue(cc.CallVolumeSlider.transform.IsChildOf(cc.LeftPanel));
                Assert.IsTrue(cc.AlarmVolumeSlider.transform.IsChildOf(cc.LeftPanel));
                Assert.IsTrue(cc.NotificationVolumeSlider.transform.IsChildOf(cc.LeftPanel));
                Assert.IsTrue(cc.RingVolumeSlider.transform.IsChildOf(cc.LeftPanel));

                Assert.IsNotNull(cc.BatterySaverButton);
                Assert.IsNotNull(cc.PhoneSettingsButton);
                Assert.AreEqual("OnBatterySaverClicked", cc.BatterySaverButton.Button.onClick.GetPersistentMethodName(0));
                Assert.AreEqual("OnPhoneSettingsClicked", cc.PhoneSettingsButton.Button.onClick.GetPersistentMethodName(0));

                // Sliders drive multi-stream audio on SystemBridge.
                cc.CallVolumeSlider.Value = 0.25f;
                cc.AlarmVolumeSlider.Value = 0.92f;
                cc.NotificationVolumeSlider.Value = 0.40f;
                cc.RingVolumeSlider.Value = 0.15f;
                Assert.AreEqual(0.25f, bridge.CallVolume01, 1e-3f);
                Assert.AreEqual(0.92f, bridge.AlarmVolume01, 1e-3f);
                Assert.AreEqual(0.40f, bridge.NotificationVolume01, 1e-3f);
                Assert.AreEqual(0.15f, bridge.RingVolume01, 1e-3f);

                // Battery saver toggle updates SystemBridge and highlights button.
                Assert.IsFalse(bridge.BatterySaverEnabled);
                cc.ToggleBatterySaver();
                Assert.IsTrue(bridge.BatterySaverEnabled);
                Assert.IsTrue(cc.BatterySaverButton.Selected);

                cc.ToggleBatterySaver();
                Assert.IsFalse(bridge.BatterySaverEnabled);
                Assert.IsFalse(cc.BatterySaverButton.Selected);

                // Phone settings tile launches com.android.settings as a floating app.
                StarredPhoneApp? launched = null;
                PhoneAppShortcutStore.DirectLaunchHandler = app => { launched = app; return true; };
                cc.OpenPhoneSettings();
                Assert.IsFalse(cc.IsShown);
                Assert.IsTrue(launched.HasValue);
                Assert.AreEqual("com.android.settings", launched.Value.PackageName);
            }
            finally
            {
                PhoneAppShortcutStore.DirectLaunchHandler = prevHandler;
                var ccComp = host.GetComponent<ControlCenterWindow>();
                if (ccComp != null)
                {
                    if (ccComp.LeftPanel != null) Object.DestroyImmediate(ccComp.LeftPanel.gameObject);
                    if (ccComp.Panel != null) Object.DestroyImmediate(ccComp.Panel.gameObject);
                    if (ccComp.RightPanel != null) Object.DestroyImmediate(ccComp.RightPanel.gameObject);
                }
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyControlCenterOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                Object.DestroyImmediate(bridgeGo);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void SystemAlertPopup_FollowsGazeLocksOnHoverAndDismissesAlarmOrTimer()
        {
            var yaw = 0f;
            var pitch = 0f;
            // Tracks user's gaze smoothly when not hovered.
            SystemAlertFollowRules.StepFollow(45f, 12f, isHovered: false, dt: 0.25f, ref yaw, ref pitch);
            Assert.Greater(yaw, 25f);
            Assert.Greater(pitch, 3f);

            // Locks steady while hovered so user can comfortably click buttons.
            var lockedYaw = yaw;
            var lockedPitch = pitch;
            SystemAlertFollowRules.StepFollow(95f, -20f, isHovered: true, dt: 0.50f, ref yaw, ref pitch);
            Assert.AreEqual(lockedYaw, yaw, 1e-4f);
            Assert.AreEqual(lockedPitch, pitch, 1e-4f);

            var host = new GameObject("SystemAlertHost");
            var head = new GameObject("Head");
            var bridgeGo = new GameObject("SysBridge");
            try
            {
                var bridge = bridgeGo.AddComponent<SystemBridge>();
                typeof(SystemBridge)
                    .GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(bridge, null);
                var fusion = head.AddComponent<HeadPoseFusion>();
                var popup = host.AddComponent<SystemAlertPopupWindow>();
                typeof(SystemAlertPopupWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(popup, fusion);
                typeof(SystemAlertPopupWindow)
                    .GetMethod("Start", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(popup, null);

                // Alarm with Ignora + Posticipa.
                bridge.SetTestSystemAlert(new SystemBridge.SystemAlertInfo
                {
                    HasAlert = true,
                    Key = "alarm_1",
                    PackageName = "com.google.android.deskclock",
                    AppName = "Orologio",
                    Title = "Sveglia 07:30",
                    Text = "Buongiorno",
                    Kind = SystemBridge.SystemAlertKind.Alarm,
                    PrimaryActionLabel = "Ignora",
                    SecondaryActionLabel = "Posticipa",
                });
                Assert.IsTrue(popup.IsShown);
                Assert.AreEqual("Ignora", popup.PrimaryButton.Label.text);
                Assert.IsTrue(popup.SecondaryButton.gameObject.activeSelf);
                Assert.AreEqual("Posticipa", popup.SecondaryButton.Label.text);

                // Triggering primary dismiss action hides popup and clears active alert on SystemBridge.
                popup.TriggerPrimaryAction();
                Assert.IsFalse(popup.IsShown);
                Assert.IsFalse(bridge.ActiveSystemAlert.HasAlert);

                // Timer with single Interrompi action hides secondary button cleanly.
                bridge.SetTestSystemAlert(new SystemBridge.SystemAlertInfo
                {
                    HasAlert = true,
                    Key = "timer_1",
                    PackageName = "com.google.android.deskclock",
                    AppName = "Orologio",
                    Title = "Timer pasta",
                    Text = "Tempo scaduto",
                    Kind = SystemBridge.SystemAlertKind.Timer,
                    PrimaryActionLabel = "Interrompi",
                    SecondaryActionLabel = "",
                });
                Assert.IsTrue(popup.IsShown);
                Assert.IsFalse(popup.SecondaryButton.gameObject.activeSelf);
                popup.Dismiss();
                Assert.IsFalse(popup.IsShown);
                Assert.IsFalse(bridge.ActiveSystemAlert.HasAlert);
            }
            finally
            {
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                Object.DestroyImmediate(bridgeGo);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void WindowEdgeSnap_AlignsHeightWith5CmGapAndTriggers8MsHaptic()
        {
            var head = new GameObject("SnapHead");
            var anchor = M3.Canvas("AnchorWin", null, new Vector2(800f, 500f), 1.80f, M3Theme.SurfaceContainer);
            var dragged = M3.Canvas("DraggedWin", null, new Vector2(800f, 500f), 1.80f, M3Theme.SurfaceContainer);
            var prevHaptic = HapticFeedback.OnPulseForTesting;
            var hapticDurations = new List<int>();
            try
            {
                HapticFeedback.OnPulseForTesting = ms => hapticDurations.Add(ms);
                WatchGrabController.Release();

                var radius = 1.80f;
                var halfAnchor = WindowEdgeSnapRules.ComputeWorldHalfWidth(anchor);
                var halfDragged = WindowEdgeSnapRules.ComputeWorldHalfWidth(dragged);
                var idealAngleRad = Mathf.Atan(halfAnchor / radius) + Mathf.Atan(halfDragged / radius) +
                                    (WindowEdgeSnapRules.k_SnapGapMeters / radius);

                head.transform.position = Vector3.zero;
                head.transform.rotation = Quaternion.identity;

                // Anchor window at yaw 0 deg, Y = 0.25m, Z = 1.80m.
                anchor.position = new Vector3(0f, 0.25f, radius);
                anchor.rotation = M3Theme.FacingRotation(anchor.position, Vector3.zero);
                FloatingWindowHandle.Configure(anchor, () => { });
                FloatingWindowHandle.Configure(dragged, () => { });

                // Right-side candidate within snap engage range, offset in Y by +0.09m.
                var nearRightYawRad = idealAngleRad + (0.04f / radius);
                var candRight = new Vector3(Mathf.Sin(nearRightYawRad) * radius, 0.34f, Mathf.Cos(nearRightYawRad) * radius);
                var candidates = new[]
                {
                    new WindowEdgeSnapRules.WindowBoundsInfo(anchor, anchor.position, halfAnchor,
                        WindowEdgeSnapRules.ComputeWorldHalfHeight(anchor)),
                };

                var rightSnap = WindowEdgeSnapRules.TrySnapToNeighbor(Vector3.zero, candRight, halfDragged,
                    sphericalFacing: false, candidates);
                Assert.IsTrue(rightSnap.Snapped);
                Assert.AreEqual(1, rightSnap.Side);
                Assert.AreEqual(anchor.position.y, rightSnap.Position.y, 1e-4f,
                    "Magnetic snap must align window Y height identically.");

                var actualRightAngle = Mathf.Atan2(rightSnap.Position.x, rightSnap.Position.z);
                Assert.AreEqual(idealAngleRad, actualRightAngle, 1e-4f,
                    "Snapped separation must leave an exact 5 cm edge gap along the viewing arc.");

                // Left-side candidate within snap engage range.
                var nearLeftYawRad = -idealAngleRad - (0.04f / radius);
                var candLeft = new Vector3(Mathf.Sin(nearLeftYawRad) * radius, 0.19f, Mathf.Cos(nearLeftYawRad) * radius);
                var leftSnap = WindowEdgeSnapRules.TrySnapToNeighbor(Vector3.zero, candLeft, halfDragged,
                    sphericalFacing: false, candidates);
                Assert.IsTrue(leftSnap.Snapped);
                Assert.AreEqual(-1, leftSnap.Side);
                Assert.AreEqual(anchor.position.y, leftSnap.Position.y, 1e-4f);

                // Hysteresis hold vs release beyond release margin.
                var holdYawRad = idealAngleRad + ((WindowEdgeSnapRules.k_SnapEngageMeters + 0.03f) / radius);
                var holdCand = new Vector3(Mathf.Sin(holdYawRad) * radius, 0.25f, Mathf.Cos(holdYawRad) * radius);
                Assert.IsFalse(WindowEdgeSnapRules.TrySnapToNeighbor(Vector3.zero, holdCand, halfDragged, false, candidates).Snapped);
                Assert.IsTrue(WindowEdgeSnapRules.TrySnapToNeighbor(Vector3.zero, holdCand, halfDragged, false, candidates, anchor, 1).Snapped);

                // Live WatchGrabController drag triggers exact 8 ms haptic pulse once per snap engagement.
                var grabbedStart = new Vector3(Mathf.Sin(nearRightYawRad) * radius, 0.32f, Mathf.Cos(nearRightYawRad) * radius);
                dragged.position = grabbedStart;
                dragged.rotation = M3Theme.FacingRotation(grabbedStart, Vector3.zero);
                WatchGrabController.ToggleGrabPanel(dragged, head.transform);
                Assert.IsTrue(WatchGrabController.IsHolding(dragged));

                head.transform.rotation = Quaternion.Euler(0f, 0.2f, 0f);
                typeof(WatchGrabController)
                    .GetMethod("ApplyDelta", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(null, new object[] { head.transform.position, 0.05f, 0f, 0f });

                Assert.AreEqual(1, hapticDurations.Count);
                Assert.AreEqual(8, hapticDurations[0]);
                Assert.AreEqual(anchor.position.y, dragged.position.y, 1e-4f);

                // Second slight move while still snapped must NOT re-buzz continuously.
                typeof(WatchGrabController)
                    .GetMethod("ApplyDelta", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(null, new object[] { head.transform.position, 0.05f, 0f, 0f });
                Assert.AreEqual(1, hapticDurations.Count);
            }
            finally
            {
                HapticFeedback.OnPulseForTesting = prevHaptic;
                WatchGrabController.Release();
                Object.DestroyImmediate(anchor.gameObject);
                Object.DestroyImmediate(dragged.gameObject);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void ChromaticAberration_OpticalCenterInverseWarpAndPersistentControlCenterToggle()
        {
            var prevPref = SettingsPanelHub.ChromaticAberrationFix;
            var rigGo = new GameObject("ChromaticRig");
            var host = new GameObject("ControlCenterChromaticHost");
            var head = new GameObject("Head");
            var distortionShader = Shader.Find("CardboardXR/Distortion");
            Material[] mats = null;
            try
            {
                var lens = new LensDistortion(ViewerParams.CardboardV1, 0.1466f, 0.0657f);
                var centerLeft = lens.GetOpticalCenterUv(Eye.Left);
                var centerRight = lens.GetOpticalCenterUv(Eye.Right);
                Assert.That(centerLeft.x, Is.InRange(0.25f, 0.75f));
                Assert.That(centerLeft.y, Is.InRange(0.25f, 0.75f));
                Assert.AreEqual(1f - centerLeft.x, centerRight.x, 1e-4f);

                // Zero warp at exact optical center; periphery pulls Red inward & Blue outward.
                Assert.AreEqual(centerLeft, LensDistortion.ComputeChromaticChannelUv(
                    centerLeft, centerLeft, LensDistortion.k_ChromaticRedScale, 1f));
                var edgeUv = new Vector2(0.95f, 0.85f);
                var rUv = LensDistortion.ComputeChromaticChannelUv(edgeUv, centerLeft, LensDistortion.k_ChromaticRedScale, 1f);
                var bUv = LensDistortion.ComputeChromaticChannelUv(edgeUv, centerLeft, LensDistortion.k_ChromaticBlueScale, 1f);
                Assert.Less((rUv - centerLeft).magnitude, (edgeUv - centerLeft).magnitude);
                Assert.Greater((bUv - centerLeft).magnitude, (edgeUv - centerLeft).magnitude);

                var rig = rigGo.AddComponent<StereoRig>();
                if (distortionShader != null)
                {
                    mats = new[] { new Material(distortionShader), new Material(distortionShader) };
                    Assert.IsTrue(mats[0].HasProperty("_ChromaticAmount"));
                    Assert.IsTrue(mats[0].HasProperty("_ChromaticCenter"));
                    typeof(StereoRig)
                        .GetField("m_Materials", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                        ?.SetValue(rig, mats);
                }

                // Persistence across simulated restart via PlayerPrefs.
                SettingsPanelHub.SetChromaticAberrationFix(false);
                Assert.IsFalse(SettingsPanelHub.ChromaticAberrationFix);
                Assert.IsNotNull(M3Shapes.ChromaticFix);

                head.transform.position = new Vector3(0f, 1.6f, 0f);
                var fusion = head.AddComponent<HeadPoseFusion>();
                var cc = host.AddComponent<ControlCenterWindow>();
                typeof(ControlCenterWindow)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, fusion);
                typeof(ControlCenterWindow)
                    .GetField("m_Rig", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(cc, rig);

                cc.OpenOrBringToFront();
                Assert.IsNotNull(cc.ChromaticAberrationButton);
                Assert.IsTrue(cc.ChromaticAberrationButton.transform.IsChildOf(cc.Panel));
                Assert.IsFalse(cc.ChromaticAberrationButton.Selected);

                cc.ToggleChromaticAberration();
                Assert.IsTrue(SettingsPanelHub.ChromaticAberrationFix);
                Assert.IsTrue(cc.ChromaticAberrationButton.Selected);

                rig.ApplyChromaticAberration(SettingsPanelHub.ChromaticAberrationFix);
                Assert.AreEqual(1f, rig.ChromaticAberrationAmount, 1e-4f);
                if (mats != null)
                    Assert.AreEqual(1f, mats[0].GetFloat("_ChromaticAmount"), 1e-4f);

                // Clear in-memory cache and re-read from PlayerPrefs as on next app launch.
                SettingsPanelHub.ResetChromaticAberrationCacheForTesting();
                Assert.IsTrue(SettingsPanelHub.ChromaticAberrationFix,
                    "Chromatic aberration toggle state must persist across app restarts.");

                rig.SetMono(true);
                rig.ApplyChromaticAberration(true);
                Assert.AreEqual(0f, rig.ChromaticAberrationAmount, 1e-4f,
                    "Chromatic pre-distortion should stay disabled in non-VR Mono mode.");
            }
            finally
            {
                var ccComp = host.GetComponent<ControlCenterWindow>();
                if (ccComp != null)
                {
                    if (ccComp.LeftPanel != null) Object.DestroyImmediate(ccComp.LeftPanel.gameObject);
                    if (ccComp.Panel != null) Object.DestroyImmediate(ccComp.Panel.gameObject);
                    if (ccComp.RightPanel != null) Object.DestroyImmediate(ccComp.RightPanel.gameObject);
                }
                SettingsPanelHub.SetChromaticAberrationFix(prevPref);
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyControlCenterOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                if (mats != null)
                {
                    foreach (var m in mats)
                        if (m != null) Object.DestroyImmediate(m);
                }
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void CinemaMode_FliesTo35mCurvedMaxiscreenHidesOthersDimsPillAndEnvironment()
        {
            var head = new GameObject("CinemaHead");
            var primary = M3.Canvas("Primary Screen", null, new Vector2(960f, 540f), 1.60f, M3Theme.SurfaceContainer);
            var secondary = M3.Canvas("Secondary Screen", null, new Vector2(720f, 480f), 1.60f, M3Theme.SurfaceContainer);
            var quadObj = new GameObject("CurveTestQuad", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            try
            {
                head.transform.position = new Vector3(0f, 1.6f, 0f);
                head.transform.rotation = Quaternion.identity;

                primary.position = new Vector3(0f, 1.6f, 1.60f);
                primary.rotation = M3Theme.FacingRotation(primary.position, head.transform.position);
                secondary.position = new Vector3(1.1f, 1.6f, 1.60f);
                secondary.rotation = M3Theme.FacingRotation(secondary.position, head.transform.position);
                var origPos = primary.position;
                var origScale = primary.localScale;

                // Top Ornament bar with a background Image & right-side button so we verify both curve in Cinema Mode.
                var ornamentImg = M3.Surface("Top Ornament", primary, new Vector2(0f, 270f + 26f), new Vector2(440f, 38f),
                    M3Theme.SurfaceContainerHigh, M3Theme.k_ShapeFull, raycastTarget: false);
                var ornament = ornamentImg.rectTransform;
                var topRightChild = M3.IconButton("Top Right Tool", ornament, "movie", M3Button.Variant.Tonal,
                    new Vector2(180f, 0f), () => { }, 36f);
                var handlePrimary = FloatingWindowHandle.Configure(primary, () => { }, allowCinemaMode: true);
                var handleSecondary = FloatingWindowHandle.Configure(secondary, () => { });
                SpatialWindowVisuals.SetActiveHead(head.transform);

                Assert.IsNotNull(handlePrimary.CinemaButton, "Phone app windows configured with allowCinemaMode must expose Cinema Mode button.");
                Assert.IsNull(handleSecondary.CinemaButton, "Non-phone-app windows must not expose a Cinema Mode button.");
                Assert.IsNull(handleSecondary.TopCinemaPill, "Non-phone-app windows must not create Top Cinema Pill.");
                Assert.IsNotNull(handlePrimary.TopCinemaPill);
                var minXNoOverlap = ornament.anchoredPosition.x + ornament.rect.width * 0.5f +
                                    handlePrimary.TopCinemaPill.rect.width * 0.5f - 2f;
                Assert.GreaterOrEqual(handlePrimary.TopCinemaPill.anchoredPosition.x, minXNoOverlap,
                    "Top Cinema Pill must sit cleanly clear of any Top Ornament.");

                // Dynamic Pill opacity drops cleanly to 15% when Cinema Mode is active.
                Assert.AreEqual(SettingsSummoner.k_PillRestOpacity,
                    SettingsSummoner.ComputeDynamicPillOpacity(0f, cinemaMode: false), 1e-4f);
                Assert.AreEqual(0.15f,
                    SettingsSummoner.ComputeDynamicPillOpacity(0f, cinemaMode: true), 1e-4f);
                Assert.AreEqual(SettingsSummoner.k_PillExpandedOpacity,
                    SettingsSummoner.ComputeDynamicPillOpacity(1f, cinemaMode: true), 1e-4f);

                // Theater lighting dimmer brightness curve drops smoothly to 8%.
                Assert.AreEqual(1f, SpatialFocusBackdrop.EvaluateTheaterBrightness(0f), 1e-4f);
                Assert.AreEqual(0.08f, SpatialFocusBackdrop.EvaluateTheaterBrightness(1f), 1e-4f);

                // CurvedScreenMeshEffect subdivides a 4-vertex quad into 24 curved concave strips.
                var quadRt = (RectTransform)quadObj.transform;
                quadRt.sizeDelta = new Vector2(960f, 540f);
                var curveFx = quadObj.AddComponent<CurvedScreenMeshEffect>();
                curveFx.RadiusLocal = 1200f;
                curveFx.HorizontalSegments = 24;
                curveFx.CurvatureAmount = 1f;
                using (var vh = new VertexHelper())
                {
                    var uv0 = Vector4.zero;
                    vh.AddVert(new Vector3(-480f, -270f, 0f), Color.white, uv0);
                    vh.AddVert(new Vector3(-480f, 270f, 0f), Color.white, uv0);
                    vh.AddVert(new Vector3(480f, 270f, 0f), Color.white, uv0);
                    vh.AddVert(new Vector3(480f, -270f, 0f), Color.white, uv0);
                    vh.AddTriangle(0, 1, 2);
                    vh.AddTriangle(2, 3, 0);
                    curveFx.ModifyMesh(vh);

                    Assert.AreEqual((24 + 1) * 2, vh.currentVertCount, "Quad must subdivide into 24 columns.");
                    var vLeft = default(UIVertex);
                    var vCenter = default(UIVertex);
                    vh.PopulateUIVertex(ref vLeft, 0);
                    vh.PopulateUIVertex(ref vCenter, 12 * 2);
                    Assert.Less(vLeft.position.z, -50f, "Outer edges should bend concavely toward viewer (-Z).");
                    Assert.AreEqual(0f, vCenter.position.z, 1e-3f, "Center column must stay at Z = 0.");
                }

                // Enter Cinema Mode & step animation over flight + theater lights-out duration.
                CinemaModeController.Enter(primary, head.transform, immediate: false);
                Assert.IsTrue(CinemaModeController.IsActive);
                Assert.IsTrue(CinemaModeController.IsCinemaPanel(primary));
                Assert.IsTrue(SettingsPanelHub.IsCinemaMode);
                Assert.IsFalse(secondary.gameObject.activeSelf, "Other floating windows must hide in Cinema Mode.");

                CinemaModeController.Tick(0.45f);
                Assert.That(CinemaModeController.CurrentDimProgress, Is.InRange(0.2f, 0.5f),
                    "Theater lights should dim gradually rather than snapping instantly.");

                var visuals = primary.GetComponent<SpatialWindowVisuals>();
                var updateVisuals = typeof(SpatialWindowVisuals).GetMethod("UpdateVisuals",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                for (var step = 0; step < 12; step++)
                {
                    CinemaModeController.Tick(0.12f);
                    updateVisuals?.Invoke(visuals, new object[] { 0.12f });
                }

                Assert.AreEqual(CinemaModeController.k_CinemaDistanceMeters,
                    Vector3.Distance(head.transform.position, primary.position), 0.02f,
                    "Cinema screen must sit at 3.5 m distance.");
                Assert.Greater(primary.localScale.x, origScale.x * 1.4f,
                    "Cinema screen must expand into a giant maxiscreen.");
                Assert.AreEqual(1f, M3Fade.GetPerspectiveScale(primary.gameObject), 1e-4f,
                    "Cinema Mode must keep perspective scale multiplier neutral so SyncBaseScale never shrinks the window.");
                Assert.AreEqual(1f, SpatialFocusBackdrop.CinemaDimAmount, 1e-4f);
                Assert.IsNotNull(primary.GetComponent<CurvedScreenMeshEffect>());
                Assert.AreEqual(1f, primary.GetComponent<CurvedScreenMeshEffect>().CurvatureAmount, 1e-3f);

                // Top Ornament pill, Grab Pill, and Top Right Child / Resize Corner must all follow the curved screen.
                var topOrnamentFx = ornament.GetComponent<CurvedScreenMeshEffect>();
                Assert.IsNotNull(topOrnamentFx, "Top Ornament background pill must receive CurvedScreenMeshEffect.");
                Assert.AreEqual(1f, topOrnamentFx.CurvatureAmount, 1e-3f);
                var grabPill = primary.Find("Window Floating Handle/Move Window/Grab Pill");
                Assert.IsNotNull(grabPill?.GetComponent<CurvedScreenMeshEffect>(), "Bottom Grab Pill must curve too.");
                var resizeCorner = primary.Find("Window Resize Corner") as RectTransform;
                Assert.IsNotNull(resizeCorner);
                Assert.IsNull(resizeCorner.GetComponent<CurvedScreenMeshEffect>(),
                    "Resize corner uses rigid tangent placement rather than double-curving.");
                Assert.Less(resizeCorner.localPosition.z, -20f,
                    "Bottom-right resize corner must shift forward along the curve so it stays outside the screen corner.");
                Assert.Greater(Quaternion.Angle(Quaternion.identity, resizeCorner.localRotation), 5f,
                    "Bottom-right resize corner must tilt tangent to the screen curve.");
                Assert.Less(((RectTransform)topRightChild.transform).localPosition.z, -5f,
                    "Top Ornament buttons must shift forward along the screen curve.");
                var depthHandle = primary.Find("Window Depth Handle") as RectTransform;
                Assert.IsNotNull(depthHandle, "Every floating window must expose a right-side depth handle.");
                Assert.IsNull(depthHandle.GetComponent<CurvedScreenMeshEffect>());
                Assert.Greater(depthHandle.anchoredPosition.x, primary.rect.width * 0.5f,
                    "Depth handle must sit cleanly outside the right edge of the window.");
                Assert.Less(depthHandle.localPosition.z, -20f,
                    "Right-side depth handle must follow the curved screen in -Z.");
                Assert.Greater(Quaternion.Angle(Quaternion.identity, depthHandle.localRotation), 5f,
                    "Right-side depth handle must tilt tangent to the curved screen.");

                // Exit smoothly over animation steps and verify scale/pose + flat chrome restore cleanly.
                CinemaModeController.Exit(immediate: false);
                for (var step = 0; step < 18; step++)
                {
                    CinemaModeController.Tick(0.12f);
                    updateVisuals?.Invoke(visuals, new object[] { 0.12f });
                }
                Assert.IsFalse(CinemaModeController.IsActive);
                Assert.IsFalse(SettingsPanelHub.IsCinemaMode);
                Assert.IsTrue(secondary.gameObject.activeSelf, "Hidden windows must reappear when exiting Cinema Mode.");
                Assert.Less(Vector3.Distance(primary.position, origPos), 1e-3f);
                Assert.AreEqual(origScale.x, primary.localScale.x, 1e-4f,
                    "Exiting Cinema Mode must restore the exact original window size instead of shrinking it.");
                Assert.AreEqual(0f, resizeCorner.localPosition.z, 1e-3f, "Resize corner Z must flatten on exit.");
                Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, resizeCorner.localRotation), 1e-2f);
                Assert.AreEqual(0f, SpatialFocusBackdrop.CinemaDimAmount, 1e-4f);

                // If user walked/looked far away during Cinema Mode, Exit brings the window back in front instead of leaving it tiny and far away.
                primary.position = new Vector3(0f, 1.6f, 4.20f);
                primary.localScale = origScale;
                M3Fade.SetBaseScale(primary.gameObject, origScale);
                CinemaModeController.Enter(primary, head.transform, immediate: true);
                CinemaModeController.Exit(immediate: true);
                Assert.LessOrEqual(Vector3.Distance(head.transform.position, primary.position), 1.80f,
                    "Restoring a far-away window on Cinema Exit must bring it back comfortably in front of the user.");
                Assert.AreEqual(origScale.x, primary.localScale.x, 1e-4f);
            }
            finally
            {
                SpatialWindowVisuals.SetActiveHead(null);
                CinemaModeController.Exit(immediate: true);
                SpatialFocusBackdrop.ResetAll();
                SettingsPanelHub.NotifyCinemaMode(false);
                Object.DestroyImmediate(quadObj);
                Object.DestroyImmediate(primary.gameObject);
                Object.DestroyImmediate(secondary.gameObject);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void CinemaMode_FollowsGazeRecentersAndHidesCursorAfter6sAndDepthHandleAdjustsDistance()
        {
            CinemaModeController.Exit(immediate: true);
            WatchGrabController.Release();
            var headGo = new GameObject("CinemaFollowHead");
            var gaze = headGo.AddComponent<GazePointer>();
            var primary = M3.Canvas("DepthCinemaWin", null, new Vector2(960f, 540f), 1.65f, M3Theme.SurfaceContainer);
            try
            {
                headGo.transform.position = new Vector3(0f, 1.6f, 0f);
                headGo.transform.rotation = Quaternion.identity;
                primary.position = new Vector3(0f, 1.6f, 1.65f);
                primary.rotation = M3Theme.FacingRotation(primary.position, headGo.transform.position);
                FloatingWindowHandle.Configure(primary, () => { });

                // Right-side vertical depth handle: look up -> pushes farther, look down -> pulls closer.
                Assert.Greater(WatchGrabController.ComputeAdjustedDepth(1.65f, 10f), 2.20f);
                Assert.Less(WatchGrabController.ComputeAdjustedDepth(1.65f, -10f), 1.10f);
                WatchGrabController.ToggleDepthPanel(primary, headGo.transform, gaze.PointerRay);
                Assert.IsTrue(WatchGrabController.IsAdjustingDepthPanel(primary));
                headGo.transform.rotation = Quaternion.Euler(-12f, 0f, 0f); // look up (+12 deg pitch)
                WatchGrabController.Update(gaze);
                var pushedDist = Vector3.Distance(headGo.transform.position, primary.position);
                Assert.Greater(pushedDist, 2.25f, "Looking up while holding right depth handle must push the window farther away.");
                headGo.transform.rotation = Quaternion.Euler(12f, 0f, 0f); // look down (-12 deg pitch)
                WatchGrabController.Update(gaze);
                var pulledDist = Vector3.Distance(headGo.transform.position, primary.position);
                Assert.Less(pulledDist, 1.10f, "Looking down while holding right depth handle must pull the window closer.");
                WatchGrabController.Release();

                // Cinema Mode: follow head outside deadzone, then recenter & hide cursor after 6s idle.
                headGo.transform.rotation = Quaternion.identity;
                CinemaModeController.Enter(primary, headGo.transform, immediate: true);
                Assert.IsFalse(CinemaModeController.ShouldSuppressCursor);

                // Rotate head 35 deg right: screen follows around user smoothly.
                headGo.transform.rotation = Quaternion.Euler(0f, 35f, 0f);
                for (var i = 0; i < 15; i++)
                    CinemaModeController.Tick(0.10f, gaze);
                var toScreen = (primary.position - headGo.transform.position).normalized;
                Assert.Less(Vector3.Angle(headGo.transform.forward, toScreen), 16f,
                    "Cinema screen must follow gaze smoothly outside comfort deadzone.");

                // Stay still for 6.0+ seconds -> recenters strictly to exact gaze center and hides cursor.
                for (var i = 0; i < 65; i++)
                    CinemaModeController.Tick(0.10f, gaze);
                Assert.IsTrue(CinemaModeController.IsIdle);
                Assert.IsTrue(CinemaModeController.ShouldSuppressCursor);
                toScreen = (primary.position - headGo.transform.position).normalized;
                Assert.Less(Vector3.Angle(headGo.transform.forward, toScreen), 1.5f,
                    "After 6 s idle, Cinema screen must recenter onto exact center of gaze.");

                // Tiny < 2 deg jitter must keep cursor hidden; >= 5 deg cursor move wakes cursor immediately.
                gaze.CursorAnglesDeg = new Vector2(1.5f, 0f);
                CinemaModeController.Tick(0.10f, gaze);
                Assert.IsTrue(CinemaModeController.ShouldSuppressCursor);
                gaze.CursorAnglesDeg = new Vector2(7.0f, 0f);
                CinemaModeController.Tick(0.10f, gaze);
                Assert.IsFalse(CinemaModeController.ShouldSuppressCursor,
                    "Moving the cursor noticeably must wake it from idle hide.");

                // Re-enter idle, then verify click wakes cursor via NotifyUserInteraction.
                gaze.CursorAnglesDeg = Vector2.zero;
                CinemaModeController.Tick(0.10f, gaze);
                for (var i = 0; i < 65; i++)
                    CinemaModeController.Tick(0.10f, gaze);
                Assert.IsTrue(CinemaModeController.ShouldSuppressCursor);
                CinemaModeController.NotifyUserInteraction();
                Assert.IsFalse(CinemaModeController.ShouldSuppressCursor,
                    "Clicking must immediately wake the hidden Cinema cursor.");

                // Depth handle also adjusts active Cinema Mode distance.
                WatchGrabController.ToggleDepthPanel(primary, headGo.transform, gaze.PointerRay);
                headGo.transform.rotation = Quaternion.Euler(-15f, 35f, 0f);
                WatchGrabController.Update(gaze);
                Assert.Greater(CinemaModeController.CurrentDistanceMeters, CinemaModeController.k_CinemaDistanceMeters + 0.5f);
                WatchGrabController.Release();
            }
            finally
            {
                WatchGrabController.Release();
                CinemaModeController.Exit(immediate: true);
                SpatialFocusBackdrop.ResetAll();
                SettingsPanelHub.NotifyCinemaMode(false);
                Object.DestroyImmediate(primary.gameObject);
                Object.DestroyImmediate(headGo);
            }
        }

        [Test]
        public void NotificationOverlay_ThreePhaseHudFreezeSpringExpandAndAbsorbToPill()
        {
            var prevUnread = SettingsPanelHub.UnreadNotificationCount;
            var prevHandler = PhoneAppShortcutStore.DirectLaunchHandler;
            var prevPending = PhoneAppShortcutStore.PendingDirectLaunch;
            var host = new GameObject("NotifOverlay3PhaseHost");
            var summonerGo = new GameObject("SummonerHost");
            var head = new GameObject("Head");
            var panel = M3.Canvas("DummyPanel", null, new Vector2(400f, 100f), 1.5f, M3Theme.SurfaceContainer);
            var gear = M3.Canvas("DummyGear", null, new Vector2(60f, 60f), 1.0f, M3Theme.SurfaceContainer);
            try
            {
                SettingsPanelHub.NotifyUnreadNotifications(0);
                head.transform.position = new Vector3(0f, 1.6f, 0f);
                head.transform.rotation = Quaternion.identity;
                var fusion = head.AddComponent<HeadPoseFusion>();

                var summoner = summonerGo.AddComponent<SettingsSummoner>();
                typeof(SettingsSummoner)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(summoner, fusion);
                typeof(SettingsSummoner)
                    .GetField("m_Panel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(summoner, panel);
                typeof(SettingsSummoner)
                    .GetField("m_Button", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(summoner, gear);
                typeof(SettingsSummoner)
                    .GetMethod("BuildLookUpBar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(summoner, null);
                Assert.IsNotNull(summoner.LookUpNotifDot);
                Assert.IsNotNull(summoner.LookUpRestNotifDot);
                Assert.IsFalse(summoner.LookUpNotifDot.activeSelf);

                var overlay = host.AddComponent<NotificationOverlayController>();
                typeof(NotificationOverlayController)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(overlay, fusion);

                var item = new SystemBridge.NotificationItem
                {
                    Id = 77,
                    Key = "0|com.whatsapp|77|null|1000",
                    PackageName = "com.whatsapp",
                    AppName = "WhatsApp",
                    Title = "Marco",
                    Text = "Ciao! Stasera ci troviamo alle 21 al solito posto per la proiezione?",
                    PostTimeMs = 1700000000000L,
                };

                // Phase 1: Appears glued to HUD rearview-mirror following yaw & negative pitch.
                overlay.ShowNotificationForTesting(item);
                Assert.IsTrue(overlay.IsShown);
                Assert.AreEqual(NotificationBannerPhase.HudFollow, overlay.CurrentPhase);
                Assert.IsFalse(overlay.ActionsRow.gameObject.activeSelf);
                Assert.AreEqual(TMPro.TextWrappingModes.NoWrap, overlay.BodyText.textWrappingMode);

                var ovPanel = typeof(NotificationOverlayController)
                    .GetField("m_Panel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(overlay) as RectTransform;

                head.transform.rotation = Quaternion.Euler(20f, 52f, 0f); // Looking down 20 deg, turned right 52 deg
                for (var i = 0; i < 12; i++)
                    overlay.StepBannerForTesting(0.05f);
                Assert.AreEqual(NotificationBannerPhase.HudFollow, overlay.CurrentPhase);
                var hudDir = (ovPanel.position - head.transform.position).normalized;
                var hudYaw = Mathf.Atan2(hudDir.x, hudDir.z) * Mathf.Rad2Deg;
                Assert.AreEqual(52f, hudYaw, 2.5f);

                // Phase 2: Raising head >= 25 deg freezes banner in 3D space at 30 deg & 1.40m and spring-expands UI + buttons.
                head.transform.rotation = Quaternion.Euler(-26f, 22f, 0f);
                for (var i = 0; i < 18; i++)
                    overlay.StepBannerForTesting(0.04f);

                Assert.AreEqual(NotificationBannerPhase.Frozen, overlay.CurrentPhase);
                Assert.IsTrue(overlay.ActionsRow.gameObject.activeSelf);
                Assert.AreEqual(AppLocalization.Translate("Rispondi"), overlay.ReplyButton.Label.text);
                Assert.AreEqual(AppLocalization.Translate("Chiudi"), overlay.CloseActionButton.Label.text);
                Assert.AreEqual(TMPro.TextWrappingModes.Normal, overlay.BodyText.textWrappingMode);
                Assert.Greater(ovPanel.sizeDelta.y, NotificationOverlayController.k_CompactHeight + 40f);
                Assert.AreEqual(NotificationBannerRules.k_FreezeAnchorDistanceMeters,
                    Vector3.Distance(head.transform.position, ovPanel.position), 0.03f);
                var frozenPos = ovPanel.position;

                // Looking down < 15 deg leaves the banner nailed up at its frozen 3D position until 1.0s elapses.
                head.transform.rotation = Quaternion.Euler(10f, -30f, 0f); // 10 deg down, rotated away
                overlay.StepBannerForTesting(0.55f);
                Assert.AreEqual(NotificationBannerPhase.Frozen, overlay.CurrentPhase);
                Assert.Less(Vector3.Distance(frozenPos, ovPanel.position), 0.02f,
                    "Frozen banner must stay anchored overhead rather than following head downward.");

                overlay.StepBannerForTesting(0.55f); // Total look-away 1.1s >= 1.0s -> AbsorbingToPill
                Assert.AreEqual(NotificationBannerPhase.AbsorbingToPill, overlay.CurrentPhase);
                overlay.StepBannerForTesting(0.45f); // Complete absorb
                Assert.IsFalse(overlay.IsShown);
                Assert.Greater(SettingsPanelHub.UnreadNotificationCount, 0);

                // Sync unread luminous dot on SettingsSummoner.
                typeof(SettingsSummoner)
                    .GetMethod("SyncUnreadBadges", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(summoner, null);
                Assert.IsTrue(summoner.LookUpNotifDot.activeSelf, "Luminous dot beside notifications icon must light up.");
                Assert.IsTrue(summoner.LookUpRestNotifDot.activeSelf, "Resting pill luminous dot must light up.");

                // Ignoring a new notification for 4s silently re-absorbs into the pill.
                SettingsPanelHub.NotifyUnreadNotifications(0);
                head.transform.rotation = Quaternion.identity;
                overlay.ShowNotificationForTesting(item);
                Assert.AreEqual(NotificationBannerPhase.HudFollow, overlay.CurrentPhase);
                overlay.StepBannerForTesting(4.05f);
                Assert.AreEqual(NotificationBannerPhase.AbsorbingToPill, overlay.CurrentPhase);
                overlay.StepBannerForTesting(0.45f);
                Assert.IsFalse(overlay.IsShown);
                Assert.Greater(SettingsPanelHub.UnreadNotificationCount, 0);

                // Clicking "Rispondi" opens the app notification directly.
                (string pkg, string lbl, string key)? launched = null;
                PhoneAppShortcutStore.DirectLaunchHandler = app =>
                {
                    launched = (app.PackageName, app.Label, app.NotificationKey);
                    return true;
                };
                head.transform.rotation = Quaternion.Euler(-28f, 0f, 0f);
                overlay.ShowNotificationForTesting(item);
                overlay.StepBannerForTesting(0.1f);
                Assert.AreEqual(NotificationBannerPhase.Frozen, overlay.CurrentPhase);
                overlay.SimulateReplyClickForTesting();
                Assert.IsTrue(launched.HasValue);
                Assert.AreEqual("com.whatsapp", launched.Value.pkg);
                Assert.IsFalse(overlay.IsShown);
            }
            finally
            {
                PhoneAppShortcutStore.DirectLaunchHandler = prevHandler;
                PhoneAppShortcutStore.PendingDirectLaunch = prevPending;
                SettingsPanelHub.NotifyUnreadNotifications(prevUnread);
                var ovPanel = typeof(NotificationOverlayController)
                    .GetField("m_Panel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(host.GetComponent<NotificationOverlayController>()) as RectTransform;
                if (ovPanel != null)
                    Object.DestroyImmediate(ovPanel.gameObject);
                var lookUp = typeof(SettingsSummoner)
                    .GetField("m_LookUpBar", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(summonerGo.GetComponent<SettingsSummoner>()) as RectTransform;
                if (lookUp != null)
                    Object.DestroyImmediate(lookUp.gameObject);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(summonerGo);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(gear.gameObject);
            }
        }

        [Test]
        public void IncomingCallBanner_VoiceAndVideoCallButtonsCameraHandoffAndAutoRestore()
        {
            var prevHandler = PhoneAppShortcutStore.DirectLaunchHandler;
            var prevPending = PhoneAppShortcutStore.PendingDirectLaunch;
            var prevCooling = SettingsPanelHub.CoolingMode;
            var host = new GameObject("CallBannerHost");
            var head = new GameObject("CallHead");
            var bridgeGo = new GameObject("SysBridge");
            var ptGo = new GameObject("Passthrough");
            var camGo = new GameObject("Cam");
            var screenGo = new GameObject("Screen");
            EnvironmentManager env = null;
            try
            {
                SettingsPanelHub.SetCoolingMode(false);
                env = head.AddComponent<EnvironmentManager>();
                env.EnsureInitialized();
                EnvironmentManager.ExitEnvironmentGlobal();
                head.transform.position = new Vector3(0f, 1.6f, 0f);
                head.transform.rotation = Quaternion.identity;
                var fusion = head.AddComponent<HeadPoseFusion>();
                fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                camGo.AddComponent<Camera>();
                screenGo.AddComponent<MeshRenderer>();
                var pt = ptGo.AddComponent<PassthroughController>();

                var bridge = bridgeGo.AddComponent<SystemBridge>();
                typeof(SystemBridge)
                    .GetMethod("Awake", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(bridge, null);

                var overlay = host.AddComponent<NotificationOverlayController>();
                typeof(NotificationOverlayController)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(overlay, fusion);

                var videoCtrl = head.AddComponent<VideoCallCameraController>();
                typeof(VideoCallCameraController)
                    .GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(videoCtrl, fusion);
                typeof(VideoCallCameraController)
                    .GetField("m_Passthrough", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(videoCtrl, pt);

                // 0. Incoming calls never open the center SystemAlertPopupWindow (top banner only).
                var centerPopup = host.AddComponent<SystemAlertPopupWindow>();
                typeof(SystemAlertPopupWindow)
                    .GetMethod("Start", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(centerPopup, null);
                bridge.SetTestSystemAlert(new SystemBridge.SystemAlertInfo
                {
                    HasAlert = true,
                    Key = "call_alert_ignore",
                    PackageName = "com.whatsapp",
                    AppName = "WhatsApp",
                    Title = "Luca",
                    Kind = SystemBridge.SystemAlertKind.Call,
                });
                Assert.IsFalse(centerPopup.IsShown, "Calls must appear in the top notification banner, not center popup.");

                // 1. Voice call arrives in top banner -> look up freezes & shows Rispondi / Silenzia / Rifiuta.
                var voiceCall = new SystemBridge.IncomingCallInfo
                {
                    HasIncomingCall = true,
                    Key = "call_voice_1",
                    PackageName = "com.whatsapp",
                    AppName = "WhatsApp",
                    CallerName = "Luca Rossi",
                    Text = "Chiamata vocale WhatsApp",
                    IsVideoCall = false,
                };
                bridge.SetTestIncomingCall(voiceCall);
                overlay.ShowIncomingCallForTesting(voiceCall);
                Assert.IsTrue(overlay.IsIncomingCallShown);
                Assert.IsFalse(overlay.IsIncomingVideoCall);

                head.transform.rotation = Quaternion.Euler(-27f, 15f, 0f);
                for (var i = 0; i < 12; i++)
                    overlay.StepBannerForTesting(0.05f);
                Assert.AreEqual(NotificationBannerPhase.Frozen, overlay.CurrentPhase);
                Assert.IsTrue(overlay.CallActionsRow.gameObject.activeSelf);
                Assert.AreEqual(AppLocalization.Translate("Rifiuta"), overlay.CallDeclineButton.Label.text);
                Assert.AreEqual(AppLocalization.Translate("Silenzia"), overlay.CallSilenceButton.Label.text);
                Assert.AreEqual(AppLocalization.Translate("Rispondi"), overlay.CallAnswerButton.Label.text);
                Assert.Less(((RectTransform)overlay.CallDeclineButton.transform).anchoredPosition.x, 0f,
                    "Rifiuta button must sit on the left.");
                Assert.AreEqual(0f, ((RectTransform)overlay.CallSilenceButton.transform).anchoredPosition.x, 1e-3f,
                    "Silenzia button must sit in the center.");
                Assert.Greater(((RectTransform)overlay.CallAnswerButton.transform).anchoredPosition.x, 0f,
                    "Rispondi button must sit on the right.");
                var hitSurf = typeof(NotificationOverlayController)
                    .GetField("m_HitSurface", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(overlay) as Image;
                Assert.IsNotNull(hitSurf);
                Assert.IsFalse(hitSurf.raycastTarget,
                    "Incoming call hit-surface must step aside while frozen so magnetic snap targets the 3 call buttons.");

                // Silencing keeps call banner open & marks silenced without ending call.
                overlay.SimulateCallSilenceForTesting();
                Assert.IsTrue(overlay.IsIncomingCallShown);
                Assert.IsTrue(overlay.IsCallSilenced);
                Assert.IsTrue(overlay.CallSilenceButton.Selected);

                // Declining closes the banner cleanly.
                overlay.SimulateCallDeclineForTesting();
                Assert.IsFalse(overlay.IsShown);
                Assert.IsFalse(bridge.ActiveIncomingCall.HasIncomingCall);

                // 2. Video call arrives -> answering switches to Environment, frees camera, and launches app.
                (string pkg, string lbl, string key)? launched = null;
                PhoneAppShortcutStore.DirectLaunchHandler = app =>
                {
                    launched = (app.PackageName, app.Label, app.NotificationKey);
                    return true;
                };
                var videoCall = new SystemBridge.IncomingCallInfo
                {
                    HasIncomingCall = true,
                    Key = "call_video_1",
                    PackageName = "com.whatsapp",
                    AppName = "WhatsApp",
                    CallerName = "Giulia",
                    Text = "Videochiamata in arrivo",
                    IsVideoCall = true,
                };
                overlay.ShowIncomingCallForTesting(videoCall);
                Assert.IsTrue(overlay.IsIncomingVideoCall);
                overlay.SimulateCallAnswerForTesting();

                Assert.IsFalse(overlay.IsShown);
                Assert.IsTrue(launched.HasValue);
                Assert.AreEqual("com.whatsapp", launched.Value.pkg);
                Assert.IsTrue(videoCtrl.IsVideoCallActive);
                Assert.IsTrue(SettingsPanelHub.VideoCallCameraActive);
                Assert.IsTrue(SettingsPanelHub.IsCameraPausedForExternalApp);
                Assert.IsTrue(pt.IsVideoCallCameraDisabled);
                Assert.AreEqual(HeadPoseFusion.Mode.ThreeDof, fusion.CurrentMode);
                Assert.IsTrue(EnvironmentManager.IsIsolated, "Video call should switch into a VR Environment while freeing camera.");

                // 3. While call stays ongoing, camera stays handed off; once call ends past debounce, camera auto-restores.
                videoCtrl.StepMonitoringForTesting(5.0f, callOngoing: true);
                Assert.IsTrue(videoCtrl.IsVideoCallActive);
                Assert.IsTrue(pt.IsVideoCallCameraDisabled);

                videoCtrl.StepMonitoringForTesting(1.0f, callOngoing: false);
                Assert.IsTrue(videoCtrl.IsVideoCallActive, "Brief call notification flicker < 2s debounce must not drop prematurely.");

                videoCtrl.StepMonitoringForTesting(1.2f, callOngoing: false);
                Assert.IsFalse(videoCtrl.IsVideoCallActive);
                Assert.IsFalse(SettingsPanelHub.VideoCallCameraActive);
                Assert.IsFalse(pt.IsVideoCallCameraDisabled);
                Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);
                Assert.IsFalse(EnvironmentManager.IsIsolated);
            }
            finally
            {
                PhoneAppShortcutStore.DirectLaunchHandler = prevHandler;
                PhoneAppShortcutStore.PendingDirectLaunch = prevPending;
                SettingsPanelHub.SetVideoCallCameraActive(false);
                SettingsPanelHub.SetCoolingMode(prevCooling);
                EnvironmentManager.ExitEnvironmentGlobal();
                if (env != null && env.DomeObject != null)
                    Object.DestroyImmediate(env.DomeObject);
                if (VideoCallCameraController.Instance != null && VideoCallCameraController.Instance.gameObject != head)
                    Object.DestroyImmediate(VideoCallCameraController.Instance.gameObject);
                var ovPanel = typeof(NotificationOverlayController)
                    .GetField("m_Panel", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.GetValue(host.GetComponent<NotificationOverlayController>()) as RectTransform;
                if (ovPanel != null)
                    Object.DestroyImmediate(ovPanel.gameObject);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(bridgeGo);
                Object.DestroyImmediate(ptGo);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(screenGo);
            }
        }

        static DemoCatalog CreateCatalog(params DemoCatalog.Entry[] entries)
        {
            var catalog = ScriptableObject.CreateInstance<DemoCatalog>();
            typeof(DemoCatalog)
                .GetField("m_Demos", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.SetValue(catalog, new List<DemoCatalog.Entry>(entries));
            return catalog;
        }

        static bool ContainsString(IReadOnlyList<string> list, string target)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i] == target)
                    return true;
            }
            return false;
        }

        static void AssertPairwiseClearance(SpatialWindowAnchor.FloatingSlotInput[] inputs, float[] resolved)
        {
            for (var i = 0; i < inputs.Length; i++)
            {
                for (var j = i + 1; j < inputs.Length; j++)
                {
                    var minSep = Mathf.Clamp(inputs[i].HalfWidthDeg, 6f, 28f) + 5f +
                                 Mathf.Clamp(inputs[j].HalfWidthDeg, 6f, 28f);
                    Assert.GreaterOrEqual(Mathf.Abs(resolved[i] - resolved[j]), minSep - 1e-3f,
                        $"Slots {i} ({resolved[i]:F1}) and {j} ({resolved[j]:F1}) overlapped.");
                }
            }
        }

        static List<Vector3> BuildHand3D(Quaternion rot)
        {
            var pivot = new Vector3(0f, 0f, 0.40f);
            var local = new Vector3[HandGeometry.JointCount];
            local[0] = new Vector3(0f, -0.07f, 0f);
            local[5] = new Vector3(-0.035f, 0.01f, 0f);
            local[6] = new Vector3(-0.035f, 0.055f, 0f);
            local[9] = new Vector3(0f, 0.015f, 0f);
            local[10] = new Vector3(0f, 0.065f, 0f);
            local[14] = new Vector3(0.025f, 0.060f, 0f);
            local[17] = new Vector3(0.040f, 0.005f, 0f);

            var list = new List<Vector3>(HandGeometry.JointCount);
            for (var i = 0; i < HandGeometry.JointCount; i++)
                list.Add(pivot + rot * local[i]);
            return list;
        }

        static List<Vector2> BuildHand2D(float clockwiseDeg)
        {
            var center = new Vector2(320f, 240f);
            var rad = clockwiseDeg * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);
            Vector2 Rot(Vector2 v) => center + new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);

            var list = new List<Vector2>(HandGeometry.JointCount);
            for (var i = 0; i < HandGeometry.JointCount; i++)
                list.Add(center);
            // Image coordinates have +Y downward, so wrist is positive Y and fingers are negative Y.
            list[0] = Rot(new Vector2(0f, 60f));
            list[5] = Rot(new Vector2(-24f, -5f));
            list[6] = Rot(new Vector2(-24f, -45f));
            list[9] = Rot(new Vector2(0f, -8f));
            list[10] = Rot(new Vector2(0f, -52f));
            list[14] = Rot(new Vector2(20f, -48f));
            list[17] = Rot(new Vector2(32f, -4f));
            return list;
        }

        [Test]
        public void TravelCar_AirplaneToggle_TopBarAvoidance_AndCompactBottomBar()
        {
            Assert.IsNotNull(M3Shapes.TravelCar);
            Assert.Greater(M3Shapes.TravelCar.texture.width, 32);

            var host = new GameObject("UiBatchHost");
            var head = new GameObject("UiBatchHead");
            var rigGo = new GameObject("UiBatchRig");
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var staticFlags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
            var prevInstance = typeof(SettingsSummoner).GetField("s_Instance", staticFlags)?.GetValue(null);
            SettingsSummoner summoner = null;
            ControlCenterWindow cc = null;
            SystemBridge bridge = null;
            RectTransform tallWin = null;
            RectTransform panel = null;
            RectTransform btn = null;
            try
            {
                bridge = host.AddComponent<SystemBridge>();
                typeof(SystemBridge).GetMethod("Awake", flags)?.Invoke(bridge, null);
                var fusion = head.AddComponent<HeadPoseFusion>();
                var rig = rigGo.AddComponent<StereoRig>();
                cc = host.AddComponent<ControlCenterWindow>();
                typeof(ControlCenterWindow).GetField("m_Fusion", flags)?.SetValue(cc, fusion);
                typeof(ControlCenterWindow).GetField("m_Rig", flags)?.SetValue(cc, rig);

                // 1. Travel Mode uses car icon & Airplane Mode uses plane icon in Control Center.
                cc.OpenOrBringToFront();
                Assert.IsNotNull(cc.TravelModeButton);
                Assert.AreSame(M3Shapes.TravelCar, cc.TravelModeButton.IconImage.sprite,
                    "Travel Mode tile must show a car icon.");
                Assert.IsNotNull(cc.AirplaneModeButton);
                Assert.IsTrue(cc.AirplaneModeButton.transform.IsChildOf(cc.Panel));
                Assert.AreSame(M3Shapes.TravelPlane, cc.AirplaneModeButton.IconImage.sprite,
                    "Airplane Mode tile must show an airplane icon.");
                Assert.IsFalse(bridge.AirplaneModeEnabled);
                cc.ToggleAirplaneMode();
                Assert.IsTrue(bridge.AirplaneModeEnabled);
                Assert.IsTrue(cc.AirplaneModeButton.Selected);
                cc.ToggleAirplaneMode();
                Assert.IsFalse(bridge.AirplaneModeEnabled);

                // 2. Top bar raises dynamically when a tall window overlaps its +40 deg band.
                var eyes = head.transform.position;
                var emptyPitch = SettingsSummoner.ComputeLookUpAvoidancePitch(eyes, 0f,
                    SettingsSummoner.k_LookUpBarPitchDeg, SettingsSummoner.k_LookUpBarMaxPitchDeg, 6f, 2f, null);
                Assert.AreEqual(SettingsSummoner.k_LookUpBarPitchDeg, emptyPitch, 1e-3f);

                tallWin = M3.Canvas("TallWin", null, new Vector2(800f, 800f), 1.50f);
                tallWin.position = eyes + new Vector3(0f, 0.72f, 1.50f);
                tallWin.rotation = Quaternion.LookRotation((tallWin.position - eyes).normalized, Vector3.up);
                tallWin.localScale = Vector3.one * 0.002f; // half height = 0.80 m -> top around 45 deg > 40 deg
                var avoidedPitch = SettingsSummoner.ComputeLookUpAvoidancePitch(eyes, 0f,
                    SettingsSummoner.k_LookUpBarPitchDeg, SettingsSummoner.k_LookUpBarMaxPitchDeg, 6f, 2f,
                    new[] { tallWin });
                Assert.Greater(avoidedPitch, SettingsSummoner.k_LookUpBarPitchDeg + 3f,
                    "Top Dynamic Pill must climb above tall overlapping windows.");
                Assert.LessOrEqual(avoidedPitch, SettingsSummoner.k_LookUpBarMaxPitchDeg);

                // 3. Bottom AppLibrary toolbar: clock left, battery right, no Close X, compact translucent rest mode & outside click close.
                panel = M3.Canvas("Gaze Panel", null, new Vector2(560f, 72f), 1.5f, M3Theme.SurfaceContainerHigh);
                var clockRt = M3.Group("Clock", panel, Vector2.zero, new Vector2(68f, 56f));
                var clockTxt = M3.Text("ClockText", clockRt, "12:30", M3Theme.Type.TitleMedium, new Vector2(0f, 9f), new Vector2(68f, 24f));
                var batTxt = M3.Text("BatteryText", clockRt, "85%", M3Theme.Type.LabelLarge, new Vector2(0f, -13f), new Vector2(68f, 18f));
                var appsBtn = M3.IconButton("Apps", panel, "apps", M3Button.Variant.Filled, Vector2.zero, () => { }, 48f);
                var appsBtnRt = (RectTransform)appsBtn.transform;
                M3.Surface("Indicator", appsBtnRt, new Vector2(0f, 10f), new Vector2(46f, 28f), M3Theme.PrimaryContainer, 14f, false);
                M3.Text("Label", appsBtnRt, "App", M3Theme.Type.LabelLarge, new Vector2(0f, -17f), new Vector2(66f, 18f));
                var closeBtn = M3.IconButton("Close", panel, "close", M3Button.Variant.Tonal, new Vector2(0f, -70f), () => { }, 44f);
                closeBtn.name = "Close";
                var toolbar = panel.gameObject.AddComponent<M3Toolbar>();
                toolbar.Initialize(new[] { clockRt, appsBtnRt }, new[] { 0, 1 }, new UnityEngine.UI.Image[2], System.Array.Empty<RectTransform>(), 68f, 8f, 0f, 10f);
                var above = M3.Canvas("App Library", panel, new Vector2(560f, 338f), 1.5f);
                btn = M3.Canvas("Palm Gear", null, new Vector2(48f, 48f), 0.4f);

                summoner = host.AddComponent<SettingsSummoner>();
                typeof(SettingsSummoner).GetField("s_Instance", staticFlags)?.SetValue(null, summoner);
                typeof(SettingsSummoner).GetField("m_Fusion", flags)?.SetValue(summoner, fusion);
                typeof(SettingsSummoner).GetField("m_Panel", flags)?.SetValue(summoner, panel);
                typeof(SettingsSummoner).GetField("m_Above", flags)?.SetValue(summoner, above);
                typeof(SettingsSummoner).GetField("m_Button", flags)?.SetValue(summoner, btn);
                typeof(SettingsSummoner).GetField("m_ToolbarClockText", flags)?.SetValue(summoner, clockTxt);
                typeof(SettingsSummoner).GetField("m_ToolbarBatteryText", flags)?.SetValue(summoner, batTxt);
                typeof(SettingsSummoner).GetMethod("BuildDetachButton", flags)?.Invoke(summoner, null);

                Assert.IsFalse(summoner.CloseButtonObject.activeSelf, "Bottom bar X close button must be hidden.");
                Assert.IsNotNull(summoner.ToolbarBatteryItem, "Battery must move into its own right-side toolbar item.");
                Assert.Greater(summoner.ToolbarBatteryItem.anchoredPosition.x, clockRt.anchoredPosition.x,
                    "Clock must stay on the left while Battery moves to the right.");

                summoner.Open();
                Assert.IsTrue(summoner.IsOpen);
                Assert.IsFalse(summoner.CloseButtonObject.activeSelf);

                // Resting compact translucent mode hides text labels and shrinks height while keeping App Library opaque.
                summoner.RefreshBottomBarVisualsForTesting(0f);
                Assert.AreEqual(SettingsSummoner.k_BottomBarRestHeight, panel.sizeDelta.y, 1e-2f);
                Assert.IsFalse(appsBtnRt.Find("Label").gameObject.activeSelf);
                Assert.AreEqual(SettingsSummoner.k_BottomBarRestOpacity, appsBtnRt.GetComponent<CanvasGroup>().alpha, 1e-3f);
                Assert.IsNull(above.GetComponent<CanvasGroup>(), "App Library above must never be dimmed with the bottom bar.");

                // Expanded mode restores labels & full height.
                summoner.RefreshBottomBarVisualsForTesting(1f);
                Assert.AreEqual(SettingsSummoner.k_BottomBarExpandedHeight, panel.sizeDelta.y, 1e-2f);
                Assert.IsTrue(appsBtnRt.Find("Label").gameObject.activeSelf);
                Assert.AreEqual(SettingsSummoner.k_BottomBarExpandedOpacity, appsBtnRt.GetComponent<CanvasGroup>().alpha, 1e-3f);

                // Clicking outside the grid closes the App Library panel cleanly.
                typeof(SettingsSummoner).GetField("m_OpenedAt", flags)?.SetValue(summoner, Time.unscaledTime - 1.0f);
                GazePointer.InvokeEmptySpaceClick();
                Assert.IsFalse(summoner.IsOpen, "Clicking outside the App Library grid must close it.");
            }
            finally
            {
                summoner?.Close();
                if (cc != null)
                {
                    if (cc.LeftPanel != null) Object.DestroyImmediate(cc.LeftPanel.gameObject);
                    if (cc.Panel != null) Object.DestroyImmediate(cc.Panel.gameObject);
                    if (cc.RightPanel != null) Object.DestroyImmediate(cc.RightPanel.gameObject);
                }
                if (tallWin != null) Object.DestroyImmediate(tallWin.gameObject);
                if (summoner != null)
                {
                    var lookUp = typeof(SettingsSummoner).GetField("m_LookUpBar", flags)?.GetValue(summoner) as RectTransform;
                    if (lookUp != null) Object.DestroyImmediate(lookUp.gameObject);
                    var lookDown = typeof(SettingsSummoner).GetField("m_LookDownButton", flags)?.GetValue(summoner) as RectTransform;
                    if (lookDown != null) Object.DestroyImmediate(lookDown.gameObject);
                }
                if (bridge != null)
                    typeof(SystemBridge).GetMethod("OnDestroy", flags)?.Invoke(bridge, null);
                if (panel != null) Object.DestroyImmediate(panel.gameObject);
                if (btn != null) Object.DestroyImmediate(btn.gameObject);
                typeof(SettingsSummoner).GetField("s_Instance", staticFlags)?.SetValue(null, prevInstance);
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyControlCenterOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void CinemaMode_SuppressesGlassReflection_AndSettingsToggleDisablesAppWindowReflections()
        {
            var head = new GameObject("ReflectionHead");
            var panel = M3.Canvas("ReflectionPanel", null, new Vector2(800f, 500f), 1.50f, M3Theme.SurfaceContainerHigh);
            var screen = M3.RoundedScreen("AppScreen", panel, Vector2.zero, new Vector2(780f, 480f), 42f,
                raycastTarget: true, rimStrength: 0.58f, sheenStrength: 0.18f);
            var prevSetting = SettingsPanelHub.WindowReflectionsEnabled;

            try
            {
                var panelFx = panel.GetComponent<VisionSurfaceEffect>();
                var screenFx = screen.GetComponent<VisionSurfaceEffect>();
                Assert.IsNotNull(panelFx);
                Assert.IsNotNull(screenFx);

                Assert.IsFalse(panelFx.SuppressReflection);
                Assert.IsFalse(screenFx.SuppressReflection);
                Assert.Greater(screenFx.EffectiveSheenStrength, 0.1f);
                Assert.Greater(panelFx.EffectiveSheenStrength, 0.1f);

                // Entering Cinema Mode suppresses fake glass reflection on both curved surfaces.
                CinemaModeController.Enter(panel, head.transform, immediate: true);
                Assert.IsTrue(panelFx.SuppressReflection);
                Assert.IsTrue(screenFx.SuppressReflection);
                Assert.AreEqual(0f, screenFx.EffectiveSheenStrength, 1e-4f);
                Assert.AreEqual(0f, panelFx.EffectiveSheenStrength, 1e-4f);

                using (var vh = new VertexHelper())
                {
                    var v = UIVertex.simpleVert;
                    v.position = new Vector3(-390f, -240f, 0f); vh.AddVert(v);
                    v.position = new Vector3(-390f,  240f, 0f); vh.AddVert(v);
                    v.position = new Vector3( 390f,  240f, 0f); vh.AddVert(v);
                    v.position = new Vector3( 390f, -240f, 0f); vh.AddVert(v);
                    vh.AddTriangle(0, 1, 2);
                    vh.AddTriangle(0, 2, 3);
                    screenFx.ModifyMesh(vh);

                    var outV = default(UIVertex);
                    vh.PopulateUIVertex(ref outV, 0);
                    Assert.AreEqual(0f, outV.uv2.z, 1e-4f, "Cinema mode must zero packed sheenStrength in TEXCOORD2.");
                }

                // Exiting Cinema Mode restores per-surface sheen.
                CinemaModeController.Exit(immediate: true);
                Assert.IsFalse(panelFx.SuppressReflection);
                Assert.IsFalse(screenFx.SuppressReflection);
                Assert.AreEqual(0.18f, screenFx.EffectiveSheenStrength, 1e-4f);

                using (var vh = new VertexHelper())
                {
                    var v = UIVertex.simpleVert;
                    v.position = new Vector3(-390f, -240f, 0f); vh.AddVert(v);
                    v.position = new Vector3(-390f,  240f, 0f); vh.AddVert(v);
                    v.position = new Vector3( 390f,  240f, 0f); vh.AddVert(v);
                    v.position = new Vector3( 390f, -240f, 0f); vh.AddVert(v);
                    vh.AddTriangle(0, 1, 2);
                    vh.AddTriangle(0, 2, 3);
                    screenFx.ModifyMesh(vh);

                    var outV = default(UIVertex);
                    vh.PopulateUIVertex(ref outV, 0);
                    Assert.AreEqual(0.18f, outV.uv2.z, 1e-4f, "Exiting Cinema mode must restore packed sheenStrength.");
                }

                // Global Settings toggle disables reflection across all app windows and persists across cache reset.
                SettingsPanelHub.SetWindowReflectionsEnabled(false);
                SettingsPanelHub.ResetWindowReflectionsCacheForTesting();
                Assert.IsFalse(SettingsPanelHub.WindowReflectionsEnabled);
                Assert.IsFalse(M3Assets.WindowReflectionsEnabled);
                Assert.AreEqual(1f, Shader.GetGlobalFloat(M3Assets.k_GlassReflectionDisabledProperty), 1e-4f);

                SpatialWindowVisuals.UpdateGlassGyroOffset(Quaternion.identity);
                Assert.AreEqual(1f, Shader.GetGlobalFloat(M3Assets.k_GlassReflectionDisabledProperty), 1e-4f);

                SettingsPanelHub.SetWindowReflectionsEnabled(true);
                Assert.IsTrue(M3Assets.WindowReflectionsEnabled);
                Assert.AreEqual(0f, Shader.GetGlobalFloat(M3Assets.k_GlassReflectionDisabledProperty), 1e-4f);
            }
            finally
            {
                CinemaModeController.Exit(immediate: true);
                SettingsPanelHub.SetWindowReflectionsEnabled(prevSetting);
                SpatialFocusBackdrop.ResetAll();
                if (panel != null) Object.DestroyImmediate(panel.gameObject);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void SettingsDemo_IsMultiPageAndOnlyPhoneAppsHaveCinemaButton()
        {
            var host = new GameObject("SettingsMultiPageHost");
            var genericPanel = M3.Canvas("Media Controller Panel", null, new Vector2(460f, 320f), 1.50f, M3Theme.SurfaceContainerHigh);
            var quadPanel = M3.Canvas("Quadri Window", null, new Vector2(600f, 450f), 1.50f, M3Theme.SurfaceContainerHigh);
            var phonePanel = M3.Canvas("Phone App Panel", null, new Vector2(500f, 800f), 1.50f, M3Theme.SurfaceContainerHigh);
            SettingsDemo settings = null;

            try
            {
                // 1. SettingsDemo builds a compact multi-page panel (4 Generali pages, 2 Controller pages).
                settings = host.AddComponent<SettingsDemo>();
                settings.OnDemoEnter(null);

                Assert.IsNotNull(settings.Panel);
                Assert.LessOrEqual(settings.Panel.sizeDelta.y, 720f, "Multi-page Settings must stay compact vertically.");
                Assert.AreEqual(0, settings.SelectedTab);
                Assert.AreEqual(4, settings.CurrentPageCount);
                Assert.AreEqual(0, settings.CurrentPage);
                Assert.IsFalse(settings.PrevPageButton.Interactable);
                Assert.IsTrue(settings.NextPageButton.Interactable);
                StringAssert.Contains("1 / 4", settings.PageLabel.text);

                settings.NextPage();
                Assert.AreEqual(1, settings.CurrentPage);
                Assert.IsTrue(settings.PrevPageButton.Interactable);
                StringAssert.Contains("2 / 4", settings.PageLabel.text);

                settings.NextPage();
                Assert.AreEqual(2, settings.CurrentPage);
                StringAssert.Contains("3 / 4", settings.PageLabel.text);

                settings.NextPage();
                Assert.AreEqual(3, settings.CurrentPage);
                Assert.IsFalse(settings.NextPageButton.Interactable);
                StringAssert.Contains("4 / 4", settings.PageLabel.text);

                settings.PrevPage();
                Assert.AreEqual(2, settings.CurrentPage);

                // Controller tab exposes 2 pages.
                settings.SelectTab(1);
                Assert.AreEqual(1, settings.SelectedTab);
                Assert.AreEqual(2, settings.CurrentPageCount);
                Assert.AreEqual(0, settings.CurrentPage);
                StringAssert.Contains("1 / 2", settings.PageLabel.text);
                settings.NextPage();
                Assert.AreEqual(1, settings.CurrentPage);
                StringAssert.Contains("2 / 2", settings.PageLabel.text);

                // Settings window itself has NO Cinema Mode button.
                var settingsHandle = settings.Panel.GetComponent<FloatingWindowHandle>();
                Assert.IsNotNull(settingsHandle);
                Assert.IsNull(settingsHandle.CinemaButton);
                Assert.IsNull(settingsHandle.TopCinemaPill);

                // 2. Generic windows (Media Player, Quadri, Oggetti, Keyboards, etc.) have NO Cinema Mode button.
                var mediaHandle = FloatingWindowHandle.Configure(genericPanel, () => { });
                var quadHandle = FloatingWindowHandle.Configure(quadPanel, () => { });
                Assert.IsNull(mediaHandle.CinemaButton);
                Assert.IsNull(mediaHandle.TopCinemaPill);
                Assert.IsNull(quadHandle.CinemaButton);
                Assert.IsNull(quadHandle.TopCinemaPill);

                // 3. Phone app windows configured with allowCinemaMode: true DO expose Cinema Mode.
                var phoneHandle = FloatingWindowHandle.Configure(phonePanel, () => { }, allowCinemaMode: true);
                Assert.IsTrue(phoneHandle.AllowCinemaMode);
                Assert.IsNotNull(phoneHandle.CinemaButton);
                Assert.IsNotNull(phoneHandle.TopCinemaPill);
            }
            finally
            {
                if (settings != null && settings.Panel != null)
                    Object.DestroyImmediate(settings.Panel.gameObject);
                if (genericPanel != null) Object.DestroyImmediate(genericPanel.gameObject);
                if (quadPanel != null) Object.DestroyImmediate(quadPanel.gameObject);
                if (phonePanel != null) Object.DestroyImmediate(phonePanel.gameObject);
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CoolingMode_IntegratesTravelModeStabilizationAndPreventsSixDofDrift()
        {
            var prevTravel = SettingsPanelHub.TravelMode;
            var prevCooling = SettingsPanelHub.CoolingMode;
            var head = new GameObject("CoolingStabilizeHead");
            var host = new GameObject("CoolingStabilizeHost");
            var camGo = new GameObject("Cam");
            var screenGo = new GameObject("Screen");
            EnvironmentManager envMgr = null;

            try
            {
                SettingsPanelHub.SetTravelMode(false);
                SettingsPanelHub.SetCoolingMode(false);
                camGo.AddComponent<Camera>();
                screenGo.AddComponent<MeshRenderer>();

                head.transform.localPosition = new Vector3(0.45f, 1.62f, -0.25f);
                var fusion = head.AddComponent<HeadPoseFusion>();
                fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);
                Assert.IsFalse(fusion.IsThreeDofLocked);

                envMgr = head.AddComponent<EnvironmentManager>();
                envMgr.EnsureInitialized();
                var cooling = head.AddComponent<ThermalCoolingController>();
                SettingsPanelHub.CoolingModeChanged += cooling.OnCoolingModeChanged;
                try
                {
                    // 1. Activating Cooling Mode integrates Travel-style 3DoF lock AND preserves exact head position (zero jump).
                    SettingsPanelHub.SetCoolingMode(true);
                    Assert.IsTrue(SettingsPanelHub.CoolingMode);
                    Assert.IsTrue(fusion.IsThreeDofLocked);
                    Assert.AreEqual(HeadPoseFusion.Mode.ThreeDof, fusion.CurrentMode);
                    Assert.Less(Vector3.Distance(head.transform.localPosition, new Vector3(0.45f, 1.62f, -0.25f)), 1e-4f,
                        "Cooling Mode must preserve current head position like Travel Mode so windows never jump.");

                    // 2. Attempting to switch back to 6DoF (e.g. when opening/focusing another app) is blocked while Cooling is active.
                    fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                    Assert.AreEqual(HeadPoseFusion.Mode.ThreeDof, fusion.CurrentMode,
                        "Cooling Mode must block 6DoF drift just like Travel Mode.");
                    Assert.Less(Vector3.Distance(head.transform.localPosition, new Vector3(0.45f, 1.62f, -0.25f)), 1e-4f);

                    // 3. Disabling Cooling Mode without Travel Mode restores 6DoF cleanly.
                    SettingsPanelHub.SetCoolingMode(false);
                    Assert.IsFalse(fusion.IsThreeDofLocked);
                    Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);

                    // 4. Enabling both Travel Mode & Cooling Mode and turning off Cooling keeps 3DoF locked until Travel is off.
                    SettingsPanelHub.SetTravelMode(true);
                    fusion.ApplyThreeDofLock(true);
                    SettingsPanelHub.SetCoolingMode(true);
                    SettingsPanelHub.SetCoolingMode(false);
                    Assert.IsTrue(fusion.IsThreeDofLocked);
                    Assert.AreEqual(HeadPoseFusion.Mode.ThreeDof, fusion.CurrentMode);

                    SettingsPanelHub.SetTravelMode(false);
                    fusion.ApplyThreeDofLock(false);
                    Assert.IsFalse(fusion.IsThreeDofLocked);
                    Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);
                }
                finally
                {
                    SettingsPanelHub.CoolingModeChanged -= cooling.OnCoolingModeChanged;
                }
            }
            finally
            {
                SettingsPanelHub.SetCoolingMode(false);
                SettingsPanelHub.SetTravelMode(prevTravel);
                if (prevCooling)
                    SettingsPanelHub.SetCoolingMode(true);
                EnvironmentManager.ExitEnvironmentGlobal();
                if (envMgr != null && envMgr.DomeObject != null)
                    Object.DestroyImmediate(envMgr.DomeObject);
                if (ThermalCoolingController.Instance != null && ThermalCoolingController.Instance.gameObject != head)
                    Object.DestroyImmediate(ThermalCoolingController.Instance.gameObject);
                SpatialFocusBackdrop.ResetAll();
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(screenGo);
            }
        }

        [Test]
        public void TravelMode_KeepsCameraPassthroughAliveInMainCameraModeAndExitEnvironmentRestoresCamera()
        {
            Assert.IsTrue(PassthroughController.ShouldUseCamera2Passthrough(useUltrawide: false, travelMode: true));
            Assert.IsFalse(PassthroughController.ShouldUseCamera2Passthrough(useUltrawide: false, travelMode: false));
            Assert.IsTrue(PassthroughController.ShouldUseCamera2Passthrough(useUltrawide: true, travelMode: false));

            const string k_UwPref = "CardboardXR.UltrawideV2";
            var hadUwPref = PlayerPrefs.HasKey(k_UwPref);
            var prevUwPref = PlayerPrefs.GetInt(k_UwPref, 1);
            var prevTravel = SettingsPanelHub.TravelMode;
            var prevCooling = SettingsPanelHub.CoolingMode;
            var prevVideoCall = SettingsPanelHub.VideoCallCameraActive;
            var prevHidden = VirtualEnvironment.IsHidden;

            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var head = new GameObject("TravelCameraHead");
            var host = new GameObject("TravelCameraHost");
            var camGo = new GameObject("ArCam");
            var screenGo = new GameObject("PassthroughScreen");
            var roomGo = new GameObject("LobbyRoom");
            EnvironmentManager envMgr = null;
            PassthroughController pt = null;

            VirtualEnvironment roomEnv = null;

            try
            {
                SettingsPanelHub.SetTravelMode(false);
                SettingsPanelHub.SetCoolingMode(false);
                SettingsPanelHub.SetVideoCallCameraActive(false);
                PlayerPrefs.SetInt(k_UwPref, 0);

                roomEnv = roomGo.AddComponent<VirtualEnvironment>();
                typeof(VirtualEnvironment).GetMethod("Awake", flags)?.Invoke(roomEnv, null);
                camGo.AddComponent<Camera>();
                var screenRenderer = screenGo.AddComponent<MeshRenderer>();

                var fusion = head.AddComponent<HeadPoseFusion>();
                typeof(HeadPoseFusion).GetMethod("OnEnable", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)?.Invoke(fusion, null);
                fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);

                pt = host.AddComponent<PassthroughController>();
                typeof(PassthroughController).GetField("m_Fusion", flags)?.SetValue(pt, fusion);
                typeof(PassthroughController).GetField("m_ArCamera", flags)?.SetValue(pt, camGo.GetComponent<Camera>());
                typeof(PassthroughController).GetField("m_Screen", flags)?.SetValue(pt, screenRenderer);
                typeof(PassthroughController).GetField("m_UseUltrawide", flags)?.SetValue(pt, false);
                pt.enabled = false;
                pt.enabled = true;
                typeof(PassthroughController).GetMethod("OnEnable", flags)?.Invoke(pt, null);

                envMgr = host.AddComponent<EnvironmentManager>();
                typeof(EnvironmentManager).GetField("m_Fusion", flags)?.SetValue(envMgr, fusion);
                typeof(EnvironmentManager).GetField("m_Passthrough", flags)?.SetValue(envMgr, pt);
                envMgr.EnsureInitialized();

                // 1. Start in Main 6DoF camera passthrough: room is hidden and passthrough is ON.
                pt.Choose(true);
                Assert.IsTrue(pt.IsOn);
                Assert.IsTrue(VirtualEnvironment.IsHidden);
                Assert.IsFalse(roomGo.activeSelf);

                // 2. Enable Travel Mode -> switches to 3DoF, keeps passthrough ON via Camera2 (never drops into square room).
                SettingsPanelHub.SetTravelMode(true);
                typeof(PassthroughController).GetMethod("LateUpdate", flags)?.Invoke(pt, null);
                Assert.AreEqual(HeadPoseFusion.Mode.ThreeDof, fusion.CurrentMode);
                Assert.IsTrue(pt.IsOn, "Travel Mode must keep camera passthrough enabled instead of turning it off.");
                Assert.IsTrue(PassthroughController.IsUltrawideActive, "Travel Mode in Main camera mode must hand off to Camera2 feed.");
                Assert.IsTrue(VirtualEnvironment.IsHidden, "Virtual square room must remain hidden during Travel Mode passthrough.");
                Assert.IsFalse(roomGo.activeSelf);

                // 3. Entering an environment and then clicking Exit Environment during Travel Mode restores passthrough.
                pt.Choose(false);
                envMgr.SetIsolated(true, force: true);
                Assert.IsTrue(EnvironmentManager.IsIsolated);
                Assert.IsFalse(pt.IsOn);

                envMgr.ExitEnvironment();
                Assert.IsFalse(EnvironmentManager.IsIsolated);
                Assert.IsTrue(pt.IsOn, "Exiting environment during Travel Mode must restore camera passthrough.");
                Assert.IsTrue(PassthroughController.IsUltrawideActive);
                Assert.IsTrue(VirtualEnvironment.IsHidden);
                Assert.IsFalse(roomGo.activeSelf);

                // 4. Disabling Travel Mode cleanly releases Camera2 and restores 6DoF while keeping passthrough ON.
                SettingsPanelHub.SetTravelMode(false);
                typeof(PassthroughController).GetMethod("LateUpdate", flags)?.Invoke(pt, null);
                Assert.AreEqual(HeadPoseFusion.Mode.SixDof, fusion.CurrentMode);
                Assert.IsTrue(pt.IsOn);
                Assert.IsFalse(PassthroughController.IsUltrawideActive);
            }
            finally
            {
                if (pt != null)
                {
                    pt.Choose(false);
                    typeof(PassthroughController).GetMethod("OnDisable", flags)?.Invoke(pt, null);
                }
                SettingsPanelHub.SetTravelMode(prevTravel);
                SettingsPanelHub.SetCoolingMode(prevCooling);
                SettingsPanelHub.SetVideoCallCameraActive(prevVideoCall);
                if (hadUwPref)
                    PlayerPrefs.SetInt(k_UwPref, prevUwPref);
                else
                    PlayerPrefs.DeleteKey(k_UwPref);
                VirtualEnvironment.SetAllHidden(prevHidden);
                if (envMgr != null)
                {
                    envMgr.SetIsolated(false, force: true);
                    if (envMgr.DomeObject != null)
                        Object.DestroyImmediate(envMgr.DomeObject);
                }
                if (roomEnv != null)
                    typeof(VirtualEnvironment).GetMethod("OnDestroy", flags)?.Invoke(roomEnv, null);
                if (head != null && head.TryGetComponent<HeadPoseFusion>(out var fusionCleanup))
                    typeof(HeadPoseFusion).GetMethod("OnDisable", flags)?.Invoke(fusionCleanup, null);
                Object.DestroyImmediate(roomGo);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(screenGo);
            }
        }

        [Test]
        public void NotificationCenter_ClosesOnEmptySpaceClickAndWideDeadzoneDoesNotChaseGaze()
        {
            Assert.GreaterOrEqual(NotificationCenterWindow.k_FollowDeadZoneDeg, 65f);

            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var host = new GameObject("NotifOutsideClickHost");
            var rigGo = new GameObject("StereoRigHost");
            var head = new GameObject("Head");
            GameObject invisibleHitboxCanvas = null;

            try
            {
                head.transform.position = new Vector3(0f, 1.6f, 0f);
                head.transform.rotation = Quaternion.identity;
                var fusion = head.AddComponent<HeadPoseFusion>();
                var gaze = head.AddComponent<GazePointer>();
                var rig = rigGo.AddComponent<StereoRig>();
                var notif = host.AddComponent<NotificationCenterWindow>();

                typeof(NotificationCenterWindow).GetField("m_Fusion", flags)?.SetValue(notif, fusion);
                typeof(NotificationCenterWindow).GetField("m_Rig", flags)?.SetValue(notif, rig);

                // 1. Open and click directly on empty space via InvokeEmptySpaceClick -> closes cleanly.
                notif.OpenOrBringToFront();
                Assert.IsTrue(notif.IsShown);
                typeof(NotificationCenterWindow).GetField("m_OpenedAt", flags)?.SetValue(notif, Time.unscaledTime - 1f);
                GazePointer.InvokeEmptySpaceClick();
                Assert.IsFalse(notif.IsShown);
                Assert.IsFalse(SettingsPanelHub.IsNotificationCenterOpen);
                Assert.IsFalse(GazePointer.OverlayCanvasesOnly);
                Assert.AreEqual(~0, GazeCanvas.AllowedLayerMask);

                // 2. Clicking on the visible Notification Center card itself does NOT close it.
                notif.OpenOrBringToFront();
                typeof(NotificationCenterWindow).GetField("m_OpenedAt", flags)?.SetValue(notif, Time.unscaledTime - 1f);
                gaze.UpdateGaze();
                Assert.IsNotNull(gaze.Target);
                Assert.IsTrue(gaze.Target.transform.IsChildOf(notif.Panel));
                gaze.TriggerDown();
                gaze.TriggerUp();
                Assert.IsTrue(notif.IsShown, "Clicking on Notification Center's own panel must keep it open.");

                // 3. Looking aside into empty space (within wide 66.5 deg deadzone) + clicking closes it.
                head.transform.rotation = Quaternion.Euler(0f, 48f, 0f);
                typeof(NotificationCenterWindow).GetMethod("LateUpdate", flags)?.Invoke(notif, null);
                gaze.UpdateGaze();
                Assert.IsNull(gaze.Target, "Looking 48 deg aside must aim at empty space instead of Notification Center chasing the gaze.");
                gaze.TriggerDown();
                gaze.TriggerUp();
                Assert.IsFalse(notif.IsShown, "Clicking empty space beside Notification Center must close it.");

                // 4. Clicking an invisible Color.clear non-interactive hitbox (like Dynamic Pill margin) also closes it.
                notif.OpenOrBringToFront();
                typeof(NotificationCenterWindow).GetField("m_OpenedAt", flags)?.SetValue(notif, Time.unscaledTime - 1f);
                head.transform.rotation = Quaternion.Euler(-25f, 40f, 0f);
                var hitPanel = M3.Canvas("ClearMarginHitbox", null, new Vector2(400f, 400f), 1.25f);
                invisibleHitboxCanvas = hitPanel.gameObject;
                invisibleHitboxCanvas.layer = StereoRig.FocusOverlayLayer;
                invisibleHitboxCanvas.AddComponent<GazeCanvas>();
                var clearImg = M3.Surface("Hover Hitbox", hitPanel, Vector2.zero, new Vector2(400f, 400f),
                    Color.clear, M3Theme.k_ShapeFull, raycastTarget: true, style: VisionSurfaceStyle.Pure);
                hitPanel.position = head.transform.position + head.transform.forward * 1.25f;
                hitPanel.rotation = Quaternion.LookRotation(head.transform.forward, Vector3.up);

                gaze.UpdateGaze();
                Assert.AreSame(clearImg.gameObject, gaze.Target);
                gaze.TriggerDown();
                gaze.TriggerUp();
                Assert.IsFalse(notif.IsShown, "Clicking an invisible non-interactive hitbox must close Notification Center.");
            }
            finally
            {
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyNotificationCenterOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                if (invisibleHitboxCanvas != null) Object.DestroyImmediate(invisibleHitboxCanvas);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(rigGo);
                Object.DestroyImmediate(head);
            }
        }

        [Test]
        public void CinemaMode_StaysStillAcrossFullCurvedScreenEdgesAndFollowsOnlyAfterExitingScreen()
        {
            CinemaModeController.Exit(immediate: true);
            WatchGrabController.Release();
            var headGo = new GameObject("CinemaEdgeHead");
            var gaze = headGo.AddComponent<GazePointer>();
            var primary = M3.Canvas("CurvedEdgeWin", null, new Vector2(960f, 540f), 1.65f, M3Theme.SurfaceContainer);
            primary.gameObject.AddComponent<GazeCanvas>();
            try
            {
                headGo.transform.position = new Vector3(0f, 1.6f, 0f);
                headGo.transform.rotation = Quaternion.identity;
                primary.position = new Vector3(0f, 1.6f, 1.65f);
                primary.rotation = M3Theme.FacingRotation(primary.position, headGo.transform.position);
                FloatingWindowHandle.Configure(primary, () => { });

                CinemaModeController.Enter(primary, headGo.transform, immediate: true);
                CinemaModeController.ComputeScreenFollowDeadzone(primary, CinemaModeController.k_CinemaDistanceMeters,
                    out var dzYaw, out var dzPitch);
                Assert.GreaterOrEqual(dzYaw, 29f, "Horizontal follow deadzone must clear the full curved screen width.");
                Assert.GreaterOrEqual(dzPitch, 17f, "Vertical follow deadzone must clear the full curved screen height.");

                var initialPos = primary.position;

                // 1. Looking near the right edge (26 deg) and top edge (14 deg) stays inside the screen -> zero follow movement.
                headGo.transform.rotation = Quaternion.Euler(0f, 26f, 0f);
                for (var i = 0; i < 10; i++)
                    CinemaModeController.Tick(0.10f, gaze);
                Assert.Less(Vector3.Distance(initialPos, primary.position), 1e-4f,
                    "Curved screen must NOT move while looking at its horizontal edge.");

                headGo.transform.rotation = Quaternion.Euler(-14f, 0f, 0f);
                for (var i = 0; i < 10; i++)
                    CinemaModeController.Tick(0.10f, gaze);
                Assert.Less(Vector3.Distance(initialPos, primary.position), 1e-4f,
                    "Curved screen must NOT move while looking at its top edge.");

                // 2. Even past nominal angular bounds, if the gaze/cursor target is still on the screen/chrome, do not follow.
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                var childHit = new GameObject("EdgeChromeHit");
                childHit.transform.SetParent(primary, false);
                typeof(GazePointer).GetField("m_Target", flags)?.SetValue(gaze, childHit);
                headGo.transform.rotation = Quaternion.Euler(0f, dzYaw + 5f, 0f);
                CinemaModeController.Tick(0.10f, gaze);
                Assert.Less(Vector3.Distance(initialPos, primary.position), 1e-4f,
                    "Curved screen must stay stationary while cursor targets any child of the screen.");
                typeof(GazePointer).GetField("m_Target", flags)?.SetValue(gaze, null);

                // 3. Exiting the screen completely (38 deg right, gaze.Target == null) starts following smoothly.
                headGo.transform.rotation = Quaternion.Euler(0f, 38f, 0f);
                for (var i = 0; i < 15; i++)
                    CinemaModeController.Tick(0.10f, gaze);
                var toScreen = (primary.position - headGo.transform.position).normalized;
                Assert.Less(Vector3.Angle(headGo.transform.forward, toScreen), 16f,
                    "Curved screen must follow once the gaze exits the screen.");
            }
            finally
            {
                WatchGrabController.Release();
                CinemaModeController.Exit(immediate: true);
                SpatialFocusBackdrop.ResetAll();
                SettingsPanelHub.NotifyCinemaMode(false);
                Object.DestroyImmediate(primary.gameObject);
                Object.DestroyImmediate(headGo);
            }
        }

        [Test]
        public void CoolingMode_NeverFlashesLobbyRoomOnEnterOrExit()
        {
            var prevCooling = SettingsPanelHub.CoolingMode;
            var prevHidden = VirtualEnvironment.IsHidden;
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;

            var head = new GameObject("CoolingNoFlashHead");
            var host = new GameObject("CoolingNoFlashHost");
            var camGo = new GameObject("ArCam");
            var screenGo = new GameObject("Screen");
            var roomGo = new GameObject("LobbySquareRoom");
            EnvironmentManager envMgr = null;
            PassthroughController pt = null;
            VirtualEnvironment roomEnv = null;

            try
            {
                SettingsPanelHub.SetCoolingMode(false);
                roomEnv = roomGo.AddComponent<VirtualEnvironment>();
                typeof(VirtualEnvironment).GetMethod("Awake", flags)?.Invoke(roomEnv, null);
                camGo.AddComponent<Camera>();
                var screenRenderer = screenGo.AddComponent<MeshRenderer>();

                var fusion = head.AddComponent<HeadPoseFusion>();
                fusion.SetMode(HeadPoseFusion.Mode.SixDof);

                pt = host.AddComponent<PassthroughController>();
                typeof(PassthroughController).GetField("m_Fusion", flags)?.SetValue(pt, fusion);
                typeof(PassthroughController).GetField("m_ArCamera", flags)?.SetValue(pt, camGo.GetComponent<Camera>());
                typeof(PassthroughController).GetField("m_Screen", flags)?.SetValue(pt, screenRenderer);
                pt.enabled = false;
                pt.enabled = true;
                typeof(PassthroughController).GetMethod("OnEnable", flags)?.Invoke(pt, null);
                pt.Choose(true);
                Assert.IsTrue(pt.IsOn);
                Assert.IsTrue(VirtualEnvironment.IsHidden);
                Assert.IsFalse(roomGo.activeSelf);

                envMgr = host.AddComponent<EnvironmentManager>();
                typeof(EnvironmentManager).GetField("m_Fusion", flags)?.SetValue(envMgr, fusion);
                typeof(EnvironmentManager).GetField("m_Passthrough", flags)?.SetValue(envMgr, pt);
                envMgr.EnsureInitialized();

                var cooling = host.AddComponent<ThermalCoolingController>();
                typeof(ThermalCoolingController).GetField("m_Fusion", flags)?.SetValue(cooling, fusion);
                typeof(ThermalCoolingController).GetField("m_Passthrough", flags)?.SetValue(cooling, pt);
                typeof(ThermalCoolingController).GetMethod("OnEnable", flags)?.Invoke(cooling, null);

                // Track whether VirtualEnvironment is EVER unhidden during cooling activation or exit.
                SettingsPanelHub.SetCoolingMode(true);
                Assert.IsTrue(EnvironmentManager.IsIsolated);
                Assert.AreEqual(1f, envMgr.Immersion, 1e-4f, "Cooling Mode must snap immediately to dark cinema without fade delay.");
                Assert.IsFalse(pt.IsOn);
                Assert.IsTrue(VirtualEnvironment.IsHidden, "Lobby square room must remain hidden when Cooling Mode turns off passthrough.");
                Assert.IsFalse(roomGo.activeSelf);

                SettingsPanelHub.SetCoolingMode(false);
                Assert.IsTrue(pt.IsOn, "Exiting Cooling Mode must restore passthrough.");
                Assert.IsFalse(EnvironmentManager.IsIsolated);
                Assert.IsTrue(VirtualEnvironment.IsHidden, "Lobby square room must remain hidden when exiting Cooling Mode.");
                Assert.IsFalse(roomGo.activeSelf);
            }
            finally
            {
                SettingsPanelHub.SetCoolingMode(false);
                if (prevCooling)
                    SettingsPanelHub.SetCoolingMode(true);
                if (pt != null)
                {
                    pt.Choose(false);
                    typeof(PassthroughController).GetMethod("OnDisable", flags)?.Invoke(pt, null);
                }
                if (ThermalCoolingController.Instance != null)
                    typeof(ThermalCoolingController).GetMethod("OnDisable", flags)?.Invoke(ThermalCoolingController.Instance, null);
                VirtualEnvironment.SetAllHidden(prevHidden);
                if (envMgr != null)
                {
                    envMgr.SetIsolated(false, force: true);
                    if (envMgr.DomeObject != null)
                        Object.DestroyImmediate(envMgr.DomeObject);
                }
                if (ThermalCoolingController.Instance != null && ThermalCoolingController.Instance.gameObject != host)
                    Object.DestroyImmediate(ThermalCoolingController.Instance.gameObject);
                SpatialFocusBackdrop.ResetAll();
                if (roomEnv != null)
                    typeof(VirtualEnvironment).GetMethod("OnDestroy", flags)?.Invoke(roomEnv, null);
                if (head != null && head.TryGetComponent<HeadPoseFusion>(out var fusionCleanup))
                    typeof(HeadPoseFusion).GetMethod("OnDisable", flags)?.Invoke(fusionCleanup, null);
                Object.DestroyImmediate(roomGo);
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(screenGo);
            }
        }

        [Test]
        public void Preferences_RenamedWithTuneIconAndControlCenterQuickToggle()
        {
            Assert.IsNotEmpty(M3Icons.Glyph("tune"));
            Assert.AreNotEqual(M3Icons.Glyph("settings"), M3Icons.Glyph("tune"),
                "Preferenze must use a distinct icon from Impostazioni Telefono.");

#if UNITY_EDITOR
            var catalog = UnityEditor.AssetDatabase.LoadAssetAtPath<DemoCatalog>("Assets/_Project/Demos/DemoCatalog.asset");
            if (catalog != null)
            {
                var idx = catalog.IndexOf("settings");
                Assert.GreaterOrEqual(idx, 0);
                Assert.IsTrue(catalog.TryGet(idx, out var settingsEntry));
                Assert.AreEqual("Preferenze", settingsEntry.Title);
                Assert.AreEqual("tune", settingsEntry.Icon);
            }
#endif

            var host = new GameObject("CcPreferencesHost");
            var head = new GameObject("Head");
            var rigGo = new GameObject("Rig");
            try
            {
                var fusion = head.AddComponent<HeadPoseFusion>();
                var rig = rigGo.AddComponent<StereoRig>();
                var cc = host.AddComponent<ControlCenterWindow>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(ControlCenterWindow).GetField("m_Fusion", flags)?.SetValue(cc, fusion);
                typeof(ControlCenterWindow).GetField("m_Rig", flags)?.SetValue(cc, rig);

                cc.OpenOrBringToFront();
                Assert.IsNotNull(cc.PreferencesButton, "Control Center must include a quick button for Preferenze.");
                Assert.IsTrue(cc.PreferencesButton.transform.IsChildOf(cc.Panel));
                Assert.AreEqual(M3Icons.Glyph("tune"), cc.PreferencesButton.IconGraphic.text);
                var caption = cc.PreferencesButton.transform.parent.Find("Caption")?.GetComponent<TMPro.TMP_Text>();
                Assert.AreEqual(AppLocalization.Translate("Preferenze"), caption?.text);
                Assert.AreEqual("OnPreferencesClicked", cc.PreferencesButton.Button.onClick.GetPersistentMethodName(0));

                Assert.IsNotNull(cc.PhoneSettingsButton);
                Assert.AreEqual(M3Icons.Glyph("settings"), cc.PhoneSettingsButton.IconGraphic.text);

                cc.OpenPreferences();
                Assert.IsFalse(cc.IsShown, "Clicking Preferenze in Control Center must close Control Center.");
            }
            finally
            {
                var ccComp = host.GetComponent<ControlCenterWindow>();
                if (ccComp != null)
                {
                    if (ccComp.LeftPanel != null) Object.DestroyImmediate(ccComp.LeftPanel.gameObject);
                    if (ccComp.Panel != null) Object.DestroyImmediate(ccComp.Panel.gameObject);
                    if (ccComp.RightPanel != null) Object.DestroyImmediate(ccComp.RightPanel.gameObject);
                }
                SpatialFocusBackdrop.ResetAll();
                GazePointer.OverlayCanvasesOnly = false;
                GazeCanvas.AllowedLayerMask = ~0;
                SettingsPanelHub.NotifyControlCenterOpen(false);
                SettingsPanelHub.HasFocusOverlayYaw = false;
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(head);
                Object.DestroyImmediate(rigGo);
            }
        }

        [Test]
        public void SpatialFolderStore_PersistsAppsAndEnvironmentsSeparatelyAndPreventsDuplicates()
        {
            var prevAppFolders = PlayerPrefs.GetString(SpatialFolderStore.AppFoldersPrefsKey, "");
            var prevEnvFolders = PlayerPrefs.GetString(SpatialFolderStore.EnvFoldersPrefsKey, "");
            var prevLang = PlayerPrefs.GetString(AppLocalization.LanguagePrefsKey, "");

            try
            {
                PlayerPrefs.DeleteKey(SpatialFolderStore.AppFoldersPrefsKey);
                PlayerPrefs.DeleteKey(SpatialFolderStore.EnvFoldersPrefsKey);
                PlayerPrefs.DeleteKey(AppLocalization.LanguagePrefsKey);
                SpatialFolderStore.ReloadForTests();
                AppLocalization.ReloadForTests();

                var appF1 = SpatialFolderStore.CreateFolder(SpatialFolderScope.Apps, "Giochi", new[] { "quadri", "paint" });
                var appF2 = SpatialFolderStore.CreateFolder(SpatialFolderScope.Apps, "", new[] { "paint", "media" });
                var envF1 = SpatialFolderStore.CreateFolder(SpatialFolderScope.Environments, "Natura", new[] { "alps_field", "rainforest_trail" });

                Assert.IsNotNull(appF1);
                Assert.IsNotNull(appF2);
                Assert.IsNotNull(envF1);
                Assert.AreEqual("Folder 1", appF2.Name);

                // Moving "paint" into appF2 must remove it from appF1 cleanly without cross-contaminating Environments.
                Assert.IsFalse(appF1.ItemIds.Contains("paint"));
                Assert.IsTrue(appF1.ItemIds.Contains("quadri"));
                Assert.IsTrue(appF2.ItemIds.Contains("paint"));
                Assert.IsTrue(appF2.ItemIds.Contains("media"));
                Assert.IsFalse(SpatialFolderStore.IsItemInAnyFolder(SpatialFolderScope.Environments, "paint"));
                Assert.IsTrue(SpatialFolderStore.IsItemInAnyFolder(SpatialFolderScope.Environments, "alps_field"));

                Assert.IsTrue(SpatialFolderStore.RenameFolder(SpatialFolderScope.Apps, appF2.Id, "Multimedia"));

                // Verify persistence round-trip via ReloadForTests().
                SpatialFolderStore.ReloadForTests();
                var reloadedApps = SpatialFolderStore.GetFolders(SpatialFolderScope.Apps);
                var reloadedEnvs = SpatialFolderStore.GetFolders(SpatialFolderScope.Environments);
                Assert.AreEqual(2, reloadedApps.Count);
                Assert.AreEqual("Giochi", reloadedApps[0].Name);
                Assert.AreEqual("Multimedia", reloadedApps[1].Name);
                Assert.AreEqual(1, reloadedApps[0].ItemIds.Count);
                Assert.AreEqual(2, reloadedApps[1].ItemIds.Count);
                Assert.AreEqual(1, reloadedEnvs.Count);
                Assert.AreEqual("Natura", reloadedEnvs[0].Name);

                Assert.IsTrue(SpatialFolderStore.DeleteFolder(SpatialFolderScope.Apps, appF1.Id));
                Assert.IsNull(SpatialFolderStore.GetFolder(SpatialFolderScope.Apps, appF1.Id));
                Assert.IsFalse(SpatialFolderStore.IsItemInAnyFolder(SpatialFolderScope.Apps, "quadri"));
            }
            finally
            {
                PlayerPrefs.SetString(SpatialFolderStore.AppFoldersPrefsKey, prevAppFolders);
                PlayerPrefs.SetString(SpatialFolderStore.EnvFoldersPrefsKey, prevEnvFolders);
                PlayerPrefs.SetString(AppLocalization.LanguagePrefsKey, prevLang);
                PlayerPrefs.Save();
                SpatialFolderStore.ReloadForTests();
                AppLocalization.ReloadForTests();
            }
        }

        [Test]
        public void AppLibrary_AppFoldersHideMemberAppsFromRootAndOpenStrictlyOn454Grid()
        {
            const string orderKey = "CardboardXR.AppLibraryOrder";
            const string starredKey = "CardboardXR.StarredPhoneApps";
            var prevOrder = PlayerPrefs.GetString(orderKey, "");
            var prevStarred = PlayerPrefs.GetString(starredKey, "");
            var prevAppFolders = PlayerPrefs.GetString(SpatialFolderStore.AppFoldersPrefsKey, "");

            var demoEntries = new List<DemoCatalog.Entry>
            {
                new DemoCatalog.Entry { Id = "quadri", Title = "Quadri", Icon = "image" },
                new DemoCatalog.Entry { Id = "outside", Title = "Fuori Cartella", Icon = "apps" },
            };
            for (var i = 1; i <= 11; i++)
                demoEntries.Add(new DemoCatalog.Entry { Id = $"fapp{i}", Title = $"FApp{i}", Icon = "apps" });

            var catalog = CreateCatalog(demoEntries.ToArray());
            var demosGo = new GameObject("DemosAppFolderTest");
            var root = M3.Surface("App Library", null, Vector2.zero, new Vector2(560f, 360f), Color.clear,
                M3Theme.k_ShapePanel, raycastTarget: true);
            var grid = M3.Group("Grid", root.rectTransform, Vector2.zero, new Vector2(560f, 360f));
            var tagline = M3.Text("Tagline", root.rectTransform, "", M3Theme.Type.BodyMedium, Vector2.zero, new Vector2(500f, 28f), Color.white);

            try
            {
                PlayerPrefs.DeleteKey(orderKey);
                PlayerPrefs.DeleteKey(SpatialFolderStore.AppFoldersPrefsKey);
                SpatialFolderStore.ReloadForTests();

                var memberIds = new List<string> { "quadri" };
                for (var i = 1; i <= 11; i++)
                    memberIds.Add($"fapp{i}");
                // 12 apps inside the folder + 1 "Aggiungi" tile = 13 slots -> exact 4-5-4 honeycomb!
                var folder = SpatialFolderStore.CreateFolder(SpatialFolderScope.Apps, "Creativa", memberIds);

                var demos = demosGo.AddComponent<DemoManager>();
                typeof(DemoManager).GetField("m_Catalog", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(demos, catalog);

                var lib = demosGo.AddComponent<AppLibrary>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(AppLibrary).GetField("m_Demos", flags)?.SetValue(lib, demos);
                typeof(AppLibrary).GetField("m_Root", flags)?.SetValue(lib, root.rectTransform);
                typeof(AppLibrary).GetField("m_Grid", flags)?.SetValue(lib, grid);
                typeof(AppLibrary).GetField("m_Tagline", flags)?.SetValue(lib, tagline);

                lib.Build();

                // Root grid shows the folder with 2x2 preview, hides folder members, and still shows non-member apps.
                Assert.IsNotNull(grid.Find("Folder Creativa"), "Folder tile must appear on root Apps grid.");
                Assert.IsNotNull(grid.Find("Folder Creativa/Folder Backing/FolderPreview"), "Folder tile must build 2x2 preview container.");
                Assert.IsNotNull(grid.Find("App Fuori Cartella"), "Apps outside folders must remain on root Apps grid.");
                Assert.IsNull(grid.Find("App Quadri"), "Apps grouped inside a folder must be hidden from root grid.");
                Assert.IsNull(grid.Find("App FApp1"), "Apps grouped inside a folder must be hidden from root grid.");

                // Opening the folder renders ONLY its contents on a 4-5-4 honeycomb grid and hides all other apps.
                lib.OpenAppFolder(folder.Id);
                Assert.IsTrue(lib.IsAppFolderOpen);
                Assert.IsNull(grid.Find("App Fuori Cartella"), "Non-folder apps must disappear completely when a folder is opened.");
                Assert.IsNull(grid.Find("Folder Creativa"), "Folder tile itself must not appear inside the opened folder.");
                Assert.IsNotNull(grid.Find("App Quadri"));
                Assert.IsNotNull(grid.Find("App Aggiungi"));
                Assert.AreEqual(13, grid.childCount);

                var rowsByY = new Dictionary<int, int>();
                for (var i = 0; i < grid.childCount; i++)
                {
                    var yKey = Mathf.RoundToInt(((RectTransform)grid.GetChild(i)).anchoredPosition.y);
                    rowsByY[yKey] = rowsByY.TryGetValue(yKey, out var cur) ? cur + 1 : 1;
                }
                Assert.AreEqual(3, rowsByY.Count, "13-item opened folder must lay out cleanly into 3 honeycomb rows.");
                var counts = new List<int>(rowsByY.Values);
                counts.Sort();
                CollectionAssert.AreEqual(new[] { 4, 4, 5 }, counts, "Opened app folder must follow the 4-5-4 formation.");

                // Closing returns to root grid; deleting dissolves folder cleanly.
                lib.CloseAppFolder();
                Assert.IsFalse(lib.IsAppFolderOpen);
                Assert.IsNotNull(grid.Find("App Fuori Cartella"));
                Assert.IsNull(grid.Find("App Quadri"));

                Assert.IsTrue(lib.DeleteAppFolder(folder.Id));
                Assert.IsNull(grid.Find("Folder Creativa"));
                Assert.IsNotNull(grid.Find("App Quadri"), "Dissolved folder apps must return to root grid.");
            }
            finally
            {
                PlayerPrefs.SetString(orderKey, prevOrder);
                PlayerPrefs.SetString(starredKey, prevStarred);
                PlayerPrefs.SetString(SpatialFolderStore.AppFoldersPrefsKey, prevAppFolders);
                PlayerPrefs.Save();
                SpatialFolderStore.ReloadForTests();
                Object.DestroyImmediate(demosGo);
                Object.DestroyImmediate(root.gameObject);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public void AppLibrary_EnvironmentFoldersHideMemberEnvsFromRootAndOpenStrictlyOn454Grid()
        {
            var prevEnvFolders = PlayerPrefs.GetString(SpatialFolderStore.EnvFoldersPrefsKey, "");
            var demosGo = new GameObject("DemosEnvFolderTest");
            var root = M3.Surface("App Library", null, Vector2.zero, new Vector2(560f, 360f), Color.clear,
                M3Theme.k_ShapePanel, raycastTarget: true);
            var grid = M3.Group("Grid", root.rectTransform, Vector2.zero, new Vector2(560f, 360f));
            var tagline = M3.Text("Tagline", root.rectTransform, "", M3Theme.Type.BodyMedium, Vector2.zero, new Vector2(500f, 28f), Color.white);
            var catalog = CreateCatalog(new DemoCatalog.Entry { Id = "quadri", Title = "Quadri", Icon = "image" });

            try
            {
                PlayerPrefs.DeleteKey(SpatialFolderStore.EnvFoldersPrefsKey);
                SpatialFolderStore.ReloadForTests();

                var e0 = EnvironmentLibraryStore.Get(0);
                var e1 = EnvironmentLibraryStore.Get(1);
                var folder = SpatialFolderStore.CreateFolder(SpatialFolderScope.Environments, "Mare", new[] { e0.Id, e1.Id });

                var demos = demosGo.AddComponent<DemoManager>();
                typeof(DemoManager).GetField("m_Catalog", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(demos, catalog);

                var lib = demosGo.AddComponent<AppLibrary>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(AppLibrary).GetField("m_Demos", flags)?.SetValue(lib, demos);
                typeof(AppLibrary).GetField("m_Root", flags)?.SetValue(lib, root.rectTransform);
                typeof(AppLibrary).GetField("m_Grid", flags)?.SetValue(lib, grid);
                typeof(AppLibrary).GetField("m_Tagline", flags)?.SetValue(lib, tagline);

                lib.ShowEnvironments(true);
                Assert.IsTrue(lib.IsEnvironmentsShown);
                var envGrid = root.rectTransform.Find("Environments Grid");
                Assert.IsNotNull(envGrid);
                Assert.IsNotNull(envGrid.Find("EnvironmentFolder Mare"), "Environment folder bubble must render on root.");
                Assert.IsNull(envGrid.Find($"Environment {e0.Title}"), "Grouped environment must disappear from root.");
                Assert.IsNull(envGrid.Find($"Environment {e1.Title}"), "Grouped environment must disappear from root.");
                Assert.IsNotNull(envGrid.Find("Environment Stanza AR"));

                lib.OpenEnvFolder(folder.Id);
                Assert.IsTrue(lib.IsEnvFolderOpen);
                envGrid = root.rectTransform.Find("Environments Grid");
                Assert.IsNotNull(envGrid);
                Assert.IsNull(envGrid.Find("Environment Stanza AR"), "Other environments including Stanza AR must disappear inside folder.");
                Assert.IsNull(envGrid.Find("EnvironmentFolder Mare"));
                Assert.IsNotNull(envGrid.Find($"Environment {e0.Title}"));
                Assert.IsNotNull(envGrid.Find($"Environment {e1.Title}"));
                Assert.IsNotNull(envGrid.Find("Environment Aggiungi"));

                lib.CloseEnvFolder();
                Assert.IsFalse(lib.IsEnvFolderOpen);
                envGrid = root.rectTransform.Find("Environments Grid");
                Assert.IsNotNull(envGrid.Find("EnvironmentFolder Mare"));
                Assert.IsNotNull(envGrid.Find("Environment Stanza AR"));
            }
            finally
            {
                PlayerPrefs.SetString(SpatialFolderStore.EnvFoldersPrefsKey, prevEnvFolders);
                PlayerPrefs.Save();
                SpatialFolderStore.ReloadForTests();
                Object.DestroyImmediate(demosGo);
                Object.DestroyImmediate(root.gameObject);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public void VisionMotion_SpringAndSmoothCurvesHaveExactEndpointsOvershootAndRadialStagger()
        {
            Assert.AreEqual(0f, VisionMotion.EvaluateSpringOut(0f), 1e-4f);
            Assert.AreEqual(1f, VisionMotion.EvaluateSpringOut(1f), 1e-4f);
            Assert.Greater(VisionMotion.EvaluateSpringOut(0.55f), 1f, "VisionOS spring curve should gently overshoot before settling.");

            Assert.AreEqual(0f, VisionMotion.EvaluateSmoothOut(0f), 1e-4f);
            Assert.AreEqual(1f, VisionMotion.EvaluateSmoothOut(1f), 1e-4f);
            Assert.Greater(VisionMotion.EvaluateSmoothOut(0.6f), VisionMotion.EvaluateSmoothOut(0.2f));

            Assert.AreEqual(0f, VisionMotion.EvaluateExit(0f), 1e-4f);
            Assert.AreEqual(1f, VisionMotion.EvaluateExit(1f), 1e-4f);

            Assert.AreEqual(0f, VisionMotion.ComputeRadialStagger(Vector2.zero, 200f), 1e-4f);
            var midDelay = VisionMotion.ComputeRadialStagger(new Vector2(100f, 0f), 200f);
            var outerDelay = VisionMotion.ComputeRadialStagger(new Vector2(200f, 0f), 200f);
            Assert.Greater(outerDelay, midDelay);
            Assert.AreEqual(VisionMotion.k_MaxStaggerSeconds, outerDelay, 1e-4f);
            Assert.IsNotNull(M3Shapes.Folder, "Procedural M3Shapes.Folder sprite must generate cleanly.");
        }

        [Test]
        public void Localization_DefaultsToEnglishOnFirstLaunchAndSwitchesToItalianFromPreferences()
        {
            var prevLang = PlayerPrefs.GetString(AppLocalization.LanguagePrefsKey, "");
            var demosGo = new GameObject("SettingsLocalizationHost");
            try
            {
                PlayerPrefs.DeleteKey(AppLocalization.LanguagePrefsKey);
                AppLocalization.ReloadForTests();

                // First launch without saved language must default to English across app strings.
                Assert.AreEqual(AppLanguage.English, AppLocalization.Current);
                Assert.AreEqual("Preferences", AppLocalization.Translate("Preferenze"));
                Assert.AreEqual("360° Environments", AppLocalization.Translate("Ambienti 360°"));
                Assert.AreEqual("Page 2 / 4", AppLocalization.Translate("Pagina 2 / 4"));

                var settings = demosGo.AddComponent<CardboardXR.Demos.Settings.SettingsDemo>();
                var core = demosGo.AddComponent<CoreServices>();
                var fusion = demosGo.AddComponent<HeadPoseFusion>();
                typeof(CoreServices).GetField("m_Fusion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(core, fusion);
                settings.OnDemoEnter(core);

                Assert.IsNotNull(settings.Panel);
                var titleText = settings.Panel.Find("Title")?.GetComponent<TMPro.TMP_Text>();
                var closeLabel = settings.Panel.Find("Close App/Label")?.GetComponent<TMPro.TMP_Text>();
                Assert.AreEqual("Preferences", titleText?.text);
                Assert.AreEqual("Close", closeLabel?.text);

                // Navigate to General page 3 (System) where the Language selector resides.
                settings.SetPage(3);
                Assert.IsNotNull(settings.LanguageSegments);
                Assert.AreEqual(2, settings.LanguageSegments.Length);
                Assert.IsTrue(settings.LanguageSegments[0].Selected, "English must be selected by default.");
                Assert.IsFalse(settings.LanguageSegments[1].Selected);

                // Switch to Italiano from Preferences UI -> updates open UI live and persists.
                settings.LanguageSegments[1].Button.onClick.Invoke();
                Assert.AreEqual(AppLanguage.Italian, AppLocalization.Current);
                Assert.AreEqual("Preferenze", titleText?.text);
                Assert.AreEqual("Chiudi", closeLabel?.text);
                Assert.IsTrue(settings.LanguageSegments[1].Selected);

                AppLocalization.ReloadForTests();
                Assert.AreEqual(AppLanguage.Italian, AppLocalization.Current, "Chosen language must persist in PlayerPrefs.");

                // Switch back to English cleanly.
                settings.LanguageSegments[0].Button.onClick.Invoke();
                Assert.AreEqual(AppLanguage.English, AppLocalization.Current);
                Assert.AreEqual("Preferences", titleText?.text);
                Assert.AreEqual("Close", closeLabel?.text);
            }
            finally
            {
                var s = demosGo.GetComponent<CardboardXR.Demos.Settings.SettingsDemo>();
                if (s != null && s.Panel != null)
                    Object.DestroyImmediate(s.Panel.gameObject);
                if (string.IsNullOrEmpty(prevLang))
                    PlayerPrefs.DeleteKey(AppLocalization.LanguagePrefsKey);
                else
                    PlayerPrefs.SetString(AppLocalization.LanguagePrefsKey, prevLang);
                PlayerPrefs.Save();
                AppLocalization.ReloadForTests();
                Object.DestroyImmediate(demosGo);
            }
        }

        [Test]
        public void AppLibrary_IphoneStyleGrabReorderShiftTrashAndEdgePageTurn()
        {
            const string orderKey = "CardboardXR.AppLibraryOrder";
            const string hiddenSysKey = "CardboardXR.HiddenSystemApps";
            var prevOrder = PlayerPrefs.GetString(orderKey, "");
            var prevHiddenSys = PlayerPrefs.GetString(hiddenSysKey, "");

            var entries = new DemoCatalog.Entry[15];
            for (var i = 0; i < 15; i++)
                entries[i] = new DemoCatalog.Entry { Id = $"app{i}", Title = $"App{i}", Icon = "apps" };
            var catalog = CreateCatalog(entries);

            var demosGo = new GameObject("DemosIphoneReorderTest");
            var root = M3.Surface("App Library", null, Vector2.zero, new Vector2(700f, 440f), Color.clear,
                M3Theme.k_ShapePanel, raycastTarget: true);
            var grid = M3.Group("Grid", root.rectTransform, Vector2.zero, new Vector2(700f, 440f));
            var tagline = M3.Text("Tagline", root.rectTransform, "", M3Theme.Type.BodyMedium, Vector2.zero, new Vector2(500f, 28f), Color.white);

            try
            {
                PlayerPrefs.DeleteKey(orderKey);
                PlayerPrefs.DeleteKey(hiddenSysKey);
                AppLibrary.ReloadHiddenSystemAppsForTests();

                var demos = demosGo.AddComponent<DemoManager>();
                typeof(DemoManager).GetField("m_Catalog", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(demos, catalog);

                var lib = demosGo.AddComponent<AppLibrary>();
                var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                typeof(AppLibrary).GetField("m_Demos", flags)?.SetValue(lib, demos);
                typeof(AppLibrary).GetField("m_Root", flags)?.SetValue(lib, root.rectTransform);
                typeof(AppLibrary).GetField("m_Grid", flags)?.SetValue(lib, grid);
                typeof(AppLibrary).GetField("m_Tagline", flags)?.SetValue(lib, tagline);

                lib.Show(true);
                Assert.AreEqual(2, lib.PageCount, "16 editable items + '+' must span 2 pages.");
                lib.ToggleReorderMode();
                Assert.IsTrue(lib.IsReorderMode);
                Assert.IsTrue(SettingsPanelHub.IsTrashBarActive);

                // Jiggle applies slight rotation oscillation to editable tiles.
                var cell0 = grid.Find("App App0") as RectTransform;
                Assert.IsNotNull(cell0);
                var originalSlot0Pos = cell0.anchoredPosition;
                lib.StepReorderForTests(0.06f);
                Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(0f, cell0.localRotation.eulerAngles.z)), 0.01f,
                    "Manage mode should wobble tiles iPhone-style.");

                // Grab App0 and drag over App2's slot -> App1 shifts left into slot 0 cleanly.
                var cell1 = grid.Find("App App1") as RectTransform;
                var cell2 = grid.Find("App App2") as RectTransform;
                var slot2Pos = cell2.anchoredPosition;
                lib.BeginGrabForTests("app0", isEnvironment: false);
                Assert.IsTrue(lib.IsGrabbing);
                lib.SetSimulatedGrabPointerForTests(slot2Pos);
                lib.StepReorderForTests(0f);
                Assert.AreEqual(2, lib.GrabbedTargetIndex);
                Assert.Less(Vector2.Distance(cell1.anchoredPosition, originalSlot0Pos), 1f,
                    "Neighboring item must shift into the vacated slot in real time.");

                // Commit drop updates persistent order.
                Assert.IsTrue(lib.CommitGrabForTests());
                Assert.IsFalse(lib.IsGrabbing);
                Assert.AreEqual("app0", lib.OrderedItemIds[2]);

                // Edge dwell near right border turns page automatically while keeping item grabbed.
                lib.SetSimulatedGrabPointerForTests(null);
                lib.BeginGrabForTests("app1", isEnvironment: false);
                Assert.AreEqual(0, lib.Page);
                lib.SetSimulatedGrabPointerForTests(new Vector2(root.rectTransform.sizeDelta.x * 0.5f - 10f, 0f));
                lib.StepReorderForTests(0.60f);
                Assert.AreEqual(1, lib.Page, "Holding grabbed icon at right edge must scroll to next page.");
                Assert.IsTrue(lib.IsGrabbing, "Grabbed item must remain picked up across page turns.");
                lib.CommitGrabForTests();

                // Hovering trash zone while grabbing activates trash highlight and deletes the item on commit.
                lib.SetSimulatedGrabPointerForTests(null);
                lib.Show(true);
                lib.ToggleReorderMode();
                if (!lib.IsReorderMode)
                    lib.ToggleReorderMode();
                lib.BeginGrabForTests(AppLibrary.MediaAppId, isEnvironment: false);
                lib.SetSimulatedGrabPointerForTests(new Vector2(0f, -root.rectTransform.sizeDelta.y * 0.5f - 48f), hoverTrash: true);
                lib.StepReorderForTests(0.04f);
                Assert.IsTrue(lib.IsGrabHoveredTrash);
                Assert.IsTrue(SettingsPanelHub.IsTrashHovered);
                Assert.IsTrue(lib.CommitGrabForTests());
                Assert.IsTrue(AppLibrary.IsSystemAppHidden(AppLibrary.MediaAppId));
                Assert.IsFalse(ContainsString(lib.OrderedItemIds, AppLibrary.MediaAppId));
            }
            finally
            {
                PlayerPrefs.SetString(orderKey, prevOrder);
                if (string.IsNullOrEmpty(prevHiddenSys))
                    PlayerPrefs.DeleteKey(hiddenSysKey);
                else
                    PlayerPrefs.SetString(hiddenSysKey, prevHiddenSys);
                PlayerPrefs.Save();
                AppLibrary.ReloadHiddenSystemAppsForTests();
                SettingsPanelHub.NotifyTrashHovered(false);
                SettingsPanelHub.NotifyTrashBarActive(false);
                Object.DestroyImmediate(demosGo);
                Object.DestroyImmediate(root.gameObject);
                Object.DestroyImmediate(catalog);
            }
        }
    }
}
