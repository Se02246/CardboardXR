using System.Collections.Generic;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace CardboardXR.Hands
{
    // Pure geometric rules for magnetic side-by-side snapping ("Effetto Calamita") between spatial windows:
    // aligns Y height identically, matches viewing arc radius, and leaves an exact 5 cm (0.05 m) edge gap.
    public static class WindowEdgeSnapRules
    {
        public const float k_SnapGapMeters = 0.05f;
        public const float k_SnapEngageMeters = 0.14f;
        public const float k_SnapReleaseMeters = 0.21f;
        public const float k_SnapVerticalToleranceMeters = 0.24f;
        public const float k_SnapDistanceToleranceMeters = 0.42f;
        public const int k_SnapHapticMs = 8;

        public readonly struct WindowBoundsInfo
        {
            public readonly Transform Transform;
            public readonly Vector3 Position;
            public readonly float HalfWidthMeters;
            public readonly float HalfHeightMeters;

            public WindowBoundsInfo(Transform transform, Vector3 position, float halfWidthMeters, float halfHeightMeters)
            {
                Transform = transform;
                Position = position;
                HalfWidthMeters = halfWidthMeters;
                HalfHeightMeters = halfHeightMeters;
            }
        }

        public readonly struct SnapResult
        {
            public readonly bool Snapped;
            public readonly Vector3 Position;
            public readonly Quaternion Rotation;
            public readonly Transform Neighbor;
            public readonly int Side;

            public SnapResult(bool snapped, Vector3 position, Quaternion rotation, Transform neighbor, int side)
            {
                Snapped = snapped;
                Position = position;
                Rotation = rotation;
                Neighbor = neighbor;
                Side = side;
            }
        }

        public static float ComputeWorldHalfWidth(RectTransform rt)
        {
            if (rt == null)
                return 0f;
            var w = rt.rect.width > 0.01f ? rt.rect.width : rt.sizeDelta.x;
            return Mathf.Abs(w * 0.5f * rt.lossyScale.x);
        }

        public static float ComputeWorldHalfHeight(RectTransform rt)
        {
            if (rt == null)
                return 0f;
            var h = rt.rect.height > 0.01f ? rt.rect.height : rt.sizeDelta.y;
            return Mathf.Abs(h * 0.5f * rt.lossyScale.y);
        }

        public static SnapResult TrySnapToNeighbor(Vector3 headPosition, Vector3 candidatePos,
            float draggedHalfWidth, bool sphericalFacing, IReadOnlyList<WindowBoundsInfo> candidates,
            Transform currentlySnappedNeighbor = null, int currentlySnappedSide = 0)
        {
            if (candidates == null || candidates.Count == 0 || draggedHalfWidth <= 0.01f)
                return new SnapResult(false, candidatePos, Quaternion.identity, null, 0);

            var candXZ = new Vector2(candidatePos.x - headPosition.x, candidatePos.z - headPosition.z);
            var candRadius = candXZ.magnitude;
            if (candRadius < 0.25f)
                return new SnapResult(false, candidatePos, Quaternion.identity, null, 0);

            var bestError = float.MaxValue;
            var bestFound = false;
            var bestPos = candidatePos;
            Transform bestNeighbor = null;
            var bestSide = 0;

            var candYawRad = Mathf.Atan2(candXZ.x, candXZ.y);
            for (var i = 0; i < candidates.Count; i++)
            {
                var other = candidates[i];
                if (other.Transform == null || other.HalfWidthMeters <= 0.01f)
                    continue;
                if (Mathf.Abs(candidatePos.y - other.Position.y) > k_SnapVerticalToleranceMeters)
                    continue;

                var otherXZ = new Vector2(other.Position.x - headPosition.x, other.Position.z - headPosition.z);
                var otherRadius = otherXZ.magnitude;
                if (otherRadius < 0.25f || Mathf.Abs(candRadius - otherRadius) > k_SnapDistanceToleranceMeters)
                    continue;

                var otherYawRad = Mathf.Atan2(otherXZ.x, otherXZ.y);
                var deltaYawRad = Mathf.DeltaAngle(otherYawRad * Mathf.Rad2Deg, candYawRad * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                var side = deltaYawRad >= 0f ? 1 : -1;

                // Total angle between window centers along the viewing arc so edges sit cleanly 5 cm apart.
                var idealAngleRad = Mathf.Atan(other.HalfWidthMeters / otherRadius)
                                    + Mathf.Atan(draggedHalfWidth / otherRadius)
                                    + (k_SnapGapMeters / otherRadius);
                var edgeError = Mathf.Abs(Mathf.Abs(deltaYawRad) - idealAngleRad) * otherRadius;
                var threshold = ReferenceEquals(other.Transform, currentlySnappedNeighbor) && side == currentlySnappedSide
                    ? k_SnapReleaseMeters
                    : k_SnapEngageMeters;
                if (edgeError > threshold || edgeError >= bestError)
                    continue;

                var snappedYawRad = otherYawRad + side * idealAngleRad;
                bestPos = new Vector3(
                    headPosition.x + Mathf.Sin(snappedYawRad) * otherRadius,
                    other.Position.y,
                    headPosition.z + Mathf.Cos(snappedYawRad) * otherRadius);
                bestError = edgeError;
                bestNeighbor = other.Transform;
                bestSide = side;
                bestFound = true;
            }

            if (!bestFound)
                return new SnapResult(false, candidatePos, Quaternion.identity, null, 0);

            var snappedRot = sphericalFacing
                ? M3Theme.SphericalFacingRotation(bestPos, headPosition)
                : M3Theme.FacingRotation(bestPos, headPosition);
            return new SnapResult(true, bestPos, snappedRot, bestNeighbor, bestSide);
        }
    }

    // Lets the user grab any floating window (BrowserWindow, Dock, Keyboard, Settings, Lobby panels)
    // or 3D object (PlacedObject / XRGrabInteractable) by double-clicking with the Pixel Watch
    // (two single pinches in 1x mode, or two consecutive double-pinches in 2x mode), move it smoothly
    // in 3D space using the watch's gyroscope (and crown for distance), and release it with one pinch.
    // Logs [WatchGrab].
    public static class WatchGrabController
    {
        public const float k_DoubleClickMinSeconds = 0.30f;
        public const float k_DoubleClickMaxSeconds = 1.65f;
        const float k_ReleaseGuardSeconds = 0.85f;
        const float k_ResizeReleaseGuardSeconds = 0.35f;
        const float k_PostReleaseCooldownSeconds = 0.55f;
        const float k_YawGain = 1.85f;
        const float k_PitchGain = 1.85f;
        const float k_ResizeDegSensitivity = 0.026f;
        public const float k_HoldReleaseThresholdSeconds = 0.22f;
        const float k_HoldReleaseMoveDeg = 2.0f;
        public const float k_MinDragDistance = 0.60f;
        public const float k_MaxDragDistance = 3.50f;
        public const float k_DepthMinDistance = 0.55f;
        public const float k_DepthMaxDistance = 6.00f;
        public const float k_DepthMetersPerDeg = 0.065f;
        const float k_MinDistance = k_MinDragDistance;
        const float k_MaxDistance = k_MaxDragDistance;

        enum TargetKind
        {
            None,
            SettingsPanel,
            Canvas,
            WorldObject,
        }

        struct Grabbable
        {
            public TargetKind Kind;
            public Transform Transform;

            public bool IsValid => Kind == TargetKind.SettingsPanel
                ? SettingsSummoner.IsPanelOpen
                : Kind != TargetKind.None && Transform != null && Transform.gameObject.activeInHierarchy;

            public bool SameAs(Grabbable other) =>
                Kind == other.Kind && (Kind == TargetKind.SettingsPanel || ReferenceEquals(Transform, other.Transform));
        }

        static Grabbable s_LastClickTarget;
        static float s_LastClickTime = float.NegativeInfinity;
        static float s_LastReleaseTime = float.NegativeInfinity;

        static Grabbable s_Held;
        static float s_GrabStartTime;
        static Vector3 s_LastHeadPosition;
        static float s_YawDeg;
        static float s_PitchDeg;
        static float s_PendingYawDeg;
        static float s_PendingPitchDeg;
        static float s_LastHeadYaw;
        static float s_LastHeadPitch;
        static float s_Distance;
        static Rigidbody s_HeldBody;
        static bool s_WasKinematic;

        static Transform s_ResizePanel;
        static float s_ResizeStartTime;
        static Vector3 s_ResizeStartScale;
        static float s_ResizeStartDiagDist;
        static float s_ResizeAccumDeg;
        static float s_ResizePendingDiagDeg;
        static float s_ResizeLastHeadYaw;
        static float s_ResizeLastHeadPitch;
        static bool s_HoldGrabMode;
        static float s_HoldMoveAccumDeg;
        static Transform s_DepthPanel;
        static float s_DepthStartTime;
        static float s_DepthStartDistance;
        static Vector3 s_DepthStartDirection = Vector3.forward;
        static float s_DepthStartPitchDeg;
        static float s_DepthAccumPitchDeg;
        static float s_DepthPendingPitchDeg;
        static float s_DepthLastHeadPitch;
        static Transform s_SnappedNeighbor;
        static int s_SnappedSide;
        static readonly List<WindowEdgeSnapRules.WindowBoundsInfo> s_SnapCandidates = new();

        public static bool IsGrabbing => s_Held.Kind != TargetKind.None;
        public static bool IsResizing => s_ResizePanel != null;
        public static bool IsAdjustingDepth => s_DepthPanel != null;
        public static bool IsBusy => IsGrabbing || IsResizing || IsAdjustingDepth;
        public static bool IsHoldMode => s_HoldGrabMode;

        public static bool IsHolding(Transform panel) =>
            s_Held.Kind == TargetKind.Canvas && ReferenceEquals(s_Held.Transform, panel);

        public static Transform HeldCanvas => s_Held.Kind == TargetKind.Canvas ? s_Held.Transform : null;

        public static bool IsResizingPanel(Transform panel) =>
            s_ResizePanel != null && ReferenceEquals(s_ResizePanel, panel);

        public static bool IsAdjustingDepthPanel(Transform panel) =>
            s_DepthPanel != null && ReferenceEquals(s_DepthPanel, panel);

        public static bool IsHoldingSettingsPanel => s_Held.Kind == TargetKind.SettingsPanel;

        public static bool UseWatchGyroForWindows(bool watchConnected, bool gyroWindowControlEnabled) =>
            watchConnected && gyroWindowControlEnabled;

        public static float ClampDragDistance(float distanceMeters) =>
            Mathf.Clamp(distanceMeters, k_MinDragDistance, k_MaxDragDistance);

        static bool TryGetControllerGyroDelta(out Vector2 gyroRad)
        {
            if (ExternalControllerInput.IsJoyConConnected &&
                ExternalControllerInput.JoyConCursorEnabled &&
                ExternalControllerInput.HasJoyConImu)
            {
                gyroRad = ExternalControllerInput.JoyConGyroDeltaRad;
                return true;
            }
            if (UseWatchGyroForWindows(WatchLink.IsConnected, WatchLink.GyroWindowControlEnabled))
            {
                gyroRad = WatchLink.GyroDeltaRad;
                return true;
            }
            gyroRad = Vector2.zero;
            return false;
        }

        // Hold-to-drag entry point: starts grabbing immediately and drops on release if held/moved.
        public static void BeginHoldGrabPanel(Transform panel, Transform head, bool isSettingsPanel = false)
        {
            if (IsBusy)
                Release();
            if (head == null)
                return;
            var target = isSettingsPanel
                ? new Grabbable { Kind = TargetKind.SettingsPanel }
                : new Grabbable { Kind = TargetKind.Canvas, Transform = panel };
            if (!target.IsValid)
                return;
            s_LastClickTarget = default;
            s_LastClickTime = float.NegativeInfinity;
            StartGrab(target, head);
            s_HoldGrabMode = true;
            s_HoldMoveAccumDeg = 0f;
        }

        public static void BeginHoldResizePanel(Transform panel, Transform head, Ray? pointerRay = null)
        {
            if (IsBusy)
                Release();
            ToggleResizePanel(panel, head, pointerRay);
            if (IsResizing)
            {
                s_HoldGrabMode = true;
                s_HoldMoveAccumDeg = 0f;
            }
        }

        public static void BeginHoldDepthPanel(Transform panel, Transform head, Ray? pointerRay = null)
        {
            if (IsBusy)
                Release();
            ToggleDepthPanel(panel, head, pointerRay);
            if (IsAdjustingDepth)
            {
                s_HoldGrabMode = true;
                s_HoldMoveAccumDeg = 0f;
            }
        }

        public static void ToggleDepthPanel(Transform panel, Transform head, Ray? pointerRay = null)
        {
            if (IsAdjustingDepth)
            {
                Release();
                return;
            }
            if (IsBusy)
                Release();
            if (panel == null || head == null || !panel.gameObject.activeInHierarchy)
                return;

            var isCinema = panel is RectTransform rt && CinemaModeController.IsCinemaPanel(rt);
            if (!isCinema)
                SpatialWindowAnchor.Suspend(panel);

            s_LastClickTarget = default;
            s_LastClickTime = float.NegativeInfinity;
            s_DepthPanel = panel;
            s_DepthStartTime = Time.unscaledTime;

            var offset = panel.position - head.position;
            s_DepthStartDistance = Mathf.Clamp(offset.magnitude, k_DepthMinDistance, k_DepthMaxDistance);
            s_DepthStartDirection = offset.sqrMagnitude > 1e-6f ? offset.normalized : head.forward.normalized;

            var ray = pointerRay ?? new Ray(head.position, head.forward);
            var rayDir = ray.direction.sqrMagnitude > 1e-6f ? ray.direction.normalized : Vector3.forward;
            s_DepthStartPitchDeg = Mathf.Asin(Mathf.Clamp(rayDir.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;
            s_DepthLastHeadPitch = s_DepthStartPitchDeg;
            s_DepthAccumPitchDeg = 0f;
            s_DepthPendingPitchDeg = 0f;

            WatchLink.SetGrabbing(WatchLink.GyroWindowControlEnabled);
            Debug.Log($"[WatchGrab] Depth adjust started for {panel.name} at {s_DepthStartDistance:F2} m");
        }

        public static float ComputeAdjustedDepth(float startDistance, float pitchDeltaDeg,
            float minDistance = k_DepthMinDistance, float maxDistance = k_DepthMaxDistance) =>
            Mathf.Clamp(startDistance + pitchDeltaDeg * k_DepthMetersPerDeg, minDistance, maxDistance);

        // Releases a hold-initiated grab/resize if held past threshold or moved noticeably; a quick tap
        // leaves the window grabbed in 1-click toggle mode so tapping again places it.
        public static bool EndHoldIfActive(float heldSeconds)
        {
            if (!s_HoldGrabMode || !IsBusy)
            {
                s_HoldGrabMode = false;
                return false;
            }
            s_HoldGrabMode = false;
            if (heldSeconds >= k_HoldReleaseThresholdSeconds || s_HoldMoveAccumDeg >= k_HoldReleaseMoveDeg)
            {
                Release();
                return true;
            }
            return false;
        }

        // One-click grab/release from a floating window's Move pill: 1st click grabs, next click anywhere releases.
        public static void ToggleGrabPanel(Transform panel, Transform head, bool isSettingsPanel = false)
        {
            if (IsResizing)
                Release();
            if (IsGrabbing)
            {
                Release();
                return;
            }
            if (head == null)
                return;
            var target = isSettingsPanel
                ? new Grabbable { Kind = TargetKind.SettingsPanel }
                : new Grabbable { Kind = TargetKind.Canvas, Transform = panel };
            if (!target.IsValid)
                return;
            s_LastClickTarget = default;
            s_LastClickTime = float.NegativeInfinity;
            StartGrab(target, head);
        }

        // One-click resize from a floating window's external corner handle:
        // 1st click starts drag-to-resize, 2nd click anywhere / on the corner finishes resizing.
        public static void ToggleResizePanel(Transform panel, Transform head, Ray? pointerRay = null)
        {
            if (IsResizing)
            {
                Release();
                return;
            }
            if (IsGrabbing)
                Release();
            if (panel == null || head == null || !panel.gameObject.activeInHierarchy)
                return;

            s_LastClickTarget = default;
            s_LastClickTime = float.NegativeInfinity;
            s_ResizePanel = panel;
            s_ResizeStartTime = Time.unscaledTime;
            var baseScale = M3Fade.GetBaseScale(panel.gameObject);
            s_ResizeStartScale = baseScale.sqrMagnitude > 1e-9f ? baseScale : panel.localScale;
            s_ResizeAccumDeg = 0f;
            s_ResizePendingDiagDeg = 0f;

            var fwd = head.forward;
            s_ResizeLastHeadYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            s_ResizeLastHeadPitch = Mathf.Asin(Mathf.Clamp(fwd.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;

            var ray = pointerRay ?? new Ray(head.position, head.forward);
            var plane = new Plane(panel.forward, panel.position);
            if (plane.Raycast(ray, out var hitDist) && hitDist > 0.1f && hitDist < 12f)
            {
                var diag = (panel.right - panel.up).normalized;
                s_ResizeStartDiagDist = Mathf.Max(0.08f, Vector3.Dot(ray.GetPoint(hitDist) - panel.position, diag));
            }
            else if (panel is RectTransform rt)
            {
                var r = rt.rect;
                s_ResizeStartDiagDist = Mathf.Max(0.08f,
                    0.5f * Mathf.Sqrt(r.width * r.width + r.height * r.height) * panel.lossyScale.x * 0.75f);
            }
            else
            {
                s_ResizeStartDiagDist = 0.25f;
            }

            WatchLink.SetGrabbing(WatchLink.GyroWindowControlEnabled);
            Debug.Log($"[WatchGrab] Resizing {panel.name} — drag to resize, click again to finish");
        }

        // Pure uniform clamp helper for corner drag resizing tests.
        public static Vector3 ComputeResizedScale(Vector3 startScale, float factor, Vector3 anchorBaseScale,
            float minMult = 0.40f, float maxMult = 2.40f)
        {
            var mult = Mathf.Clamp((startScale.x * factor) / Mathf.Max(anchorBaseScale.x, 1e-6f), minMult, maxMult);
            return anchorBaseScale * mult;
        }

        // Consumes a single pinch or screen tap to finish dragging/resizing the held window cleanly.
        public static bool TryConsumeRelease()
        {
            if (IsAdjustingDepth)
            {
                if (Time.unscaledTime - s_DepthStartTime >= k_ResizeReleaseGuardSeconds)
                {
                    Release();
                    s_LastClickTime = float.NegativeInfinity;
                    s_LastClickTarget = default;
                }
                return true;
            }
            if (IsResizing)
            {
                if (Time.unscaledTime - s_ResizeStartTime >= k_ResizeReleaseGuardSeconds)
                {
                    Release();
                    s_LastClickTime = float.NegativeInfinity;
                    s_LastClickTarget = default;
                }
                return true;
            }
            if (!IsGrabbing)
                return false;
            if (Time.unscaledTime - s_GrabStartTime >= k_ReleaseGuardSeconds)
            {
                Release();
                s_LastClickTime = float.NegativeInfinity;
                s_LastClickTarget = default;
            }
            return true;
        }

        // Called on every watch pinch before normal click routing.
        // Returns true if the pinch started a grab (2nd click of a double-click) or released the held object.
        public static bool TryHandleWatchPinch(GazePointer gaze)
        {
            if (TryConsumeRelease())
                return true;

            if (gaze == null)
                return false;

            var now = Time.unscaledTime;
            if (now - s_LastReleaseTime < k_PostReleaseCooldownSeconds)
            {
                s_LastClickTarget = default;
                s_LastClickTime = float.NegativeInfinity;
                return false;
            }
            var candidate = Resolve(gaze.Target);
            if (!candidate.IsValid)
            {
                s_LastClickTarget = default;
                s_LastClickTime = float.NegativeInfinity;
                return false;
            }

            var elapsed = now - s_LastClickTime;
            if (candidate.SameAs(s_LastClickTarget) &&
                elapsed >= k_DoubleClickMinSeconds &&
                elapsed <= k_DoubleClickMaxSeconds)
            {
                s_LastClickTarget = default;
                s_LastClickTime = float.NegativeInfinity;
                StartGrab(candidate, gaze.transform);
                return true;
            }

            s_LastClickTarget = candidate;
            s_LastClickTime = now;
            return false;
        }

        // Called once a frame from PinchInput to move the held window/object or resize the dragged corner.
        public static void Update(GazePointer gaze)
        {
            if (IsAdjustingDepth)
            {
                UpdateDepth(gaze);
                return;
            }
            if (IsResizing)
            {
                UpdateResize(gaze);
                return;
            }
            if (!IsGrabbing)
                return;

            if (!s_Held.IsValid || gaze == null)
            {
                Release();
                return;
            }

            var head = gaze.transform;
            var fwd = head.forward;
            var headYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            var headPitch = Mathf.Asin(Mathf.Clamp(fwd.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;

            float dYaw;
            float dPitch;
            if (TryGetControllerGyroDelta(out var gyro))
            {
                s_PendingYawDeg += gyro.x * Mathf.Rad2Deg * k_YawGain;
                s_PendingPitchDeg += gyro.y * Mathf.Rad2Deg * k_PitchGain;
                var alpha = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 24f);
                dYaw = s_PendingYawDeg * alpha;
                dPitch = s_PendingPitchDeg * alpha;
                s_PendingYawDeg -= dYaw;
                s_PendingPitchDeg -= dPitch;
            }
            else
            {
                s_PendingYawDeg = 0f;
                s_PendingPitchDeg = 0f;
                dYaw = Mathf.DeltaAngle(s_LastHeadYaw, headYaw);
                dPitch = headPitch - s_LastHeadPitch;
            }
            if (s_HoldGrabMode)
                s_HoldMoveAccumDeg += Mathf.Abs(dYaw) + Mathf.Abs(dPitch);

            s_LastHeadYaw = headYaw;
            s_LastHeadPitch = headPitch;

            var headPos = head.position;
            var headMoved = (headPos - s_LastHeadPosition).sqrMagnitude >= 1e-8f;
            s_LastHeadPosition = headPos;

            if (!headMoved && Mathf.Abs(dYaw) < 1e-4f && Mathf.Abs(dPitch) < 1e-4f)
                return;

            ApplyDelta(headPos, dYaw, dPitch, 0f);
        }

        static void UpdateResize(GazePointer gaze)
        {
            if (s_ResizePanel == null || !s_ResizePanel.gameObject.activeInHierarchy || gaze == null)
            {
                Release();
                return;
            }

            var head = gaze.transform;
            var fwd = head.forward;
            var headYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            var headPitch = Mathf.Asin(Mathf.Clamp(fwd.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;
            var dHeadYaw = Mathf.DeltaAngle(s_ResizeLastHeadYaw, headYaw);
            var dHeadPitch = headPitch - s_ResizeLastHeadPitch;
            s_ResizeLastHeadYaw = headYaw;
            s_ResizeLastHeadPitch = headPitch;

            if (TryGetControllerGyroDelta(out var gyro))
            {
                var dYaw = gyro.x * Mathf.Rad2Deg * k_YawGain;
                var dPitch = gyro.y * Mathf.Rad2Deg * k_PitchGain;
                if (s_HoldGrabMode)
                    s_HoldMoveAccumDeg += Mathf.Abs(dYaw) + Mathf.Abs(dPitch);
                s_ResizePendingDiagDeg += (dYaw - dPitch) * 0.70710678f;
                var alpha = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 24f);
                var step = s_ResizePendingDiagDeg * alpha;
                s_ResizePendingDiagDeg -= step;
                s_ResizeAccumDeg += step;
                var factor = Mathf.Exp(s_ResizeAccumDeg * k_ResizeDegSensitivity);
                SpatialWindowAnchor.SetUniformScale(s_ResizePanel, s_ResizeStartScale * factor);
                return;
            }
            if (s_HoldGrabMode)
                s_HoldMoveAccumDeg += Mathf.Abs(dHeadYaw) + Mathf.Abs(dHeadPitch);

            var ray = gaze.PointerRay;
            var plane = new Plane(s_ResizePanel.forward, s_ResizePanel.position);
            if (plane.Raycast(ray, out var dist) && dist > 0.1f && dist < 12f)
            {
                var diag = (s_ResizePanel.right - s_ResizePanel.up).normalized;
                var currentDiag = Vector3.Dot(ray.GetPoint(dist) - s_ResizePanel.position, diag);
                var ratio = Mathf.Clamp(currentDiag / Mathf.Max(s_ResizeStartDiagDist, 0.08f), 0.25f, 4.0f);
                var target = s_ResizeStartScale * ratio;
                var current = M3Fade.GetBaseScale(s_ResizePanel.gameObject);
                var smoothed = Vector3.Lerp(current, target, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 22f));
                SpatialWindowAnchor.SetUniformScale(s_ResizePanel, smoothed);
            }
            else
            {
                s_ResizeAccumDeg += (dHeadYaw - dHeadPitch) * 0.70710678f;
                var factor = Mathf.Exp(s_ResizeAccumDeg * k_ResizeDegSensitivity);
                SpatialWindowAnchor.SetUniformScale(s_ResizePanel, s_ResizeStartScale * factor);
            }
        }

        static void UpdateDepth(GazePointer gaze)
        {
            if (s_DepthPanel == null || !s_DepthPanel.gameObject.activeInHierarchy || gaze == null)
            {
                Release();
                return;
            }

            float newDist;
            if (TryGetControllerGyroDelta(out var gyro))
            {
                var dPitch = gyro.y * Mathf.Rad2Deg * k_PitchGain;
                if (s_HoldGrabMode)
                    s_HoldMoveAccumDeg += Mathf.Abs(dPitch);
                s_DepthPendingPitchDeg += dPitch;
                var alpha = 1f - Mathf.Exp(-Time.unscaledDeltaTime * 24f);
                var step = s_DepthPendingPitchDeg * alpha;
                s_DepthPendingPitchDeg -= step;
                s_DepthAccumPitchDeg += step;
                newDist = ComputeAdjustedDepth(s_DepthStartDistance, s_DepthAccumPitchDeg);
            }
            else
            {
                var rayDir = gaze.PointerRay.direction;
                var normDir = rayDir.sqrMagnitude > 1e-6f ? rayDir.normalized : Vector3.forward;
                var curPitch = Mathf.Asin(Mathf.Clamp(normDir.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;
                if (s_HoldGrabMode)
                    s_HoldMoveAccumDeg += Mathf.Abs(curPitch - s_DepthLastHeadPitch);
                s_DepthLastHeadPitch = curPitch;
                newDist = ComputeAdjustedDepth(s_DepthStartDistance, curPitch - s_DepthStartPitchDeg);
            }

            if (s_DepthPanel is RectTransform rt && CinemaModeController.IsCinemaPanel(rt))
            {
                CinemaModeController.SetActiveDistance(newDist);
            }
            else
            {
                var head = gaze.transform;
                var pos = head.position + s_DepthStartDirection * newDist;
                var rot = SpatialWindowAnchor.IsFloating(s_DepthPanel)
                    ? M3Theme.SphericalFacingRotation(pos, head.position)
                    : M3Theme.FacingRotation(pos, head.position);
                s_DepthPanel.SetPositionAndRotation(pos, rot);
            }
        }

        // Lets the watch crown push/pull ONLY the currently grabbed object closer or farther (never resizes).
        public static bool TryHandleRotary(float rotarySteps, Transform head)
        {
            if (!IsGrabbing || head == null)
                return false;
            if (!s_Held.IsValid)
            {
                Release();
                return false;
            }
            s_LastHeadPosition = head.position;
            ApplyDelta(head.position, 0f, 0f, rotarySteps * 0.18f);
            return true;
        }

        public static void Release()
        {
            s_HoldGrabMode = false;
            s_HoldMoveAccumDeg = 0f;
            s_SnappedNeighbor = null;
            s_SnappedSide = 0;
            if (IsAdjustingDepth)
            {
                var panel = s_DepthPanel;
                s_DepthPanel = null;
                s_DepthPendingPitchDeg = 0f;
                s_DepthAccumPitchDeg = 0f;
                s_LastReleaseTime = Time.unscaledTime;
                WatchLink.SetGrabbing(false);
                var isCinema = panel is RectTransform rt && CinemaModeController.IsCinemaPanel(rt);
                if (panel != null && !isCinema)
                    SpatialWindowAnchor.PinAtCurrentPose(panel);
            }
            if (IsResizing)
            {
                var panel = s_ResizePanel;
                s_ResizePanel = null;
                s_ResizePendingDiagDeg = 0f;
                s_ResizeAccumDeg = 0f;
                s_LastReleaseTime = Time.unscaledTime;
                WatchLink.SetGrabbing(false);
                if (panel != null)
                    Debug.Log($"[WatchGrab] Finished resizing {panel.name}");
            }
            if (!IsGrabbing)
            {
                WatchLink.SetGrabbing(false);
                return;
            }

            Debug.Log($"[WatchGrab] Released {Describe(s_Held)}");
            if (s_Held.Kind == TargetKind.SettingsPanel)
            {
                SettingsSummoner.SetWatchGrabbed(false);
            }
            else if (s_Held.Kind == TargetKind.Canvas && s_Held.Transform != null)
            {
                SpatialWindowAnchor.PinAtCurrentPose(s_Held.Transform);
            }
            else if (s_HeldBody != null)
            {
                s_HeldBody.isKinematic = s_WasKinematic;
                if (!s_WasKinematic)
                {
                    s_HeldBody.linearVelocity = Vector3.zero;
                    s_HeldBody.angularVelocity = Vector3.zero;
                }
            }

            s_Held = default;
            s_HeldBody = null;
            s_WasKinematic = false;
            s_LastReleaseTime = Time.unscaledTime;
            WatchLink.SetGrabbing(false);
        }

        static void StartGrab(Grabbable target, Transform head)
        {
            s_Held = target;
            s_SnappedNeighbor = null;
            s_SnappedSide = 0;
            s_GrabStartTime = Time.unscaledTime;
            s_LastHeadPosition = head.position;
            s_PendingYawDeg = 0f;
            s_PendingPitchDeg = 0f;
            s_HeldBody = null;
            s_WasKinematic = false;

            var fwd = head.forward;
            s_LastHeadYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
            s_LastHeadPitch = Mathf.Asin(Mathf.Clamp(fwd.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;

            if (target.Kind == TargetKind.SettingsPanel)
            {
                s_YawDeg = s_LastHeadYaw;
                s_PitchDeg = s_LastHeadPitch;
                SettingsSummoner.SetWatchGrabbed(true);
            }
            else
            {
                if (target.Kind == TargetKind.Canvas)
                    SpatialWindowAnchor.Suspend(target.Transform);

                var offset = target.Transform.position - head.position;
                s_Distance = ClampDragDistance(offset.magnitude);
                var dir = offset.sqrMagnitude > 1e-4f ? offset.normalized : head.forward;
                s_YawDeg = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                s_PitchDeg = Mathf.Asin(Mathf.Clamp(dir.y, -0.99f, 0.99f)) * Mathf.Rad2Deg;

                if (target.Kind == TargetKind.WorldObject)
                {
                    s_HeldBody = target.Transform.GetComponent<Rigidbody>();
                    if (s_HeldBody != null)
                    {
                        s_WasKinematic = s_HeldBody.isKinematic;
                        s_HeldBody.isKinematic = true;
                    }
                }
            }

            WatchLink.SetGrabbing(WatchLink.GyroWindowControlEnabled);
            Debug.Log($"[WatchGrab] Grabbed {Describe(target)} — move wrist to reposition, pinch once to release");
        }

        /// <summary>
        /// Computes the world pose of a dragged panel relative to the user's current head position
        /// so the screen stays at a constant distance while walking. Pure, for testing.
        /// </summary>
        public static Pose ComputeDraggedPose(Vector3 headPosition, float yawDeg, float pitchDeg,
            float distance, bool sphericalFacing)
        {
            var dir = Quaternion.Euler(-pitchDeg, yawDeg, 0f) * Vector3.forward;
            var pos = headPosition + dir * distance;
            var rot = sphericalFacing
                ? M3Theme.SphericalFacingRotation(pos, headPosition)
                : M3Theme.FacingRotation(pos, headPosition);
            return new Pose(pos, rot);
        }

        static void ApplyDelta(Vector3 headPosition, float dYawDeg, float dPitchDeg, float dDistMeters)
        {
            if (s_Held.Kind == TargetKind.SettingsPanel)
            {
                SettingsSummoner.ApplyWatchGrab(headPosition, dYawDeg, dPitchDeg, dDistMeters);
                return;
            }

            s_YawDeg += dYawDeg;
            s_PitchDeg = Mathf.Clamp(s_PitchDeg + dPitchDeg, -60f, 65f);
            s_Distance = ClampDragDistance(s_Distance + dDistMeters);

            if (s_Held.Kind == TargetKind.Canvas)
            {
                // Floating windows sit on a sphere facing your eyes straight-on; anchored windows stay upright (0 deg roll).
                var spherical = SpatialWindowAnchor.IsFloating(s_Held.Transform);
                var pose = ComputeDraggedPose(headPosition, s_YawDeg, s_PitchDeg, s_Distance, spherical);
                var finalPos = pose.position;
                var finalRot = pose.rotation;

                if (s_Held.Transform is RectTransform draggedRt)
                {
                    var draggedHalfW = WindowEdgeSnapRules.ComputeWorldHalfWidth(draggedRt);
                    CollectSnapCandidates(s_Held.Transform);
                    var snap = WindowEdgeSnapRules.TrySnapToNeighbor(headPosition, finalPos, draggedHalfW,
                        spherical, s_SnapCandidates, s_SnappedNeighbor, s_SnappedSide);
                    if (snap.Snapped)
                    {
                        if (!ReferenceEquals(snap.Neighbor, s_SnappedNeighbor) || snap.Side != s_SnappedSide)
                            HapticFeedback.Pulse(WindowEdgeSnapRules.k_SnapHapticMs);
                        s_SnappedNeighbor = snap.Neighbor;
                        s_SnappedSide = snap.Side;
                        finalPos = snap.Position;
                        finalRot = snap.Rotation;
                    }
                    else
                    {
                        s_SnappedNeighbor = null;
                        s_SnappedSide = 0;
                    }
                }

                s_Held.Transform.SetPositionAndRotation(finalPos, finalRot);
            }
            else if (s_Held.Kind == TargetKind.WorldObject)
            {
                var dir = Quaternion.Euler(-s_PitchDeg, s_YawDeg, 0f) * Vector3.forward;
                s_Held.Transform.position = headPosition + dir * s_Distance;
                if (Mathf.Abs(dYawDeg) > 1e-4f)
                    s_Held.Transform.Rotate(Vector3.up, dYawDeg, Space.World);
            }
        }

        static void CollectSnapCandidates(Transform exclude)
        {
            s_SnapCandidates.Clear();
            var handles = FloatingWindowHandle.All;
            for (var i = 0; i < handles.Count; i++)
            {
                var h = handles[i];
                if (h == null || h.IsSettingsPanel)
                    continue;
                var panel = h.Panel;
                if (panel == null || ReferenceEquals(panel, exclude) || !panel.gameObject.activeInHierarchy)
                    continue;
                if (SpatialWindowAnchor.IsStowed(panel))
                    continue;
                s_SnapCandidates.Add(new WindowEdgeSnapRules.WindowBoundsInfo(
                    panel,
                    panel.position,
                    WindowEdgeSnapRules.ComputeWorldHalfWidth(panel),
                    WindowEdgeSnapRules.ComputeWorldHalfHeight(panel)));
            }
        }

        static Grabbable Resolve(GameObject target)
        {
            if (target == null)
                return default;

            // Never grab the look-down/look-up bars themselves, nor UI buttons/interactive surfaces
            // (so rapid clicks on keyboard keys, scroll buttons, zoom buttons, or live screens never grab the panel).
            if (SettingsSummoner.IsLookDownTarget(target) || SettingsSummoner.IsLookUpTarget(target))
                return default;
            if (target.GetComponentInParent<Selectable>() != null ||
                target.GetComponentInParent<UnityEngine.EventSystems.IPointerClickHandler>() != null)
                return default;

            if (SettingsSummoner.IsOnPanel(target))
                return new Grabbable { Kind = TargetKind.SettingsPanel };

            var canvas = target.GetComponentInParent<GazeCanvas>();
            if (canvas != null)
            {
                if (FloatingWindowHandle.IsExcluded(canvas.transform))
                    return default;
                return new Grabbable { Kind = TargetKind.Canvas, Transform = canvas.transform };
            }

            var interactable = target.GetComponentInParent<XRGrabInteractable>();
            if (interactable != null)
                return new Grabbable { Kind = TargetKind.WorldObject, Transform = interactable.transform };

            var placed = target.GetComponentInParent<PlacedObject>();
            if (placed != null)
                return new Grabbable { Kind = TargetKind.WorldObject, Transform = placed.transform };

            return default;
        }

        static string Describe(Grabbable target) => target.Kind switch
        {
            TargetKind.SettingsPanel => "Settings Panel",
            TargetKind.Canvas => target.Transform != null ? target.Transform.name : "Canvas",
            TargetKind.WorldObject => target.Transform != null ? target.Transform.name : "Object",
            _ => "None",
        };
    }
}
