using System;
using CardboardXR.UI;
using UnityEngine;

namespace CardboardXR.Stereo
{
    // Central event hub allowing assemblies that cannot reference Hands/Demos directly to open
    // OS panels (Settings, Apps, Media, Notification Center, Shizuku onboarding) and sync badges.
    public static class SettingsPanelHub
    {
        public static event Action OpenRequested;
        public static event Action AppsRequested;
        public static event Action EnvironmentsRequested;
        public static event Action EnvironmentsToggleRequested;
        public static event Action<bool> EnvironmentsOpenChanged;
        public static event Action ReorderToggleRequested;
        public static event Action<bool> ReorderModeChanged;
        public static event Action<bool> TrashBarActiveChanged;
        public static event Action<bool> TrashHoveredChanged;
        public static event Action TrashDropRequested;
        public static event Action MediaPanelRequested;
        public static event Action NotificationCenterRequested;
        public static event Action NotificationCenterToggleRequested;
        public static event Action ControlCenterRequested;
        public static event Action ControlCenterToggleRequested;
        public static event Action ShizukuSetupRequested;
        public static event Action<int> UnreadNotificationsChanged;
        public static event Action<bool> MediaStateChanged;
        public static event Action<bool> NotificationCenterOpenChanged;
        public static event Action<bool> ControlCenterOpenChanged;
        public static event Action CleanSpaceRequested;
        public static event Action<bool> CleanConfirmOpenChanged;
        public static event Action ClearSpaceContentRequested;
        public static event Action<bool> UnlimitedPhoneAppsChanged;
        public static event Action<bool> AlwaysShowCursorChanged;
        public static event Action<bool> TravelModeChanged;
        public static event Action<bool> NightLightChanged;
        public static event Action<bool> ChromaticAberrationChanged;
        public static event Action<bool> CinemaModeChanged;
        public static event Action<bool> CoolingModeChanged;
        public static event Action<bool> ThermalAlertsEnabledChanged;
        public static event Action<bool> WindowReflectionsChanged;
        public static event Action<bool> VideoCallCameraActiveChanged;
        public static event Action CoolingConfirmRequested;
        public static event Action<Action> CoolingExitConfirmRequested;
        public static event Action<bool> CoolingConfirmOpenChanged;
        public static event Action<float> ThermalAlertRequested;
        public static event Func<bool> AppBackRequested;
        public static event Func<bool> CloseActiveAppRequested;

        const string k_UnlimitedPhoneAppsPref = "CardboardXR.UnlimitedPhoneApps";
        const string k_AlwaysShowCursorPref = "CardboardXR.AlwaysShowCursor";
        const string k_TravelModePref = "CardboardXR.TravelMode";
        const string k_NightLightPref = "CardboardXR.NightLight";
        const string k_ChromaticAberrationPref = "CardboardXR.ChromaticAberrationFix";
        const string k_ThermalAlertsPref = "CardboardXR.ThermalAlertsEnabled";
        const string k_WindowReflectionsPref = "CardboardXR.WindowReflectionsEnabled";
        static bool? s_UnlimitedPhoneApps;
        static bool? s_AlwaysShowCursor;
        static bool? s_TravelMode;
        static bool? s_NightLight;
        static bool? s_ChromaticAberrationFix;
        static bool? s_ThermalAlertsEnabled;
        static bool? s_WindowReflectionsEnabled;

        public static bool UnlimitedPhoneApps =>
            s_UnlimitedPhoneApps ??= PlayerPrefs.GetInt(k_UnlimitedPhoneAppsPref, 0) != 0;

        public static void SetUnlimitedPhoneApps(bool unlimited)
        {
            if (UnlimitedPhoneApps == unlimited)
                return;
            s_UnlimitedPhoneApps = unlimited;
            PlayerPrefs.SetInt(k_UnlimitedPhoneAppsPref, unlimited ? 1 : 0);
            PlayerPrefs.Save();
            UnlimitedPhoneAppsChanged?.Invoke(unlimited);
        }

        public static bool AlwaysShowCursor =>
            s_AlwaysShowCursor ??= PlayerPrefs.GetInt(k_AlwaysShowCursorPref, 0) != 0;

        public static void SetAlwaysShowCursor(bool alwaysVisible)
        {
            if (AlwaysShowCursor == alwaysVisible)
                return;
            s_AlwaysShowCursor = alwaysVisible;
            PlayerPrefs.SetInt(k_AlwaysShowCursorPref, alwaysVisible ? 1 : 0);
            PlayerPrefs.Save();
            AlwaysShowCursorChanged?.Invoke(alwaysVisible);
        }

        public static bool TravelMode =>
            s_TravelMode ??= PlayerPrefs.GetInt(k_TravelModePref, 0) != 0;

        public static void SetTravelMode(bool enabled)
        {
            if (TravelMode == enabled)
                return;
            s_TravelMode = enabled;
            PlayerPrefs.SetInt(k_TravelModePref, enabled ? 1 : 0);
            PlayerPrefs.Save();
            TravelModeChanged?.Invoke(enabled);
        }

        public static bool NightLightEnabled =>
            s_NightLight ??= PlayerPrefs.GetInt(k_NightLightPref, 0) != 0;

        public static void SetNightLightEnabled(bool enabled)
        {
            if (NightLightEnabled == enabled)
                return;
            s_NightLight = enabled;
            PlayerPrefs.SetInt(k_NightLightPref, enabled ? 1 : 0);
            PlayerPrefs.Save();
            NightLightChanged?.Invoke(enabled);
        }

        public static bool ChromaticAberrationFix =>
            s_ChromaticAberrationFix ??= PlayerPrefs.GetInt(k_ChromaticAberrationPref, 0) != 0;

        public static void SetChromaticAberrationFix(bool enabled)
        {
            if (ChromaticAberrationFix == enabled)
                return;
            s_ChromaticAberrationFix = enabled;
            PlayerPrefs.SetInt(k_ChromaticAberrationPref, enabled ? 1 : 0);
            PlayerPrefs.Save();
            ChromaticAberrationChanged?.Invoke(enabled);
        }

        public static void ResetChromaticAberrationCacheForTesting() => s_ChromaticAberrationFix = null;

        public static bool ThermalAlertsEnabled =>
            s_ThermalAlertsEnabled ??= PlayerPrefs.GetInt(k_ThermalAlertsPref, 1) != 0;

        public static void SetThermalAlertsEnabled(bool enabled)
        {
            if (ThermalAlertsEnabled == enabled)
                return;
            s_ThermalAlertsEnabled = enabled;
            PlayerPrefs.SetInt(k_ThermalAlertsPref, enabled ? 1 : 0);
            PlayerPrefs.Save();
            ThermalAlertsEnabledChanged?.Invoke(enabled);
        }

        public static void ResetThermalAlertsCacheForTesting() => s_ThermalAlertsEnabled = null;

        public static bool WindowReflectionsEnabled
        {
            get
            {
                if (!s_WindowReflectionsEnabled.HasValue)
                {
                    var loaded = PlayerPrefs.GetInt(k_WindowReflectionsPref, 1) != 0;
                    s_WindowReflectionsEnabled = loaded;
                    M3Assets.SetWindowReflectionsEnabled(loaded);
                }
                return s_WindowReflectionsEnabled.Value;
            }
        }

        public static void SetWindowReflectionsEnabled(bool enabled)
        {
            var current = WindowReflectionsEnabled;
            M3Assets.SetWindowReflectionsEnabled(enabled);
            if (current == enabled)
                return;
            s_WindowReflectionsEnabled = enabled;
            PlayerPrefs.SetInt(k_WindowReflectionsPref, enabled ? 1 : 0);
            PlayerPrefs.Save();
            WindowReflectionsChanged?.Invoke(enabled);
        }

        public static void ResetWindowReflectionsCacheForTesting() => s_WindowReflectionsEnabled = null;

        public static bool IsEnvironmentsOpen { get; private set; }
        public static bool IsReorderMode { get; private set; }
        public static bool IsTrashBarActive { get; private set; }
        public static bool IsTrashHovered { get; private set; }
        public static int UnreadNotificationCount { get; private set; }
        public static bool IsMediaPlaying { get; private set; }
        public static bool IsNotificationCenterOpen { get; private set; }
        public static bool IsControlCenterOpen { get; private set; }
        public static bool IsCleanConfirmOpen { get; private set; }
        public static bool CoolingMode { get; private set; }
        public static bool VideoCallCameraActive { get; private set; }
        public static bool IsCameraPausedForExternalApp => CoolingMode || VideoCallCameraActive;
        public static bool IsCoolingConfirmOpen { get; private set; }
        public static bool IsCinemaMode { get; private set; }
        public static bool HasFocusOverlayYaw { get; set; }
        public static float FocusOverlayYaw { get; set; }
        public static bool HasEnvironmentsHandler => EnvironmentsToggleRequested != null || EnvironmentsRequested != null;
        public static bool HasCoolingConfirmHandler => CoolingConfirmRequested != null;
        public static bool HasCoolingExitConfirmHandler => CoolingExitConfirmRequested != null;

        public static void Open() => OpenRequested?.Invoke();

        public static void OpenApps()
        {
            if (AppsRequested != null)
                AppsRequested.Invoke();
            else
                OpenRequested?.Invoke();
        }

        public static void OpenEnvironments()
        {
            if (EnvironmentsRequested != null)
                EnvironmentsRequested.Invoke();
            else
                OpenRequested?.Invoke();
        }

        public static void ToggleEnvironments()
        {
            if (EnvironmentsToggleRequested != null)
                EnvironmentsToggleRequested.Invoke();
            else
                OpenEnvironments();
        }

        public static void NotifyEnvironmentsOpen(bool open)
        {
            if (IsEnvironmentsOpen == open)
                return;
            IsEnvironmentsOpen = open;
            EnvironmentsOpenChanged?.Invoke(open);
        }

        public static void ToggleReorder() => ReorderToggleRequested?.Invoke();

        public static void NotifyReorderMode(bool active)
        {
            if (IsReorderMode == active)
                return;
            IsReorderMode = active;
            ReorderModeChanged?.Invoke(active);
        }

        public static void NotifyTrashBarActive(bool active)
        {
            if (IsTrashBarActive == active)
                return;
            IsTrashBarActive = active;
            if (!active && IsTrashHovered)
            {
                IsTrashHovered = false;
                TrashHoveredChanged?.Invoke(false);
            }
            TrashBarActiveChanged?.Invoke(active);
        }

        public static void NotifyTrashHovered(bool hovered)
        {
            if (IsTrashHovered == hovered)
                return;
            IsTrashHovered = hovered;
            TrashHoveredChanged?.Invoke(hovered);
        }

        public static void RequestTrashDrop() => TrashDropRequested?.Invoke();

        public static void OpenMediaPanel() => MediaPanelRequested?.Invoke();

        public static void OpenNotificationCenter() => NotificationCenterRequested?.Invoke();

        public static void ToggleNotificationCenter()
        {
            if (NotificationCenterToggleRequested != null)
                NotificationCenterToggleRequested.Invoke();
            else
                NotificationCenterRequested?.Invoke();
        }

        public static void NotifyNotificationCenterOpen(bool open)
        {
            if (IsNotificationCenterOpen == open)
                return;
            IsNotificationCenterOpen = open;
            NotificationCenterOpenChanged?.Invoke(open);
        }

        public static void OpenControlCenter() => ControlCenterRequested?.Invoke();

        public static void ToggleControlCenter()
        {
            if (ControlCenterToggleRequested != null)
                ControlCenterToggleRequested.Invoke();
            else
                ControlCenterRequested?.Invoke();
        }

        public static void NotifyControlCenterOpen(bool open)
        {
            if (IsControlCenterOpen == open)
                return;
            IsControlCenterOpen = open;
            ControlCenterOpenChanged?.Invoke(open);
        }

        public static void OpenShizukuSetup() => ShizukuSetupRequested?.Invoke();

        public static void RequestCleanSpace() => CleanSpaceRequested?.Invoke();

        public static void NotifyCleanConfirmOpen(bool open)
        {
            if (IsCleanConfirmOpen == open)
                return;
            IsCleanConfirmOpen = open;
            CleanConfirmOpenChanged?.Invoke(open);
        }

        public static void SetCoolingMode(bool enabled)
        {
            if (CoolingMode == enabled)
                return;
            CoolingMode = enabled;
            CoolingModeChanged?.Invoke(enabled);
        }

        public static void SetVideoCallCameraActive(bool active)
        {
            if (VideoCallCameraActive == active)
                return;
            VideoCallCameraActive = active;
            VideoCallCameraActiveChanged?.Invoke(active);
        }

        public static void RequestCoolingConfirm() => CoolingConfirmRequested?.Invoke();

        public static void RequestCoolingExitConfirm(Action onConfirmed = null) =>
            CoolingExitConfirmRequested?.Invoke(onConfirmed);

        public static void NotifyCoolingConfirmOpen(bool open)
        {
            if (IsCoolingConfirmOpen == open)
                return;
            IsCoolingConfirmOpen = open;
            CoolingConfirmOpenChanged?.Invoke(open);
        }

        public static void RequestThermalAlert(float tempCelsius) => ThermalAlertRequested?.Invoke(tempCelsius);

        public static void NotifyCinemaMode(bool active)
        {
            if (IsCinemaMode == active)
                return;
            IsCinemaMode = active;
            CinemaModeChanged?.Invoke(active);
        }

        public static void BroadcastClearSpaceContent() => ClearSpaceContentRequested?.Invoke();

        public static bool RequestAppBack() => InvokeFirstHandled(AppBackRequested);

        public static bool RequestCloseActiveApp() => InvokeFirstHandled(CloseActiveAppRequested);

        static bool InvokeFirstHandled(Func<bool> evt)
        {
            if (evt == null)
                return false;
            var list = evt.GetInvocationList();
            for (var i = list.Length - 1; i >= 0; i--)
            {
                if (list[i] is Func<bool> fn && fn())
                    return true;
            }
            return false;
        }

        public static void NotifyUnreadNotifications(int count)
        {
            var clamped = Math.Max(0, count);
            if (UnreadNotificationCount == clamped)
                return;
            UnreadNotificationCount = clamped;
            UnreadNotificationsChanged?.Invoke(clamped);
        }

        public static void NotifyMediaPlaying(bool playing)
        {
            if (IsMediaPlaying == playing)
                return;
            IsMediaPlaying = playing;
            MediaStateChanged?.Invoke(playing);
        }
    }
}
