using System.Collections.Generic;
using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace CardboardXR.Tests.EditMode
{
    public class ExternalControllerTests
    {
        readonly List<GameObject> m_Created = new();

        [SetUp]
        public void SetUp()
        {
            ContinuousPinchController.Reset();
            WatchGrabController.Release();
            VisualPinchScroller.Reset();
            JoyConMappingStore.ResetDefaults();
        }

        [TearDown]
        public void TearDown()
        {
            ContinuousPinchController.Reset();
            WatchGrabController.Release();
            VisualPinchScroller.Reset();
            JoyConMappingStore.ResetDefaults();

            for (var i = m_Created.Count - 1; i >= 0; i--)
            {
                if (m_Created[i] != null)
                    Object.DestroyImmediate(m_Created[i]);
            }
            m_Created.Clear();
        }

        GazePointer CreatePointer()
        {
            var go = new GameObject("TestHead");
            m_Created.Add(go);
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            return go.AddComponent<GazePointer>();
        }

        Canvas CreateWorldCanvas(Vector3 position, Vector2 sizePx, float scale = 0.002f)
        {
            var go = new GameObject("TestCanvas", typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster), typeof(GazeCanvas));
            m_Created.Add(go);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = sizePx;
            rt.localScale = Vector3.one * scale;
            rt.position = position;
            rt.rotation = Quaternion.identity;
            return canvas;
        }

        sealed class TestScrollTarget : MonoBehaviour, IVisualScrollTarget
        {
            public int BeginCount;
            public int MoveCount;
            public int EndCount;
            public Vector2 TotalDelta;
            public bool LastCancelled;

            public RectTransform ScrollRectTransform => transform as RectTransform;
            public bool CanVisualScroll => true;

            public void OnVisualTouchBegin(Vector2 localPoint)
            {
                BeginCount++;
            }

            public void OnVisualTouchMove(Vector2 localPoint, Vector2 localDelta)
            {
                MoveCount++;
                TotalDelta += localDelta;
            }

            public void OnVisualTouchEnd(Vector2 localPoint, bool cancelled)
            {
                EndCount++;
                LastCancelled = cancelled;
            }
        }

        sealed class TestClickTarget : MonoBehaviour, IPointerClickHandler
        {
            public int ClickCount;

            public void OnPointerClick(PointerEventData eventData) => ClickCount++;
        }

        [Test]
        public void JoyConMappingStore_HasExpectedDefaultsAndSupportsRemappingAndReset()
        {
            JoyConMappingStore.ResetDefaults();

            Assert.AreEqual(JoyConAction.Pinch, JoyConMappingStore.GetAction(JoyConButton.ZR));
            Assert.AreEqual(JoyConAction.Pinch, JoyConMappingStore.GetAction(JoyConButton.ZL));
            Assert.AreEqual(JoyConAction.AppBack, JoyConMappingStore.GetAction(JoyConButton.B));
            Assert.AreEqual(JoyConAction.AppList, JoyConMappingStore.GetAction(JoyConButton.Home));
            Assert.AreEqual(JoyConAction.NotificationCenter, JoyConMappingStore.GetAction(JoyConButton.Y));
            Assert.AreEqual(JoyConAction.ControlCenter, JoyConMappingStore.GetAction(JoyConButton.Plus));
            Assert.AreEqual(JoyConAction.CloseApp, JoyConMappingStore.GetAction(JoyConButton.A));
            Assert.AreEqual(JoyConAction.RecenterCursor, JoyConMappingStore.GetAction(JoyConButton.StickClick));

            JoyConMappingStore.SetAction(JoyConButton.ZR, JoyConAction.CloseApp);
            Assert.AreEqual(JoyConAction.CloseApp, JoyConMappingStore.GetAction(JoyConButton.ZR));

            JoyConMappingStore.BeginLearnAction(JoyConAction.ControlCenter);
            Assert.AreEqual(JoyConAction.ControlCenter, JoyConMappingStore.LearningAction);
            var captured = JoyConMappingStore.TryProcessLearnMask(1 << (int)JoyConButton.X);
            Assert.IsTrue(captured);
            Assert.AreEqual(JoyConAction.None, JoyConMappingStore.LearningAction);
            Assert.AreEqual(JoyConAction.ControlCenter, JoyConMappingStore.GetAction(JoyConButton.X));

            StringAssert.Contains("X", JoyConMappingStore.GetBoundButtonsSummary(JoyConAction.ControlCenter));

            JoyConMappingStore.ResetDefaults();
            Assert.AreEqual(JoyConAction.Pinch, JoyConMappingStore.GetAction(JoyConButton.ZR));
            Assert.AreEqual(JoyConAction.AppList, JoyConMappingStore.GetAction(JoyConButton.X));
        }

        [Test]
        public void WatchGrabController_HoldDragReleasesOnUpAfterHoldOrMoveAndTogglesOnQuickTap()
        {
            var pointer = CreatePointer();
            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 1.5f), new Vector2(400f, 300f));
            var panel = canvas.GetComponent<RectTransform>();

            // Quick tap without moving or holding past threshold switches to 1-click toggle grab.
            WatchGrabController.BeginHoldGrabPanel(panel, pointer.transform);
            Assert.IsTrue(WatchGrabController.IsGrabbing);
            Assert.IsTrue(WatchGrabController.IsHoldMode);

            var releasedQuick = WatchGrabController.EndHoldIfActive(0.05f);
            Assert.IsFalse(releasedQuick);
            Assert.IsTrue(WatchGrabController.IsGrabbing, "Quick tap should leave window grabbed until clicked again.");
            Assert.IsFalse(WatchGrabController.IsHoldMode);
            WatchGrabController.Release();

            // Holding past the threshold releases immediately on button up.
            WatchGrabController.BeginHoldGrabPanel(panel, pointer.transform);
            Assert.IsTrue(WatchGrabController.IsGrabbing);
            Assert.IsTrue(WatchGrabController.IsHoldMode);

            var releasedHeld = WatchGrabController.EndHoldIfActive(WatchGrabController.k_HoldReleaseThresholdSeconds + 0.05f);
            Assert.IsTrue(releasedHeld);
            Assert.IsFalse(WatchGrabController.IsGrabbing);
            Assert.IsFalse(WatchGrabController.IsHoldMode);
        }

        [Test]
        public void VisualPinchScroller_PointerRayModeDragsScrollTargetAndClicksOnQuickTap()
        {
            var pointer = CreatePointer();
            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 1.5f), new Vector2(500f, 500f));

            var targetGo = new GameObject("ScrollSurface", typeof(RectTransform), typeof(Image), typeof(TestScrollTarget), typeof(TestClickTarget));
            m_Created.Add(targetGo);
            targetGo.transform.SetParent(canvas.transform, false);
            var rt = targetGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(500f, 500f);
            var scrollTarget = targetGo.GetComponent<TestScrollTarget>();
            var clickTarget = targetGo.GetComponent<TestClickTarget>();

            // Stationary tap (begin + end without exceeding drag slop) should fire click, not drag.
            pointer.UpdateGaze();
            Assert.AreSame(targetGo, pointer.Target);
            Assert.IsTrue(VisualPinchScroller.TryBeginPointerRay(pointer, targetGo, gazeIsButton: false));
            VisualPinchScroller.UpdatePointerDrag(pointer.PointerRay, held: true, 0.016f);
            VisualPinchScroller.End();

            Assert.AreEqual(0, scrollTarget.BeginCount);
            Assert.AreEqual(1, clickTarget.ClickCount);

            // Rotating ray past drag slop starts scroll touch and drags instead of clicking.
            Assert.IsTrue(VisualPinchScroller.TryBeginPointerRay(pointer, targetGo, gazeIsButton: false));
            var movedRay = new Ray(Vector3.zero, Quaternion.Euler(10f, 0f, 0f) * Vector3.forward);
            VisualPinchScroller.UpdatePointerDrag(movedRay, held: true, 0.016f);
            Assert.IsTrue(VisualPinchScroller.IsDragging);
            Assert.AreEqual(1, scrollTarget.BeginCount);
            Assert.GreaterOrEqual(scrollTarget.MoveCount, 1);

            VisualPinchScroller.End();
            Assert.AreEqual(1, scrollTarget.EndCount);
            Assert.IsFalse(scrollTarget.LastCancelled);
            Assert.AreEqual(1, clickTarget.ClickCount, "Drag should suppress click on release.");
        }

        [Test]
        public void ContinuousPinchController_RoutesHoldOnMoveBarToGrabAndReleasesOnMoveUp()
        {
            var pointer = CreatePointer();
            var canvas = CreateWorldCanvas(new Vector3(0f, 0f, 1.5f), new Vector2(400f, 300f));
            var panel = canvas.GetComponent<RectTransform>();
            FloatingWindowHandle.Configure(panel, onClose: null);

            Transform moveWin = null;
            foreach (var tr in panel.GetComponentsInChildren<Transform>(true))
            {
                if (tr.name == "Move Window")
                {
                    moveWin = tr;
                    break;
                }
            }
            Assert.NotNull(moveWin, "FloatingWindowHandle should create Move Window hit target.");
            var barGroup = moveWin.parent != null ? moveWin.parent.GetComponent<CanvasGroup>() : null;
            if (barGroup != null)
            {
                barGroup.alpha = 1f;
                barGroup.blocksRaycasts = true;
                barGroup.interactable = true;
            }

            pointer.RayOverride = new Ray(Vector3.zero, (moveWin.position - Vector3.zero).normalized);
            pointer.UpdateGaze();
            Assert.AreSame(moveWin.gameObject, pointer.Target);

            ContinuousPinchController.Process(pointer, downCount: 1, upCount: 0, isHeld: true, dt: 0.016f);
            Assert.IsTrue(ContinuousPinchController.IsActive);
            Assert.IsTrue(WatchGrabController.IsGrabbing);
            Assert.IsTrue(WatchGrabController.IsHoldMode);

            // Simulate rotating the controller/head while holding so WatchGrabController records drag movement.
            pointer.RayOverride = null;
            pointer.transform.rotation = Quaternion.Euler(0f, 8f, 0f);
            WatchGrabController.Update(pointer);

            ContinuousPinchController.Process(pointer, downCount: 0, upCount: 1, isHeld: false, dt: 0.016f);
            Assert.IsFalse(ContinuousPinchController.IsActive);
            Assert.IsFalse(WatchGrabController.IsGrabbing, "Releasing after moving while held should drop the window.");
        }

        [Test]
        public void CursorVisibility_StaysVisibleWithWatchOrJoyConOrPermanentSetting()
        {
            Assert.IsFalse(PinchInput.ShouldKeepCursorAlwaysVisible(false, false, false));
            Assert.IsTrue(PinchInput.ShouldKeepCursorAlwaysVisible(false, watchConnected: true, joyConConnected: false));
            Assert.IsTrue(PinchInput.ShouldKeepCursorAlwaysVisible(false, watchConnected: false, joyConConnected: true));
            Assert.IsTrue(PinchInput.ShouldKeepCursorAlwaysVisible(alwaysShowSetting: true, watchConnected: false, joyConConnected: false));

            var prev = SettingsPanelHub.AlwaysShowCursor;
            var changed = new List<bool>();
            void OnChanged(bool value) => changed.Add(value);
            SettingsPanelHub.AlwaysShowCursorChanged += OnChanged;
            try
            {
                SettingsPanelHub.SetAlwaysShowCursor(!prev);
                Assert.AreEqual(!prev, SettingsPanelHub.AlwaysShowCursor);
                CollectionAssert.AreEqual(new[] { !prev }, changed);

                SettingsPanelHub.SetAlwaysShowCursor(true);
                Assert.IsTrue(SettingsPanelHub.AlwaysShowCursor);

                SettingsPanelHub.SetAlwaysShowCursor(false);
                Assert.IsFalse(SettingsPanelHub.AlwaysShowCursor);
            }
            finally
            {
                SettingsPanelHub.AlwaysShowCursorChanged -= OnChanged;
                SettingsPanelHub.SetAlwaysShowCursor(prev);
            }
        }
    }
}
