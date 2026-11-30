using System;
using UnityEngine;

namespace CardboardXR.Stereo
{
    // Triggers subtle tactile micro-vibrations on Android (e.g. 8 ms magnetic snap feedback).
    public static class HapticFeedback
    {
        public static Action<int> OnPulseForTesting;

        public static void Pulse(int durationMs = 8)
        {
            var clampedMs = Mathf.Clamp(durationMs, 1, 200);
            OnPulseForTesting?.Invoke(clampedMs);
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity == null)
                    return;
                using var vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                if (vibrator == null || !vibrator.Call<bool>("hasVibrator"))
                    return;
                using var version = new AndroidJavaClass("android.os.Build$VERSION");
                if (version.GetStatic<int>("SDK_INT") >= 26)
                {
                    using var effectClass = new AndroidJavaClass("android.os.VibrationEffect");
                    using var effect = effectClass.CallStatic<AndroidJavaObject>("createOneShot", (long)clampedMs, 120);
                    vibrator.Call("vibrate", effect);
                }
                else
                {
                    vibrator.Call("vibrate", (long)clampedMs);
                }
            }
            catch
            {
                // Ignore if device lacks vibrator permission or hardware haptic motor.
            }
#endif
        }
    }
}
