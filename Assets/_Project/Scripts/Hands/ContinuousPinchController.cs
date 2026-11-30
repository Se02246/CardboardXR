using CardboardXR.Interaction;
using CardboardXR.Stereo;
using UnityEngine;

namespace CardboardXR.Hands
{
    /// <summary>
    /// Unified press-and-hold interaction state machine for external triggers
    /// (Pixel Watch center touch pad, Bluetooth selfie shutter remotes, and Joy-Con pinch triggers).
    /// Supports both quick tap-clicks and continuous hold-to-drag on scrollable apps, floating
    /// window bottom grab bars, corner resize arcs, and 3D demo pinch handlers.
    /// </summary>
    public static class ContinuousPinchController
    {
        enum HoldMode
        {
            None,
            GrabReleaseConsumed,
            Grab,
            PointerScroll,
            Demo,
            GazeButton,
        }

        static bool s_Active;
        static HoldMode s_Mode;
        static float s_PressStartTime;
        static GazePointer s_Gaze;

        public static bool IsActive => s_Active;

        public static void Process(GazePointer gaze, int downCount, int upCount, bool isHeld, float dt)
        {
            if (gaze == null)
            {
                if (s_Active)
                    OnUp(s_Gaze);
                return;
            }

            // Fast press-and-release inside the same frame.
            if (!s_Active && downCount > 0 && upCount > 0 && !isHeld)
            {
                OnDown(gaze);
                OnUp(gaze);
                return;
            }

            if (!s_Active && (downCount > 0 || isHeld))
                OnDown(gaze);

            if (s_Active && isHeld && upCount == 0)
            {
                if (s_Mode == HoldMode.PointerScroll)
                    VisualPinchScroller.UpdatePointerDrag(gaze.PointerRay, held: true, dt);
            }

            if (s_Active && (upCount > 0 || !isHeld))
                OnUp(gaze);
        }

        static void OnDown(GazePointer gaze)
        {
            s_Active = true;
            s_Mode = HoldMode.None;
            s_PressStartTime = Time.unscaledTime;
            s_Gaze = gaze;

            if (WatchGrabController.IsBusy && !WatchGrabController.IsHoldMode)
            {
                WatchGrabController.Release();
                s_Mode = HoldMode.GrabReleaseConsumed;
                return;
            }

            var target = gaze.Target;
            if (FloatingWindowHandle.TryGetMoveHandle(target, out var movePanel, out var isSettings))
            {
                WatchGrabController.BeginHoldGrabPanel(movePanel, gaze.transform, isSettings);
                s_Mode = HoldMode.Grab;
                return;
            }

            if (FloatingWindowHandle.TryGetResizeHandle(target, out var resizePanel))
            {
                WatchGrabController.BeginHoldResizePanel(resizePanel, gaze.transform, gaze.PointerRay);
                s_Mode = HoldMode.Grab;
                return;
            }

            if (FloatingWindowHandle.TryGetDepthHandle(target, out var depthPanel))
            {
                WatchGrabController.BeginHoldDepthPanel(depthPanel, gaze.transform, gaze.PointerRay);
                s_Mode = HoldMode.Grab;
                return;
            }

            if (SettingsSummoner.TryConsumePinch())
                return;

            var overlaysClosed = !SettingsSummoner.IsPanelOpen &&
                                 !SettingsPanelHub.IsNotificationCenterOpen &&
                                 !SettingsPanelHub.IsControlCenterOpen &&
                                 !SettingsPanelHub.IsEnvironmentsOpen &&
                                 !SettingsPanelHub.IsCleanConfirmOpen;

            var isButton = PinchRouter.IsButton(target);
            if (!isButton && overlaysClosed && PinchRouter.Handler != null &&
                PinchRouter.Handler.TryBeginPinch(target, PinchSource.Watch))
            {
                s_Mode = HoldMode.Demo;
                return;
            }

            if (VisualPinchScroller.TryBeginPointerRay(gaze, target, isButton))
            {
                s_Mode = HoldMode.PointerScroll;
                return;
            }

            gaze.TriggerDown();
            s_Mode = HoldMode.GazeButton;
        }

        static void OnUp(GazePointer gaze)
        {
            switch (s_Mode)
            {
                case HoldMode.Grab:
                    WatchGrabController.EndHoldIfActive(Time.unscaledTime - s_PressStartTime);
                    break;
                case HoldMode.PointerScroll:
                    VisualPinchScroller.End();
                    break;
                case HoldMode.Demo:
                    PinchRouter.Handler?.EndPinch();
                    break;
                case HoldMode.GazeButton:
                    gaze?.TriggerUp();
                    break;
            }

            s_Active = false;
            s_Mode = HoldMode.None;
            s_Gaze = null;
        }

        public static void Reset()
        {
            if (s_Active)
                OnUp(s_Gaze);
            s_Active = false;
            s_Mode = HoldMode.None;
            s_Gaze = null;
        }
    }
}
