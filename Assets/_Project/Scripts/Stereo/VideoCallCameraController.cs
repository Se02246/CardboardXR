using UnityEngine;

namespace CardboardXR.Stereo
{
    // Pure timing rules with startup grace & debounce for video call camera handoff/restoration.
    public static class VideoCallCameraRules
    {
        public const float k_StartupGraceSeconds = 4.0f;
        public const float k_EndCallDebounceSeconds = 2.0f;

        public static bool ShouldEndVideoCall(bool active, float elapsedSinceStart, bool callOngoing,
            ref float endedForSeconds, float dt)
        {
            if (!active)
            {
                endedForSeconds = 0f;
                return false;
            }
            if (callOngoing)
            {
                endedForSeconds = 0f;
                return false;
            }
            if (elapsedSinceStart < k_StartupGraceSeconds)
                return false;

            endedForSeconds += Mathf.Max(0f, dt);
            return endedForSeconds >= k_EndCallDebounceSeconds;
        }
    }

    // Coordinates temporary camera ownership handoff during video calls (WhatsApp, Phone, Meet, etc.):
    // Android Camera2/HAL allows only one client to stream from a camera sensor at a time (even with Shizuku),
    // so when answering a video call we:
    //   1. Save the user's Passthrough / Environment / 6DoF state.
    //   2. Activate a comfortable VR Environment so the user never stares at a black screen.
    //   3. Release ARCore, Ultrawide, and hand-tracking camera feeds to give exclusive access to the call app.
    //   4. Monitor SystemBridge.IsCallOngoing and automatically restore the headset camera once the call ends.
    public class VideoCallCameraController : MonoBehaviour
    {
        public static VideoCallCameraController Instance { get; private set; }

        [SerializeField] HeadPoseFusion m_Fusion;
        [SerializeField] PassthroughController m_Passthrough;

        bool m_Active;
        string m_ActivePackageName = "";
        float m_Elapsed;
        float m_EndedForSeconds;

        bool m_HasSavedState;
        bool m_SavedPassthroughOn;
        bool m_SavedEnvIsolated;
        int m_SavedEnvIndex;
        bool m_SavedSixDof;

        public bool IsVideoCallActive => m_Active;
        public string ActivePackageName => m_ActivePackageName;
        public bool HasSavedState => m_HasSavedState;

        public static VideoCallCameraController EnsureInstance()
        {
            if (Instance != null)
                return Instance;
            Instance = FindAnyObjectByType<VideoCallCameraController>();
            if (Instance != null)
                return Instance;
            if (StereoRig.Instance != null)
            {
                Instance = StereoRig.Instance.gameObject.AddComponent<VideoCallCameraController>();
                return Instance;
            }
            var go = new GameObject("VideoCallCameraController");
            Instance = go.AddComponent<VideoCallCameraController>();
            return Instance;
        }

        void Awake()
        {
            if (Instance == null)
                Instance = this;
        }

        void OnDestroy()
        {
            if (m_Active)
                EndVideoCall();
            if (Instance == this)
                Instance = null;
        }

        public void BeginVideoCall(string packageName, string appName, string notificationKey)
        {
            if (m_Fusion == null)
                m_Fusion = GetComponent<HeadPoseFusion>() ?? FindAnyObjectByType<HeadPoseFusion>();
            if (m_Passthrough == null)
                m_Passthrough = GetComponent<PassthroughController>() ?? FindAnyObjectByType<PassthroughController>();

            if (!m_HasSavedState)
            {
                m_SavedPassthroughOn = m_Passthrough != null && m_Passthrough.IsOn;
                m_SavedEnvIsolated = EnvironmentManager.IsIsolated;
                m_SavedEnvIndex = EnvironmentManager.CurrentIndex;
                m_SavedSixDof = m_Fusion != null && m_Fusion.CurrentMode == HeadPoseFusion.Mode.SixDof;
                m_HasSavedState = true;
            }

            m_Fusion?.ApplyThreeDofLock(true);

            if (m_Passthrough != null)
                m_Passthrough.SetVideoCallCameraDisabled(true);
            else
                PassthroughController.SetVideoCallCameraDisabledGlobal(true);

            SettingsPanelHub.SetVideoCallCameraActive(true);

            if (!EnvironmentManager.IsIsolated)
            {
                EnvironmentManager.SelectEnvironmentByIdGlobal("dark_cinema");
                EnvironmentManager.SetIsolatedGlobal(true);
            }

            m_ActivePackageName = packageName ?? "";
            m_Elapsed = 0f;
            m_EndedForSeconds = 0f;
            m_Active = true;
            Debug.Log($"[VideoCall] Camera released to {appName ?? packageName}; VR Environment activated until call ends");
        }

        public void EndVideoCall()
        {
            if (!m_Active && !m_HasSavedState)
                return;

            m_Active = false;
            m_ActivePackageName = "";
            m_Elapsed = 0f;
            m_EndedForSeconds = 0f;

            SettingsPanelHub.SetVideoCallCameraActive(false);

            if (m_Passthrough != null)
                m_Passthrough.SetVideoCallCameraDisabled(false);
            else
                PassthroughController.SetVideoCallCameraDisabledGlobal(false);

            if (m_HasSavedState && !SettingsPanelHub.CoolingMode)
            {
                if (!m_SavedEnvIsolated)
                    EnvironmentManager.ExitEnvironmentGlobal();
                else
                    EnvironmentManager.SelectEnvironmentGlobal(m_SavedEnvIndex);

                if (m_Fusion != null)
                {
                    m_Fusion.ApplyThreeDofLock(false);
                    if (m_SavedSixDof && !m_Fusion.IsThreeDofLocked && m_Fusion.CurrentMode != HeadPoseFusion.Mode.SixDof)
                        m_Fusion.SetMode(HeadPoseFusion.Mode.SixDof);
                }

                if (m_SavedPassthroughOn && m_Passthrough != null)
                    m_Passthrough.Choose(true);
            }

            m_HasSavedState = false;
            Debug.Log("[VideoCall] Call ended: headset camera & passthrough restored");
        }

        void Update()
        {
            if (!m_Active)
                return;
            var ongoing = SystemBridge.Instance != null && SystemBridge.Instance.IsCallOngoing;
            StepMonitoringForTesting(Time.unscaledDeltaTime, ongoing);
        }

        public void StepMonitoringForTesting(float dt, bool callOngoing)
        {
            if (!m_Active)
                return;
            var safeDt = Mathf.Max(0f, dt);
            m_Elapsed += safeDt;
            if (VideoCallCameraRules.ShouldEndVideoCall(m_Active, m_Elapsed, callOngoing, ref m_EndedForSeconds, safeDt))
                EndVideoCall();
        }
    }
}
