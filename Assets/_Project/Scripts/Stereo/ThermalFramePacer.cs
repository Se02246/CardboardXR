using System;
using UnityEngine;

namespace CardboardXR.Stereo
{
    // Dynamic thermal frame pacer for sealed smartphone VR viewers:
    // keeps FPS capped at a thermally sustainable 60 FPS (or 72/90 FPS when cool on supported
    // displays in 3DoF), monitors Android PowerManager / iOS thermal state every 3s, and smoothly
    // steps down FPS and peripheral FFR density under thermal pressure with cooldown hysteresis.
    public class ThermalFramePacer : MonoBehaviour
    {
        public struct PacingDecision
        {
            public int TargetFps;
            public float PeripheralScaleMultiplier;
        }

        const float k_PollIntervalSeconds = 3.0f;
        const float k_CoolHysteresisSeconds = 45.0f;

        [SerializeField] StereoRig m_Rig;
        [SerializeField] HeadPoseFusion m_Fusion;

        int m_UserFpsOverride;
        int m_CurrentFps = 60;
        float m_CurrentPeriphScale = 1f;
        float m_CoolAccumSeconds;
        float m_NextPollAt;
        bool m_Android;
        AndroidJavaObject m_PowerManager;

        void Start()
        {
            if (m_Rig == null)
                m_Rig = GetComponent<StereoRig>() ?? StereoRig.Instance;
            if (m_Fusion == null)
                m_Fusion = GetComponent<HeadPoseFusion>();

            m_UserFpsOverride = LaunchOptions.GetInt("fps", 0);
            m_CurrentFps = Application.targetFrameRate > 0 ? Application.targetFrameRate : 60;
            m_Android = Application.platform == RuntimePlatform.Android;
            if (m_Android)
            {
                try
                {
                    using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    m_PowerManager = activity.Call<AndroidJavaObject>("getSystemService", "power");
                }
                catch (Exception) { }
            }
            m_NextPollAt = Time.unscaledTime + k_PollIntervalSeconds;
        }

        void OnDestroy()
        {
            m_PowerManager?.Dispose();
            m_PowerManager = null;
        }

        public static PacingDecision ComputeTargetPacing(float displayMaxHz, int androidThermalStatus,
            float androidThermalHeadroom, string iosThermalState, bool isSixDof, int userFpsOverride,
            int currentFps, float coolSeconds)
        {
            if (userFpsOverride > 0)
            {
                return new PacingDecision
                {
                    TargetFps = Mathf.Clamp(userFpsOverride, 30, 120),
                    PeripheralScaleMultiplier = 1f,
                };
            }

            var severity = 0;
            if (androidThermalStatus >= 2 || androidThermalHeadroom >= 0.85f ||
                iosThermalState is "serious" or "critical")
            {
                severity = 2;
            }
            else if (androidThermalStatus >= 1 || androidThermalHeadroom >= 0.65f ||
                     iosThermalState == "fair")
            {
                severity = 1;
            }

            var coolCap = isSixDof
                ? 60
                : displayMaxHz >= 88f
                    ? 90
                    : displayMaxHz >= 70f
                        ? 72
                        : 60;

            if (severity >= 2)
            {
                return new PacingDecision
                {
                    TargetFps = 60,
                    PeripheralScaleMultiplier = 0.84f,
                };
            }

            if (severity == 1)
            {
                return new PacingDecision
                {
                    TargetFps = 60,
                    PeripheralScaleMultiplier = 1.0f,
                };
            }

            var nextFps = currentFps == 60 && coolCap > 60 && coolSeconds < k_CoolHysteresisSeconds
                ? 60
                : coolCap;

            return new PacingDecision
            {
                TargetFps = nextFps,
                PeripheralScaleMultiplier = 1.0f,
            };
        }

        void Update()
        {
            var now = Time.unscaledTime;
            if (now < m_NextPollAt)
                return;
            m_NextPollAt = now + k_PollIntervalSeconds;

            var status = 0;
            var headroom = 0f;
            if (m_Android && m_PowerManager != null)
            {
                try
                {
                    status = m_PowerManager.Call<int>("getCurrentThermalStatus");
                    headroom = m_PowerManager.Call<float>("getThermalHeadroom", 10);
                }
                catch (Exception) { }
            }

            var iosState = DeviceState.Supported ? DeviceState.ThermalState : "nominal";
            var isWarm = status >= 1 || headroom >= 0.65f || iosState is "fair" or "serious" or "critical";
            m_CoolAccumSeconds = isWarm ? 0f : m_CoolAccumSeconds + k_PollIntervalSeconds;

            var maxHz = (float)Screen.currentResolution.refreshRateRatio.value;
            if (maxHz <= 1f)
                maxHz = 60f;
            var isSixDof = m_Fusion != null && m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof;

            var decision = ComputeTargetPacing(maxHz, status, headroom, iosState, isSixDof,
                m_UserFpsOverride, m_CurrentFps, m_CoolAccumSeconds);
            if (SettingsPanelHub.CoolingMode)
            {
                decision = new PacingDecision
                {
                    TargetFps = 60,
                    PeripheralScaleMultiplier = 0.84f,
                };
            }

            if (decision.TargetFps != m_CurrentFps || !Mathf.Approximately(decision.PeripheralScaleMultiplier, m_CurrentPeriphScale))
            {
                m_CurrentFps = decision.TargetFps;
                m_CurrentPeriphScale = decision.PeripheralScaleMultiplier;
                if (m_Rig != null)
                {
                    m_Rig.ApplyDynamicTargetFrameRate(decision.TargetFps);
                    m_Rig.SetThermalPeripheralScale(decision.PeripheralScaleMultiplier);
                }
                Debug.Log($"[Thermal] Dynamic frame pacing -> {decision.TargetFps} fps, " +
                          $"FFR periph scale {decision.PeripheralScaleMultiplier:F2} (status={status}, headroom={headroom:F2}, 6DoF={isSixDof})");
            }
        }
    }
}
