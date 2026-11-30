using System.Collections.Generic;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Hands
{
    // Coordinates "Modalità Cinema" for any spatial floating screen window:
    //   1. Smoothly flies the window out to 3.50 m while expanding it into a giant concave curved maxiscreen.
    //   2. Stays completely stationary while looking anywhere inside the curved screen, and orbits smoothly only once gaze exits the screen (plus recenters after 6 s idle).
    //   3. Hides all other active floating windows, lowers Dynamic Pill opacity to 15%, and hides the cursor while idle.
    //   4. Gradually darkens surrounding Passthrough & EnvironmentDome like theater lights dimming.
    public static class CinemaModeController
    {
        public const float k_CinemaDistanceMeters = 3.50f;
        public const float k_MinCinemaDistanceMeters = 1.25f;
        public const float k_MaxCinemaDistanceMeters = 6.00f;
        public const float k_CinemaTargetWidthMeters = 3.20f;
        public const float k_CinemaMaxHeightMeters = 2.05f;
        public const float k_FlightDurationSeconds = 0.78f;
        public const float k_LightsDimDurationSeconds = 1.40f;
        public const float k_InactivityRecenterSeconds = 6.0f;
        public const float k_CursorWakeAngleDeg = 4.5f;
        public const float k_FollowDeadzoneYawDeg = 14.0f;
        public const float k_FollowDeadzonePitchDeg = 10.0f;
        public const float k_ScreenEdgeMarginYawDeg = 3.0f;
        public const float k_ScreenEdgeMarginPitchDeg = 3.5f;
        public const float k_FollowSettledDeg = 1.5f;
        public const float k_FollowSmoothRate = 4.2f;
        public const float k_RecenterSmoothRate = 5.0f;

        static RectTransform s_ActivePanel;
        static Transform s_Head;
        static bool s_IsCinemaActive;
        static bool s_TransitioningOut;
        static bool s_FlightPinned;
        static bool s_Following;

        static float s_CinemaDistance = k_CinemaDistanceMeters;
        static float s_CinemaYawDeg;
        static float s_CinemaPitchDeg;
        static float s_InactivitySeconds;
        static bool s_IsIdle;
        static Vector3 s_LastActivityRayDir = Vector3.forward;
        static bool s_HasActivityRayDir;
        static bool s_TriggerSubscribed;

        static Vector3 s_StartPos;
        static Quaternion s_StartRot = Quaternion.identity;
        static Vector3 s_StartScale = Vector3.one;

        static Vector3 s_TargetPos;
        static Quaternion s_TargetRot = Quaternion.identity;
        static Vector3 s_TargetScale = Vector3.one;

        static Vector3 s_SavedPos;
        static Quaternion s_SavedRot = Quaternion.identity;
        static Vector3 s_SavedScale = Vector3.one;
        static bool s_SavedWasFloating;

        static float s_FlightProgress;
        static float s_DimProgress;

        static readonly List<GameObject> s_HiddenOthers = new();
        static readonly List<CurvedScreenMeshEffect> s_CurvedEffects = new();
        static readonly List<VisionSurfaceEffect> s_SuppressedReflections = new();

        public static bool IsActive => s_IsCinemaActive;
        public static RectTransform ActivePanel => s_IsCinemaActive ? s_ActivePanel : null;
        public static float CurrentFlightProgress => s_FlightProgress;
        public static float CurrentDimProgress => s_DimProgress;
        public static bool IsIdle => s_IsCinemaActive && s_IsIdle;
        public static bool ShouldSuppressCursor => s_IsCinemaActive && s_IsIdle;
        public static float CurrentDistanceMeters => s_CinemaDistance;
        public static float InactivitySeconds => s_InactivitySeconds;

        static void OnAnyTriggerDown() => NotifyUserInteraction();

        public static void NotifyUserInteraction()
        {
            if (!s_IsCinemaActive)
                return;
            s_InactivitySeconds = 0f;
            s_IsIdle = false;
            s_HasActivityRayDir = false;
        }

        public static void SetActiveDistance(float distanceMeters)
        {
            if (!s_IsCinemaActive || s_ActivePanel == null)
                return;
            s_CinemaDistance = Mathf.Clamp(distanceMeters, k_MinCinemaDistanceMeters, k_MaxCinemaDistanceMeters);
            s_Following = false;
            NotifyUserInteraction();
            ApplyActiveCinemaOrbitPose(s_Head);
        }

        // Computes angular half-extents of the active curved cinema screen (accounting for cylindrical
        // wrap-around radius = distanceMeters and attached top/bottom/side chrome margin) so the screen
        // stays completely still while the cursor explores any part of the screen up to its outer edges.
        public static void ComputeScreenFollowDeadzone(RectTransform panel, float distanceMeters,
            out float deadzoneYawDeg, out float deadzonePitchDeg)
        {
            var safeDist = Mathf.Max(0.5f, distanceMeters);
            if (panel == null)
            {
                deadzoneYawDeg = k_FollowDeadzoneYawDeg;
                deadzonePitchDeg = k_FollowDeadzonePitchDeg;
                return;
            }

            var r = panel.rect;
            var wDp = r.width > 0.01f ? r.width : panel.sizeDelta.x;
            var hDp = r.height > 0.01f ? r.height : panel.sizeDelta.y;
            var scaleX = Mathf.Abs(panel.lossyScale.x);
            var scaleY = Mathf.Abs(panel.lossyScale.y);
            var halfW = Mathf.Max(0.1f, wDp * 0.5f * scaleX);
            var halfH = Mathf.Max(0.1f, hDp * 0.5f * scaleY);

            // Account for curved cylindrical wrapping (radius = safeDist brings horizontal edges closer in Z).
            var sinYaw = Mathf.Clamp(halfW / safeDist, 0f, 0.98f);
            var screenHalfYawDeg = Mathf.Asin(sinYaw) * Mathf.Rad2Deg;
            var screenHalfPitchDeg = Mathf.Atan2(halfH, safeDist) * Mathf.Rad2Deg;

            deadzoneYawDeg = Mathf.Clamp(screenHalfYawDeg + k_ScreenEdgeMarginYawDeg, k_FollowDeadzoneYawDeg, 78f);
            deadzonePitchDeg = Mathf.Clamp(screenHalfPitchDeg + k_ScreenEdgeMarginPitchDeg, k_FollowDeadzonePitchDeg, 52f);
        }

        public static bool IsCinemaPanel(RectTransform panel) =>
            s_IsCinemaActive && panel != null && ReferenceEquals(s_ActivePanel, panel);

        public static Vector3 ComputeCinemaTargetScale(RectTransform panel,
            float targetWidthMeters = k_CinemaTargetWidthMeters,
            float maxHeightMeters = k_CinemaMaxHeightMeters)
        {
            if (panel == null)
                return Vector3.one;
            var rect = panel.rect;
            var wDp = rect.width > 0.01f ? rect.width : panel.sizeDelta.x;
            var hDp = rect.height > 0.01f ? rect.height : panel.sizeDelta.y;
            wDp = Mathf.Max(100f, wDp);
            hDp = Mathf.Max(100f, hDp);

            var unitByWidth = targetWidthMeters / wDp;
            var unitByHeight = maxHeightMeters / hDp;
            var unit = Mathf.Min(unitByWidth, unitByHeight);
            return new Vector3(unit, unit, unit);
        }

        public static Pose ComputeCinemaTargetPose(Transform head, float distanceMeters = k_CinemaDistanceMeters)
        {
            var headPos = head != null ? head.position : Vector3.zero;
            var forwardFlat = head != null ? Vector3.ProjectOnPlane(head.forward, Vector3.up) : Vector3.forward;
            if (forwardFlat.sqrMagnitude < 1e-4f)
                forwardFlat = Vector3.forward;
            var dir = forwardFlat.normalized;
            var pos = headPos + dir * Mathf.Max(1.0f, distanceMeters);
            var rot = M3Theme.FacingRotation(pos, headPos);
            return new Pose(pos, rot);
        }

        public static void Toggle(RectTransform panel, Transform head)
        {
            if (panel == null)
                return;
            if (IsCinemaPanel(panel))
                Exit(immediate: false);
            else
                Enter(panel, head, immediate: false);
        }

        public static void Enter(RectTransform panel, Transform head, bool immediate = false)
        {
            if (panel == null)
                return;
            if (s_IsCinemaActive && !ReferenceEquals(s_ActivePanel, panel))
                Exit(immediate: true);
            else if (s_TransitioningOut && !ReferenceEquals(s_ActivePanel, panel))
                FinalizeExitImmediate();

            if (!s_IsCinemaActive && !s_TransitioningOut)
            {
                s_SavedPos = panel.position;
                s_SavedRot = panel.rotation;
                var baseScale = M3Fade.GetBaseScale(panel.gameObject);
                s_SavedScale = baseScale.sqrMagnitude > 1e-9f ? baseScale : panel.localScale;
                s_SavedWasFloating = SpatialWindowAnchor.IsFloating(panel);
            }

            WatchGrabController.Release();
            if (SpatialWindowAnchor.IsFloating(panel))
                SpatialWindowAnchor.SetFloating(panel, false, head);
            SpatialWindowAnchor.Suspend(panel);

            s_ActivePanel = panel;
            s_Head = head;
            s_IsCinemaActive = true;
            s_TransitioningOut = false;
            s_FlightPinned = false;
            s_Following = false;

            s_StartPos = panel.position;
            s_StartRot = panel.rotation;
            s_StartScale = panel.localScale;
            SpatialWindowVisuals.SetCinemaPanel(panel);
            SpatialWindowVisuals.ResetPerspectiveScale(panel);
            panel.localScale = s_StartScale;
            M3Fade.SetBaseScale(panel.gameObject, s_StartScale);

            var targetPose = ComputeCinemaTargetPose(head, k_CinemaDistanceMeters);
            s_TargetPos = targetPose.position;
            s_TargetRot = targetPose.rotation;
            s_TargetScale = ComputeCinemaTargetScale(panel);

            s_CinemaDistance = k_CinemaDistanceMeters;
            var headPos = head != null ? head.position : Vector3.zero;
            var toTarget = targetPose.position - headPos;
            var dirTarget = toTarget.sqrMagnitude > 1e-6f ? toTarget.normalized : Vector3.forward;
            s_CinemaYawDeg = Mathf.Atan2(dirTarget.x, dirTarget.z) * Mathf.Rad2Deg;
            s_CinemaPitchDeg = Mathf.Asin(Mathf.Clamp(dirTarget.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;
            s_InactivitySeconds = 0f;
            s_IsIdle = false;
            s_HasActivityRayDir = false;
            if (!s_TriggerSubscribed)
            {
                GazePointer.AnyTriggerDown += OnAnyTriggerDown;
                s_TriggerSubscribed = true;
            }

            HideOtherFloatingWindows(panel);
            AttachCurvedEffects(panel);
            SuppressCinemaReflections(panel);
            SettingsPanelHub.NotifyCinemaMode(true);

            if (immediate)
            {
                s_FlightProgress = 1f;
                s_DimProgress = 1f;
                ApplyCinemaTransform(1f, 1f);
                s_FlightPinned = true;
                SpatialWindowAnchor.SyncBaseScale(s_ActivePanel);
            }
            else
            {
                s_FlightProgress = 0f;
            }
        }

        public static void Exit(bool immediate = false)
        {
            if (!s_IsCinemaActive && !s_TransitioningOut)
                return;

            s_IsCinemaActive = false;
            SettingsPanelHub.NotifyCinemaMode(false);
            RestoreHiddenWindows();

            if (s_ActivePanel == null || immediate)
            {
                FinalizeExitImmediate();
                return;
            }

            s_TransitioningOut = true;
            s_FlightPinned = false;
            s_Following = false;
            SpatialWindowAnchor.Suspend(s_ActivePanel);
            s_StartPos = s_ActivePanel.position;
            s_StartRot = s_ActivePanel.rotation;
            s_StartScale = s_ActivePanel.localScale;
            var restorePose = ComputeRestorePose(s_Head, s_SavedPos, s_SavedRot);
            s_TargetPos = restorePose.position;
            s_TargetRot = restorePose.rotation;
            s_TargetScale = s_SavedScale;
            s_FlightProgress = 0f;
        }

        public static void Tick(float dt, GazePointer gaze = null)
        {
            if (!s_IsCinemaActive && !s_TransitioningOut)
                return;

            if (s_ActivePanel == null || !s_ActivePanel.gameObject.activeInHierarchy)
            {
                Exit(immediate: true);
                return;
            }

            var safeDt = Mathf.Max(0f, dt);
            var flightStep = safeDt / Mathf.Max(0.05f, k_FlightDurationSeconds);
            var dimStep = safeDt / Mathf.Max(0.05f, k_LightsDimDurationSeconds);

            if (s_IsCinemaActive)
            {
                if (gaze != null)
                    s_Head = gaze.transform;

                if (s_FlightProgress < 1f)
                {
                    s_FlightProgress = Mathf.MoveTowards(s_FlightProgress, 1f, flightStep);
                    var eased = 1f - Mathf.Pow(1f - s_FlightProgress, 3f);
                    ApplyCinemaTransform(eased, eased);
                    if (s_FlightProgress >= 1f && !s_FlightPinned)
                    {
                        s_FlightPinned = true;
                        SpatialWindowAnchor.SyncBaseScale(s_ActivePanel);
                    }
                }
                else
                {
                    UpdateActiveCinemaFollowAndIdle(safeDt, gaze);
                }

                if (s_DimProgress < 1f)
                {
                    s_DimProgress = Mathf.MoveTowards(s_DimProgress, 1f, dimStep);
                    var smoothDim = s_DimProgress * s_DimProgress * (3f - 2f * s_DimProgress);
                    SpatialFocusBackdrop.SetCinemaDimAmount(smoothDim);
                }
            }
            else if (s_TransitioningOut)
            {
                s_FlightProgress = Mathf.MoveTowards(s_FlightProgress, 1f, flightStep);
                var eased = 1f - Mathf.Pow(1f - s_FlightProgress, 3f);
                ApplyCinemaTransform(eased, 1f - eased);

                if (s_DimProgress > 0f)
                {
                    s_DimProgress = Mathf.MoveTowards(s_DimProgress, 0f, dimStep * 1.6f);
                    var smoothDim = s_DimProgress * s_DimProgress * (3f - 2f * s_DimProgress);
                    SpatialFocusBackdrop.SetCinemaDimAmount(smoothDim);
                }

                if (s_FlightProgress >= 1f && s_DimProgress <= 0.001f)
                    FinalizeExitImmediate();
            }
        }

        static void UpdateActiveCinemaFollowAndIdle(float dt, GazePointer gaze)
        {
            var head = gaze != null ? gaze.transform : s_Head;
            var rayDir = gaze != null
                ? gaze.PointerRay.direction.normalized
                : (head != null && head.forward.sqrMagnitude > 1e-6f ? head.forward.normalized : Vector3.forward);

            if (WatchGrabController.IsBusy)
            {
                s_InactivitySeconds = 0f;
                s_IsIdle = false;
                s_LastActivityRayDir = rayDir;
                s_HasActivityRayDir = true;
            }
            else if (!s_HasActivityRayDir)
            {
                s_LastActivityRayDir = rayDir;
                s_HasActivityRayDir = true;
            }
            else if (Vector3.Angle(rayDir, s_LastActivityRayDir) >= k_CursorWakeAngleDeg)
            {
                s_InactivitySeconds = 0f;
                s_IsIdle = false;
                s_LastActivityRayDir = rayDir;
            }
            else
            {
                s_InactivitySeconds += dt;
                if (s_InactivitySeconds >= k_InactivityRecenterSeconds && !s_IsIdle)
                {
                    s_IsIdle = true;
                    s_LastActivityRayDir = rayDir;
                }
            }

            if (head == null)
                return;

            if (WatchGrabController.IsHolding(s_ActivePanel))
            {
                s_Following = false;
                var heldOffset = s_ActivePanel.position - head.position;
                if (heldOffset.sqrMagnitude > 1e-4f)
                {
                    s_CinemaDistance = Mathf.Clamp(heldOffset.magnitude, k_MinCinemaDistanceMeters, k_MaxCinemaDistanceMeters);
                    var d = heldOffset.normalized;
                    s_CinemaYawDeg = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                    s_CinemaPitchDeg = Mathf.Asin(Mathf.Clamp(d.y, -0.95f, 0.95f)) * Mathf.Rad2Deg;
                }
                return;
            }

            var headFwd = head.forward.sqrMagnitude > 1e-6f ? head.forward.normalized : Vector3.forward;
            var headYaw = Mathf.Atan2(headFwd.x, headFwd.z) * Mathf.Rad2Deg;
            var headPitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(headFwd.y, -0.92f, 0.92f)) * Mathf.Rad2Deg, -55f, 65f);

            var gazeTarget = gaze != null ? gaze.Target : null;
            var isCursorOnScreen = gazeTarget != null && s_ActivePanel != null && gazeTarget.transform.IsChildOf(s_ActivePanel);
            var isSystemOverlayActive =
                SettingsSummoner.IsPanelOpen ||
                SettingsPanelHub.IsControlCenterOpen ||
                SettingsPanelHub.IsNotificationCenterOpen ||
                SettingsPanelHub.IsCleanConfirmOpen ||
                SettingsPanelHub.IsCoolingConfirmOpen ||
                SettingsSummoner.IsLookUpTarget(gazeTarget) ||
                SettingsSummoner.IsLookDownTarget(gazeTarget);

            ComputeScreenFollowDeadzone(s_ActivePanel, s_CinemaDistance, out var deadzoneYaw, out var deadzonePitch);

            if (isSystemOverlayActive)
            {
                s_Following = false;
            }
            else if (s_IsIdle)
            {
                s_Following = false;
                var alpha = 1f - Mathf.Exp(-dt * k_RecenterSmoothRate);
                s_CinemaYawDeg = Mathf.LerpAngle(s_CinemaYawDeg, headYaw, alpha);
                s_CinemaPitchDeg = Mathf.Lerp(s_CinemaPitchDeg, headPitch, alpha);
            }
            else
            {
                var yawDiff = Mathf.DeltaAngle(s_CinemaYawDeg, headYaw);
                var pitchDiff = headPitch - s_CinemaPitchDeg;
                var outsideScreen = !isCursorOnScreen &&
                    (Mathf.Abs(yawDiff) > deadzoneYaw || Mathf.Abs(pitchDiff) > deadzonePitch);

                if (!s_Following && outsideScreen)
                    s_Following = true;

                if (s_Following)
                {
                    var alpha = 1f - Mathf.Exp(-dt * k_FollowSmoothRate);
                    s_CinemaYawDeg = Mathf.LerpAngle(s_CinemaYawDeg, headYaw, alpha);
                    s_CinemaPitchDeg = Mathf.Lerp(s_CinemaPitchDeg, headPitch, alpha);
                    if (Mathf.Abs(Mathf.DeltaAngle(s_CinemaYawDeg, headYaw)) <= k_FollowSettledDeg &&
                        Mathf.Abs(headPitch - s_CinemaPitchDeg) <= k_FollowSettledDeg)
                    {
                        s_Following = false;
                    }
                }
            }

            ApplyActiveCinemaOrbitPose(head);
        }

        static void ApplyActiveCinemaOrbitPose(Transform head)
        {
            if (s_ActivePanel == null)
                return;
            var headPos = head != null ? head.position : Vector3.zero;
            var dir = Quaternion.Euler(-s_CinemaPitchDeg, s_CinemaYawDeg, 0f) * Vector3.forward;
            var pos = headPos + dir * s_CinemaDistance;
            var rot = M3Theme.SphericalFacingRotation(pos, headPos);
            s_ActivePanel.SetPositionAndRotation(pos, rot);
            var radiusLocal = s_CinemaDistance / Mathf.Max(1e-4f, s_ActivePanel.localScale.x);
            ApplyCurvature(1f, radiusLocal);
        }

        static Pose ComputeRestorePose(Transform head, Vector3 savedPos, Quaternion savedRot)
        {
            if (head == null)
                return new Pose(savedPos, savedRot);
            var toSaved = savedPos - head.position;
            var dist = toSaved.magnitude;
            var headFwdFlat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            var toSavedFlat = Vector3.ProjectOnPlane(toSaved, Vector3.up);
            var yawOff = headFwdFlat.sqrMagnitude > 1e-4f && toSavedFlat.sqrMagnitude > 1e-4f
                ? Vector3.Angle(headFwdFlat.normalized, toSavedFlat.normalized)
                : 0f;
            if (dist >= 0.85f && dist <= 2.25f && yawOff <= 28f)
                return new Pose(savedPos, savedRot);

            var fwd = headFwdFlat.sqrMagnitude > 1e-4f ? headFwdFlat.normalized : Vector3.forward;
            var restoreDist = Mathf.Clamp(dist, 1.45f, 1.75f);
            var restorePos = new Vector3(
                head.position.x + fwd.x * restoreDist,
                Mathf.Clamp(savedPos.y, head.position.y - 0.35f, head.position.y + 0.35f),
                head.position.z + fwd.z * restoreDist);
            return new Pose(restorePos, M3Theme.FacingRotation(restorePos, head.position));
        }

        static void ApplyCinemaTransform(float moveT, float curveT)
        {
            if (s_ActivePanel == null)
                return;
            var pos = Vector3.LerpUnclamped(s_StartPos, s_TargetPos, moveT);
            var rot = Quaternion.SlerpUnclamped(s_StartRot, s_TargetRot, moveT);
            var scale = Vector3.LerpUnclamped(s_StartScale, s_TargetScale, moveT);
            s_ActivePanel.SetPositionAndRotation(pos, rot);
            M3Fade.SetPerspectiveScale(s_ActivePanel.gameObject, 1f);
            s_ActivePanel.localScale = scale;
            M3Fade.SetBaseScale(s_ActivePanel.gameObject, scale);

            var radiusLocal = Mathf.Lerp(k_CinemaDistanceMeters, s_CinemaDistance, moveT) / Mathf.Max(1e-4f, scale.x);
            ApplyCurvature(curveT, radiusLocal);
        }

        static void FinalizeExitImmediate()
        {
            var panel = s_ActivePanel;
            var head = s_Head;
            var restorePose = ComputeRestorePose(head, s_SavedPos, s_SavedRot);
            s_ActivePanel = null;
            s_IsCinemaActive = false;
            s_TransitioningOut = false;
            s_FlightPinned = false;
            s_Following = false;
            s_FlightProgress = 0f;
            s_DimProgress = 0f;
            s_IsIdle = false;
            s_InactivitySeconds = 0f;
            s_HasActivityRayDir = false;
            s_CinemaDistance = k_CinemaDistanceMeters;
            if (s_TriggerSubscribed)
            {
                GazePointer.AnyTriggerDown -= OnAnyTriggerDown;
                s_TriggerSubscribed = false;
            }

            SpatialWindowVisuals.SetCinemaPanel(null);
            SpatialFocusBackdrop.SetCinemaDimAmount(0f);
            SettingsPanelHub.NotifyCinemaMode(false);
            RestoreHiddenWindows();
            RemoveCurvedEffects(panel);
            RestoreCinemaReflections();

            if (panel != null)
            {
                panel.SetPositionAndRotation(restorePose.position, restorePose.rotation);
                SpatialWindowVisuals.ResetPerspectiveScale(panel);
                panel.localScale = s_SavedScale;
                M3Fade.SetBaseScale(panel.gameObject, s_SavedScale);
                SpatialWindowAnchor.SyncBaseScale(panel);
                if (s_SavedWasFloating)
                    SpatialWindowAnchor.SetFloating(panel, true, head);
                else
                    SpatialWindowAnchor.PinAtCurrentPose(panel);
            }
            s_Head = null;
        }

        static void HideOtherFloatingWindows(RectTransform activePanel)
        {
            s_HiddenOthers.Clear();
            var handles = FloatingWindowHandle.All;
            for (var i = 0; i < handles.Count; i++)
            {
                var h = handles[i];
                if (h == null || h.IsSettingsPanel)
                    continue;
                var panel = h.Panel;
                if (panel == null || ReferenceEquals(panel, activePanel))
                    continue;
                if (!panel.gameObject.activeSelf)
                    continue;
                s_HiddenOthers.Add(panel.gameObject);
                panel.gameObject.SetActive(false);
            }
        }

        static void RestoreHiddenWindows()
        {
            for (var i = 0; i < s_HiddenOthers.Count; i++)
            {
                var go = s_HiddenOthers[i];
                if (go != null)
                    go.SetActive(true);
            }
            s_HiddenOthers.Clear();
        }

        static void AttachCurvedEffects(RectTransform panel)
        {
            RemoveCurvedEffects(panel);
            if (panel == null)
                return;
            var graphics = panel.GetComponentsInChildren<Graphic>(true);
            for (var i = 0; i < graphics.Length; i++)
            {
                var g = graphics[i];
                if (g == null || IsExcludedChromeTransform(g.transform, panel))
                    continue;
                var fx = g.GetComponent<CurvedScreenMeshEffect>();
                if (fx == null)
                    fx = g.gameObject.AddComponent<CurvedScreenMeshEffect>();
                fx.ReferencePanel = panel;
                fx.CurvatureAmount = 0f;
                s_CurvedEffects.Add(fx);
            }
        }

        static void ApplyCurvature(float curve01, float radiusLocal)
        {
            var clamped = Mathf.Clamp01(curve01);
            for (var i = 0; i < s_CurvedEffects.Count; i++)
            {
                var fx = s_CurvedEffects[i];
                if (fx == null)
                    continue;
                fx.RadiusLocal = radiusLocal;
                fx.CurvatureAmount = clamped;
            }
            FloatingWindowHandle.ApplyCinemaCurvature(s_ActivePanel, clamped, radiusLocal);
        }

        static void RemoveCurvedEffects(RectTransform panel)
        {
            FloatingWindowHandle.ApplyCinemaCurvature(panel, 0f, 1000f);
            for (var i = 0; i < s_CurvedEffects.Count; i++)
            {
                var fx = s_CurvedEffects[i];
                if (fx == null)
                    continue;
                fx.CurvatureAmount = 0f;
                if (Application.isPlaying)
                    Object.Destroy(fx);
                else
                    Object.DestroyImmediate(fx);
            }
            s_CurvedEffects.Clear();
        }

        static bool IsCurvedChromeTarget(Transform t, Transform rootPanel)
        {
            if (t == null || t == rootPanel)
                return false;
            if (t.name == "Top Ornament" && t.parent == rootPanel)
                return true;
            if (t.name == "Grab Pill")
                return true;
            return false;
        }

        static bool IsExcludedChromeTransform(Transform t, Transform rootPanel)
        {
            if (IsCurvedChromeTarget(t, rootPanel))
                return false;
            while (t != null && t != rootPanel)
            {
                var n = t.name;
                if (n == "Window Floating Handle" ||
                    n == "Window Resize Corner" ||
                    n == "Window Depth Handle" ||
                    n == "Top Ornament" ||
                    n == "Top Cinema Pill")
                    return true;
                t = t.parent;
            }
            return false;
        }

        static void SuppressCinemaReflections(RectTransform panel)
        {
            RestoreCinemaReflections();
            if (panel == null)
                return;
            var effects = panel.GetComponentsInChildren<VisionSurfaceEffect>(true);
            for (var i = 0; i < effects.Length; i++)
            {
                var fx = effects[i];
                if (fx == null)
                    continue;
                fx.SuppressReflection = true;
                s_SuppressedReflections.Add(fx);
            }
        }

        static void RestoreCinemaReflections()
        {
            for (var i = 0; i < s_SuppressedReflections.Count; i++)
            {
                var fx = s_SuppressedReflections[i];
                if (fx != null)
                    fx.SuppressReflection = false;
            }
            s_SuppressedReflections.Clear();
        }
    }
}
