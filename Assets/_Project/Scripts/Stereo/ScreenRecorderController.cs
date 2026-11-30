using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace CardboardXR.Stereo
{
    public enum RecordingState
    {
        Idle = 0,
        Recording = 1,
        Paused = 2,
    }

    // Captures a single clean 16:9 mono camera feed (without Cardboard stereo lens warp or split-screen)
    // and streams frames to ScreenRecorderBridge.java using non-blocking AsyncGPUReadback.
    public class ScreenRecorderController : MonoBehaviour
    {
        public const int k_CaptureWidth = 1280;
        public const int k_CaptureHeight = 720;
        public const int k_CaptureFps = 30;
        public const int k_Bitrate = 8_000_000;
        public const float k_CaptureFovDeg = 68f;

        public static ScreenRecorderController Instance { get; private set; }
        public static RecordingState State { get; private set; } = RecordingState.Idle;
        public static bool IsActive => State != RecordingState.Idle;
        public static bool IsRecording => State == RecordingState.Recording;
        public static bool IsPaused => State == RecordingState.Paused;
        public static float ElapsedSeconds { get; private set; }
        public static string LastSavedPath { get; private set; } = "";
        public static event Action<RecordingState> StateChanged;

        RenderTexture m_CaptureRT;
        Camera m_CaptureCamera;
        bool m_ReadbackPending;
        float m_NextCaptureAt;
        double m_ElapsedDouble;
        long m_PendingPtsUs;
        long m_LastSubmittedPtsUs;
        bool m_HasSubmittedPts;
        int m_PendingSlot = -1;

#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject m_Bridge;
        readonly AndroidJavaObject[] m_DirectBufObjs = new AndroidJavaObject[3];
        readonly IntPtr[] m_DirectBufPtrs = new IntPtr[3];
#endif

        public static long ComputeMonotonicPtsUs(double elapsedSeconds, long lastPtsUs, bool hasLastPts)
        {
            var pts = (long)Math.Round(Math.Max(0.0, elapsedSeconds) * 1_000_000.0);
            if (hasLastPts && pts <= lastPtsUs)
                pts = lastPtsUs + 1000L;
            return pts;
        }

        public static ScreenRecorderController EnsureInstance()
        {
            if (Instance != null)
                return Instance;
            Instance = FindAnyObjectByType<ScreenRecorderController>();
            if (Instance != null)
                return Instance;
            if (StereoRig.Instance != null)
            {
                Instance = StereoRig.Instance.gameObject.AddComponent<ScreenRecorderController>();
                return Instance;
            }
            var go = new GameObject("ScreenRecorder");
            Instance = go.AddComponent<ScreenRecorderController>();
            return Instance;
        }

        public static string FormatElapsed(float seconds)
        {
            var clamped = Mathf.Max(0f, seconds);
            var total = Mathf.FloorToInt(clamped);
            var min = total / 60;
            var sec = total % 60;
            return $"{min:00}:{sec:00}";
        }

        public static bool StartGlobal() => EnsureInstance().StartRecording();

        public static void TogglePauseGlobal()
        {
            if (State == RecordingState.Recording)
                SetPausedGlobal(true);
            else if (State == RecordingState.Paused)
                SetPausedGlobal(false);
        }

        public static void SetPausedGlobal(bool paused)
        {
            if (State == RecordingState.Idle)
                return;
            var next = paused ? RecordingState.Paused : RecordingState.Recording;
            if (State == next)
                return;
            State = next;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Instance != null && Instance.m_Bridge != null)
            {
                try { Instance.m_Bridge.Call("setPaused", paused); }
                catch (Exception) { }
            }
#endif
            StateChanged?.Invoke(State);
        }

        public static void StopGlobal()
        {
            if (Instance != null)
                Instance.StopRecording();
            else if (State != RecordingState.Idle)
            {
                State = RecordingState.Idle;
                ElapsedSeconds = 0f;
                StateChanged?.Invoke(State);
            }
        }

        public static void ToggleStartStopGlobal()
        {
            if (IsActive)
                StopGlobal();
            else
                StartGlobal();
        }

        public static void ResetForTesting()
        {
            State = RecordingState.Idle;
            ElapsedSeconds = 0f;
            LastSavedPath = "";
            if (Instance != null)
                Instance.ReleaseCaptureResources();
            StateChanged?.Invoke(State);
        }

        void Awake()
        {
            if (Instance != null && Instance != this)
                return;
            Instance = this;
        }

        void OnDestroy()
        {
            if (IsActive)
                StopRecording();
            ReleaseCaptureResources();
#if UNITY_ANDROID && !UNITY_EDITOR
            ReleaseDirectBufferRefs();
            if (m_Bridge != null)
            {
                try
                {
                    m_Bridge.Call("dispose");
                    m_Bridge.Dispose();
                }
                catch (Exception) { }
                m_Bridge = null;
            }
#endif
            if (Instance == this)
                Instance = null;
        }

        void OnApplicationPause(bool paused)
        {
            if (paused && IsActive)
                StopRecording();
        }

        public bool StartRecording()
        {
            if (IsActive)
                return true;

            var startedNative = true;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (m_Bridge == null)
                {
                    using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    m_Bridge = new AndroidJavaObject("com.brenpoly.cardboardxr.recording.ScreenRecorderBridge", activity);
                }
                startedNative = m_Bridge.Call<bool>("start", k_CaptureWidth, k_CaptureHeight, k_CaptureFps, k_Bitrate);
                if (!startedNative)
                {
                    var err = m_Bridge.Call<string>("getLastError");
                    Debug.LogWarning($"[Recorder] Failed to start native recorder: {err}");
                }
                else
                {
                    CacheDirectBufferRefs();
                }
            }
            catch (Exception e)
            {
                startedNative = false;
                Debug.LogWarning($"[Recorder] Android bridge error: {e.Message}");
            }
#endif
            if (!startedNative)
                return false;

            ElapsedSeconds = 0f;
            m_ElapsedDouble = 0.0;
            m_NextCaptureAt = 0f;
            m_ReadbackPending = false;
            m_PendingSlot = -1;
            m_LastSubmittedPtsUs = 0L;
            m_HasSubmittedPts = false;
            State = RecordingState.Recording;
            StateChanged?.Invoke(State);
            Debug.Log("[Recorder] Fullscreen mono recording started");
            return true;
        }

        public void StopRecording()
        {
            if (!IsActive)
                return;

            m_ReadbackPending = false;
            m_PendingSlot = -1;
            State = RecordingState.Idle;
#if UNITY_ANDROID && !UNITY_EDITOR
            ReleaseDirectBufferRefs();
            if (m_Bridge != null)
            {
                try
                {
                    m_Bridge.Call("stop");
                    LastSavedPath = m_Bridge.Call<string>("getLastSavedPath") ?? "";
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Recorder] Error stopping recorder: {e.Message}");
                }
            }
#endif
            ReleaseCaptureResources();
            StateChanged?.Invoke(State);
            Debug.Log(string.IsNullOrEmpty(LastSavedPath)
                ? "[Recorder] Fullscreen mono recording stopped"
                : $"[Recorder] Recording saved to {LastSavedPath}");
        }

        void LateUpdate()
        {
            if (!Application.isPlaying || State != RecordingState.Recording)
                return;

            var dt = Time.unscaledDeltaTime;
            m_ElapsedDouble += dt;
            ElapsedSeconds = (float)m_ElapsedDouble;

            var now = Time.unscaledTime;
            if (now + 0.002f < m_NextCaptureAt || m_ReadbackPending)
                return;

            var rig = StereoRig.Instance;
            if (rig == null)
                return;

            EnsureCaptureResources(rig);
            if (m_CaptureRT == null || m_CaptureCamera == null)
                return;

#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_Bridge == null)
                return;
            var slot = m_Bridge.Call<int>("acquireWriteSlot");
            if (slot < 0 || slot >= m_DirectBufPtrs.Length || m_DirectBufPtrs[slot] == IntPtr.Zero)
                return;
            m_PendingSlot = slot;
            m_PendingPtsUs = ComputeMonotonicPtsUs(m_ElapsedDouble, m_LastSubmittedPtsUs, m_HasSubmittedPts);
            m_LastSubmittedPtsUs = m_PendingPtsUs;
            m_HasSubmittedPts = true;
#endif

            var frameInterval = 1f / k_CaptureFps;
            m_NextCaptureAt = m_NextCaptureAt <= 0f ? now + frameInterval : m_NextCaptureAt + frameInterval;
            if (m_NextCaptureAt < now)
                m_NextCaptureAt = now + frameInterval;

            // Keep mono capture centered between eyes along current head pose without split stereo warp.
            if (m_CaptureCamera.transform.parent != rig.transform)
                m_CaptureCamera.transform.SetParent(rig.transform, false);
            m_CaptureCamera.transform.localPosition = rig.CenterEyeLocalPosition;
            m_CaptureCamera.transform.localRotation = Quaternion.identity;

            if (rig.IsFullscreenBackdropActive && rig.FullscreenBackdropTexture != null)
            {
                var scale = rig.FullscreenBackdropFlipY ? new Vector2(1f, -1f) : Vector2.one;
                var offset = rig.FullscreenBackdropFlipY ? new Vector2(0f, 1f) : Vector2.zero;
                Graphics.Blit(rig.FullscreenBackdropTexture, m_CaptureRT, scale, offset);
                m_CaptureCamera.clearFlags = CameraClearFlags.Depth;
                m_CaptureCamera.cullingMask = 1 << StereoRig.FullscreenOverlayLayer;
            }
            else
            {
                var primary = rig.PrimaryEyeCamera;
                var mask = primary != null
                    ? primary.cullingMask
                    : ~(1 << StereoRig.CompositorLayer | 1 << StereoRig.RightEyeOnlyLayer);
                mask &= ~(1 << StereoRig.CompositorLayer | 1 << StereoRig.RightEyeOnlyLayer);
                m_CaptureCamera.clearFlags = CameraClearFlags.SolidColor;
                m_CaptureCamera.backgroundColor = rig.BackgroundColor;
                m_CaptureCamera.cullingMask = mask;
            }

            m_CaptureCamera.targetTexture = m_CaptureRT;
            m_CaptureCamera.Render();

#if UNITY_ANDROID && !UNITY_EDITOR
            m_ReadbackPending = true;
            AsyncGPUReadback.Request(m_CaptureRT, 0, TextureFormat.RGBA32, OnReadbackComplete);
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        void CacheDirectBufferRefs()
        {
            ReleaseDirectBufferRefs();
            if (m_Bridge == null)
                return;
            for (var i = 0; i < m_DirectBufObjs.Length; i++)
            {
                var bufObj = m_Bridge.Call<AndroidJavaObject>("getDirectBuffer", i);
                m_DirectBufObjs[i] = bufObj;
                unsafe
                {
                    m_DirectBufPtrs[i] = bufObj != null
                        ? (IntPtr)AndroidJNI.GetDirectBufferAddress(bufObj.GetRawObject())
                        : IntPtr.Zero;
                }
            }
        }

        void ReleaseDirectBufferRefs()
        {
            for (var i = 0; i < m_DirectBufObjs.Length; i++)
            {
                m_DirectBufPtrs[i] = IntPtr.Zero;
                if (m_DirectBufObjs[i] != null)
                {
                    try { m_DirectBufObjs[i].Dispose(); } catch (Exception) { }
                    m_DirectBufObjs[i] = null;
                }
            }
        }

        void OnReadbackComplete(AsyncGPUReadbackRequest request)
        {
            var slot = m_PendingSlot;
            var ptsUs = m_PendingPtsUs;
            m_PendingSlot = -1;
            m_ReadbackPending = false;
            if (request.hasError || State != RecordingState.Recording || m_Bridge == null
                || slot < 0 || slot >= m_DirectBufPtrs.Length)
                return;

            var dstPtr = m_DirectBufPtrs[slot];
            if (dstPtr == IntPtr.Zero)
                return;

            NativeArray<byte> data = request.GetData<byte>();
            var needed = k_CaptureWidth * k_CaptureHeight * 4;
            if (!data.IsCreated || data.Length < needed)
                return;

            unsafe
            {
                UnsafeUtility.MemCpy((void*)dstPtr, data.GetUnsafeReadOnlyPtr(), needed);
            }
            try
            {
                m_Bridge.Call("submitDirectSlot", slot, true, ptsUs);
            }
            catch (Exception) { }
        }
#endif

        void EnsureCaptureResources(StereoRig rig)
        {
            if (m_CaptureRT == null)
            {
                m_CaptureRT = new RenderTexture(k_CaptureWidth, k_CaptureHeight, 24, RenderTextureFormat.ARGB32)
                {
                    name = "ScreenRecorder Mono RT",
                    antiAliasing = 1,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                };
                m_CaptureRT.Create();
            }
            if (m_CaptureCamera == null)
            {
                var go = new GameObject("ScreenRecorder Mono Camera");
                go.transform.SetParent(rig.transform, false);
                m_CaptureCamera = go.AddComponent<Camera>();
                m_CaptureCamera.stereoTargetEye = StereoTargetEyeMask.None;
                m_CaptureCamera.fieldOfView = k_CaptureFovDeg;
                m_CaptureCamera.aspect = (float)k_CaptureWidth / k_CaptureHeight;
                m_CaptureCamera.nearClipPlane = 0.05f;
                m_CaptureCamera.farClipPlane = 1000f;
                m_CaptureCamera.allowHDR = false;
                m_CaptureCamera.allowMSAA = false;
                m_CaptureCamera.enabled = false;
            }
        }

        void ReleaseCaptureResources()
        {
            if (m_CaptureCamera != null)
            {
                DestroySafe(m_CaptureCamera.gameObject);
                m_CaptureCamera = null;
            }
            if (m_CaptureRT != null)
            {
                m_CaptureRT.Release();
                DestroySafe(m_CaptureRT);
                m_CaptureRT = null;
            }
        }

        static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }
    }
}
