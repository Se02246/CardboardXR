using System;
using UnityEngine;

namespace CardboardXR.Stereo
{
    // Pure temperature-monitoring rules with hysteresis so thermal alerts don't spam
    // around 60 C and Cooling Mode turns itself off automatically once safely cool.
    public static class ThermalCoolingRules
    {
        public const float k_OverheatThresholdC = 60.0f;
        public const float k_OverheatRearmThresholdC = 57.0f;
        public const float k_AutoDisableThresholdC = 36.5f;
        public const float k_OverheatReminderSeconds = 120.0f;

        public struct Evaluation
        {
            public bool TriggerOverheatWarning;
            public bool TriggerAutoDisableCooling;
            public bool NextWarningRearmed;
        }

        public static Evaluation Evaluate(float tempC, bool coolingActive, bool warningRearmed, float secondsSinceLastWarning)
        {
            if (tempC <= 0f)
            {
                return new Evaluation
                {
                    TriggerOverheatWarning = false,
                    TriggerAutoDisableCooling = false,
                    NextWarningRearmed = warningRearmed,
                };
            }

            if (coolingActive)
            {
                if (tempC <= k_AutoDisableThresholdC)
                {
                    return new Evaluation
                    {
                        TriggerOverheatWarning = false,
                        TriggerAutoDisableCooling = true,
                        NextWarningRearmed = true,
                    };
                }

                return new Evaluation
                {
                    TriggerOverheatWarning = false,
                    TriggerAutoDisableCooling = false,
                    NextWarningRearmed = tempC <= k_OverheatRearmThresholdC,
                };
            }

            if (tempC > k_OverheatThresholdC && (warningRearmed || secondsSinceLastWarning >= k_OverheatReminderSeconds))
            {
                return new Evaluation
                {
                    TriggerOverheatWarning = true,
                    TriggerAutoDisableCooling = false,
                    NextWarningRearmed = false,
                };
            }

            return new Evaluation
            {
                TriggerOverheatWarning = false,
                TriggerAutoDisableCooling = false,
                NextWarningRearmed = tempC <= k_OverheatRearmThresholdC ? true : warningRearmed,
            };
        }
    }

    // Coordinates Thermal Cooling Mode:
    //   - Disables passthrough cameras + switches HeadPoseFusion to 3DoF + switches to dark cinema environment
    //   - Locks vision hand tracking off (leaving Watch, Joy-Con, and BT button active)
    //   - Watches battery temperature > 60 C to trigger an actionable overheat notification (if enabled)
    //   - Automatically restores normal operation once device temperature cools down <= 36.5 C
    public class ThermalCoolingController : MonoBehaviour
    {
        public static ThermalCoolingController Instance { get; private set; }

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] PassthroughController m_Passthrough;

        bool m_WarningRearmed = true;
        float m_LastWarningAt = -1000f;
        bool m_Subscribed;

        bool m_HasSavedState;
        bool m_SavedPassthroughOn;
        bool m_SavedEnvIsolated;
        int m_SavedEnvIndex;
        int m_SavedCinemaColorIndex;
        bool m_SavedSixDof;

        public bool WarningRearmed => m_WarningRearmed;
        public bool HasSavedState => m_HasSavedState;

        public static ThermalCoolingController EnsureInstance()
        {
            if (Instance != null)
                return Instance;
            Instance = FindAnyObjectByType<ThermalCoolingController>();
            if (Instance != null)
                return Instance;
            if (StereoRig.Instance != null)
            {
                Instance = StereoRig.Instance.gameObject.AddComponent<ThermalCoolingController>();
                return Instance;
            }
            var go = new GameObject("ThermalCoolingController");
            Instance = go.AddComponent<ThermalCoolingController>();
            return Instance;
        }

        void Awake()
        {
            if (Instance == null)
                Instance = this;
        }

        void OnEnable()
        {
            if (Instance == null)
                Instance = this;
            SettingsPanelHub.CoolingModeChanged += OnCoolingModeChanged;
            TrySubscribeSystemBridge();
            if (SettingsPanelHub.CoolingMode)
                OnCoolingModeChanged(true);
        }

        void OnDisable()
        {
            SettingsPanelHub.CoolingModeChanged -= OnCoolingModeChanged;
            if (m_Subscribed && SystemBridge.Instance != null)
                SystemBridge.Instance.TemperatureUpdated -= OnTemperatureUpdated;
            m_Subscribed = false;
        }

        void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        void Update() => TrySubscribeSystemBridge();

        void TrySubscribeSystemBridge()
        {
            if (m_Subscribed || SystemBridge.Instance == null)
                return;
            SystemBridge.Instance.TemperatureUpdated += OnTemperatureUpdated;
            m_Subscribed = true;
            if (SystemBridge.Instance.DeviceTemperatureCelsius > 0f)
                OnTemperatureUpdated(SystemBridge.Instance.DeviceTemperatureCelsius);
        }

        void OnTemperatureUpdated(float tempCelsius) => ProcessTemperatureSample(tempCelsius, Time.unscaledTime);

        public void ProcessTemperatureSample(float tempCelsius, float now)
        {
            var eval = ThermalCoolingRules.Evaluate(tempCelsius, SettingsPanelHub.CoolingMode,
                m_WarningRearmed, now - m_LastWarningAt);
            m_WarningRearmed = eval.NextWarningRearmed;

            if (eval.TriggerOverheatWarning && SettingsPanelHub.ThermalAlertsEnabled)
            {
                m_LastWarningAt = now;
                Debug.LogWarning($"[Thermal] Headset overheat detected ({tempCelsius:F1} C > {ThermalCoolingRules.k_OverheatThresholdC:F1} C); requesting cooling alert");
                SettingsPanelHub.RequestThermalAlert(tempCelsius);
            }

            if (eval.TriggerAutoDisableCooling)
            {
                Debug.Log($"[Thermal] Temperature cooled to {tempCelsius:F1} C (<= {ThermalCoolingRules.k_AutoDisableThresholdC:F1} C); automatically disabling Cooling Mode");
                SettingsPanelHub.SetCoolingMode(false);
            }
        }

        public void OnCoolingModeChanged(bool enabled)
        {
            if (m_Fusion == null)
                m_Fusion = GetComponent<HeadPoseFusion>() ?? FindAnyObjectByType<HeadPoseFusion>();
            if (m_Passthrough == null)
                m_Passthrough = GetComponent<PassthroughController>() ?? FindAnyObjectByType<PassthroughController>();

            if (enabled)
            {
                if (!m_HasSavedState)
                {
                    m_SavedPassthroughOn = m_Passthrough != null && m_Passthrough.IsOn;
                    m_SavedEnvIsolated = EnvironmentManager.IsIsolated;
                    m_SavedEnvIndex = EnvironmentManager.CurrentIndex;
                    m_SavedCinemaColorIndex = EnvironmentManager.CurrentCinemaColorIndex;
                    m_SavedSixDof = m_Fusion != null && m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof;
                    m_HasSavedState = true;
                }

                // Dark cinema preset 0 ("Nero") lowers OLED brightness and GPU load; snap immediately
                // before turning off passthrough so the Lobby square room never flashes on screen.
                VirtualEnvironment.SetAllHidden(true);
                EnvironmentManager.SelectCinemaWithColorGlobal(-1, 0, immediate: true);

                m_Fusion?.ApplyThreeDofLock(true);

                if (m_Passthrough != null)
                    m_Passthrough.SetCoolingCameraDisabled(true);
                else
                    PassthroughController.SetCoolingCameraDisabledGlobal(true);

                Debug.Log("[Thermal] Modalita Raffreddamento ATTIVA: camera spenta, hand tracking spento, ambiente scuro");
            }
            else
            {
                if (m_Passthrough != null)
                    m_Passthrough.SetCoolingCameraDisabled(false);
                else
                    PassthroughController.SetCoolingCameraDisabledGlobal(false);

                if (m_HasSavedState)
                {
                    if (m_Fusion != null)
                    {
                        m_Fusion.ApplyThreeDofLock(false);
                        if (m_SavedSixDof && !m_Fusion.IsThreeDofLocked && m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
                            m_Fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                    }

                    if (m_SavedPassthroughOn && m_Passthrough != null)
                        m_Passthrough.Choose(true);

                    EnvironmentManager.SetCinemaColorGlobal(m_SavedCinemaColorIndex);
                    if (!m_SavedEnvIsolated)
                        EnvironmentManager.SetIsolatedGlobal(false);
                    else
                        EnvironmentManager.SelectEnvironmentGlobal(m_SavedEnvIndex);

                    m_HasSavedState = false;
                }
                Debug.Log("[Thermal] Modalita Raffreddamento DISATTIVA: ripristino tracciamento e vista precedenti");
            }
        }
    }
}
