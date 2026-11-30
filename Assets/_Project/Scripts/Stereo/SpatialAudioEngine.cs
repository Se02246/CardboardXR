using System;
using UnityEngine;

namespace CardboardXR.Stereo
{
    public enum SpatialUiSound
    {
        Hover = 0,
        Click = 1,
        WindowOpen = 2,
        WindowClose = 3,
        Notification = 4,
        EnvironmentEnter = 5,
        EnvironmentExit = 6,
        EnvironmentChange = 7,
    }

    // Real-time head-tracked binaural HRTF DSP engine for spatialized UI feedback and notifications:
    // uses spherical-head Woodworth ITD, ILD gain panning, acoustic head-shadow low-pass filtering,
    // front/back pinna attenuation, and inverse-distance rolloff without any external plugin binary.
    [DisallowMultipleComponent]
    public class SpatialAudioEngine : MonoBehaviour
    {
        public struct BinauralParams
        {
            public float LeftGain;
            public float RightGain;
            public float LeftDelaySamples;
            public float RightDelaySamples;
            public float LeftCutoffHz;
            public float RightCutoffHz;
            public float RearPresence;
            public float DistanceAttenuation;
        }

        const int k_MaxVoices = 8;
        const int k_DelayBufferSize = 64;
        const int k_DelayMask = k_DelayBufferSize - 1;
        const float k_HeadRadiusMeters = 0.0875f;
        const float k_SpeedOfSoundMps = 343f;

        struct Voice
        {
            public bool Active;
            public float[] Samples;
            public int SampleCount;
            public int Cursor;
            public Vector3 WorldPosition;
            public float Volume;
            public BinauralParams Params;
            public float[] DelayLine;
            public int DelayWritePos;
            public float LeftLpState;
            public float RightLpState;
        }

        public static SpatialAudioEngine Instance { get; private set; }
        public static bool Enabled { get; set; } = true;
        public static Func<string, Vector3?> PackageWindowPositionResolver { get; set; }

        readonly object m_VoiceLock = new();
        readonly Voice[] m_Voices = new Voice[k_MaxVoices];
        readonly float[][] m_Clips = new float[8][];
        AudioSource m_Source;
        AudioClip m_SilentCarrier;
        int m_SampleRate = 44100;
        int m_ActiveVoiceCount;

        public static SpatialAudioEngine EnsureOnHead()
        {
            if (!Application.isPlaying)
                return null;
            if (Instance != null && Instance.isActiveAndEnabled)
                return Instance;
            GameObject host = null;
            if (StereoRig.Instance != null)
                host = StereoRig.Instance.gameObject;
            else
            {
                var listener = FindAnyObjectByType<AudioListener>();
                if (listener != null)
                    host = listener.gameObject;
            }
            if (host == null)
                return null;
            if (host.GetComponent<AudioListener>() == null)
                host.AddComponent<AudioListener>();
            var engine = host.GetComponent<SpatialAudioEngine>();
            if (engine == null)
                engine = host.AddComponent<SpatialAudioEngine>();
            return engine;
        }

        public static Vector3? ResolvePackageWorldPosition(string packageName) =>
            !string.IsNullOrEmpty(packageName) && PackageWindowPositionResolver != null
                ? PackageWindowPositionResolver.Invoke(packageName)
                : null;

        public static void PlayUiSound(SpatialUiSound sound, Vector3 worldPosition, float volume = 1f)
        {
            if (!Enabled || !Application.isPlaying)
                return;
            var engine = EnsureOnHead();
            if (engine == null)
                return;
            engine.EnqueueSound(sound, worldPosition, volume);
        }

        public static void PlayNotificationForPackage(string packageName, Vector3 fallbackWorldPosition, float volume = 1f)
        {
            var pos = ResolvePackageWorldPosition(packageName) ?? fallbackWorldPosition;
            PlayUiSound(SpatialUiSound.Notification, pos, volume);
        }

        // Pure spherical-head HRTF parameter computation (ITD, ILD, head-shadow LPF, front/back pinna cue).
        public static BinauralParams ComputeBinauralParams(Vector3 listenerPos, Quaternion listenerRot,
            Vector3 sourcePos, float sampleRate = 44100f)
        {
            var delta = sourcePos - listenerPos;
            var local = Quaternion.Inverse(listenerRot) * delta;
            var dist = local.magnitude;
            var dir = dist > 1e-4f ? local / dist : Vector3.forward;

            var az = Mathf.Atan2(dir.x, Mathf.Sqrt(dir.z * dir.z + dir.y * dir.y));
            var absAz = Mathf.Abs(az);
            var side = Mathf.Sin(absAz);
            var front = dir.z;

            var itdSeconds = (k_HeadRadiusMeters / k_SpeedOfSoundMps) * (absAz + side);
            var itdSamples = Mathf.Clamp(itdSeconds * Mathf.Max(8000f, sampleRate), 0f, 30f);

            var farGain = Mathf.Lerp(1f, 0.42f, side);
            var farCutoff = Mathf.Lerp(18000f, 1800f, side * side);

            var rear = Mathf.Clamp01(-front);
            var rearPresence = Mathf.Lerp(1f, 0.72f, rear);
            var atten = Mathf.Clamp(1f / (1f + 0.35f * Mathf.Max(0f, dist - 0.5f)), 0.22f, 1f);

            return new BinauralParams
            {
                LeftGain = az >= 0f ? farGain : 1f,
                RightGain = az >= 0f ? 1f : farGain,
                LeftDelaySamples = az >= 0f ? itdSamples : 0f,
                RightDelaySamples = az >= 0f ? 0f : itdSamples,
                LeftCutoffHz = az >= 0f ? farCutoff : 18000f,
                RightCutoffHz = az >= 0f ? 18000f : farCutoff,
                RearPresence = rearPresence,
                DistanceAttenuation = atten,
            };
        }

        public static float[] BuildClipSamples(SpatialUiSound sound, int sampleRate)
        {
            var rate = Mathf.Max(8000, sampleRate);
            switch (sound)
            {
                case SpatialUiSound.Hover:
                {
                    var len = Mathf.Max(1, Mathf.RoundToInt(0.018f * rate));
                    var buf = new float[len];
                    for (var i = 0; i < len; i++)
                    {
                        var t = i / (float)rate;
                        var env = Mathf.Sin(Mathf.PI * i / len) * Mathf.Exp(-t * 140f);
                        buf[i] = Mathf.Sin(2f * Mathf.PI * 1420f * t) * env * 0.12f;
                    }
                    return buf;
                }
                case SpatialUiSound.Click:
                {
                    var len = Mathf.Max(1, Mathf.RoundToInt(0.042f * rate));
                    var buf = new float[len];
                    for (var i = 0; i < len; i++)
                    {
                        var t = i / (float)rate;
                        var env = Mathf.Exp(-t * 95f) * Mathf.Min(1f, i / (rate * 0.002f + 1f));
                        var sig = Mathf.Sin(2f * Mathf.PI * 980f * t) * 0.7f +
                                  Mathf.Sin(2f * Mathf.PI * 1960f * t) * 0.3f;
                        buf[i] = sig * env * 0.28f;
                    }
                    return buf;
                }
                case SpatialUiSound.WindowOpen:
                {
                    var len = Mathf.Max(1, Mathf.RoundToInt(0.16f * rate));
                    var buf = new float[len];
                    for (var i = 0; i < len; i++)
                    {
                        var t = i / (float)rate;
                        var attack = Mathf.Min(1f, t / 0.008f);
                        var decay = Mathf.Exp(-t * 18f);
                        var f = Mathf.Lerp(523.25f, 783.99f, Mathf.Clamp01(t / 0.12f));
                        var sig = Mathf.Sin(2f * Mathf.PI * f * t) * 0.68f +
                                  Mathf.Sin(2f * Mathf.PI * (f * 2f) * t) * 0.32f;
                        buf[i] = sig * attack * decay * 0.25f;
                    }
                    return buf;
                }
                case SpatialUiSound.WindowClose:
                {
                    var len = Mathf.Max(1, Mathf.RoundToInt(0.13f * rate));
                    var buf = new float[len];
                    for (var i = 0; i < len; i++)
                    {
                        var t = i / (float)rate;
                        var attack = Mathf.Min(1f, t / 0.006f);
                        var decay = Mathf.Exp(-t * 22f);
                        var f = Mathf.Lerp(659.25f, 440f, Mathf.Clamp01(t / 0.10f));
                        buf[i] = Mathf.Sin(2f * Mathf.PI * f * t) * attack * decay * 0.22f;
                    }
                    return buf;
                }
                case SpatialUiSound.EnvironmentEnter:
                {
                    // Gentle ethereal rising harmonic swell (~0.75 s) as the 360 environment expands around the user.
                    const float dur = 0.75f;
                    var len = Mathf.Max(1, Mathf.RoundToInt(dur * rate));
                    var buf = new float[len];
                    for (var i = 0; i < len; i++)
                    {
                        var t = i / (float)rate;
                        var u = Mathf.Clamp01(t / dur);
                        var attack = Mathf.Clamp01(t / 0.14f);
                        var env = attack * attack * Mathf.Exp(-t * 3.8f) * (1f - u * u);
                        var fRoot = Mathf.Lerp(261.63f, 392.00f, u);
                        var fFifth = fRoot * 1.498f;
                        var sig = Mathf.Sin(2f * Mathf.PI * fRoot * t) * 0.62f +
                                  Mathf.Sin(2f * Mathf.PI * fFifth * t) * 0.28f +
                                  Mathf.Sin(2f * Mathf.PI * (fRoot * 2f) * t) * 0.10f;
                        buf[i] = Mathf.Clamp(sig * env * 0.28f, -1f, 1f);
                    }
                    return buf;
                }
                case SpatialUiSound.EnvironmentExit:
                {
                    // Airy soft descending release (~0.60 s) when stepping out back to passthrough.
                    const float dur = 0.60f;
                    var len = Mathf.Max(1, Mathf.RoundToInt(dur * rate));
                    var buf = new float[len];
                    for (var i = 0; i < len; i++)
                    {
                        var t = i / (float)rate;
                        var u = Mathf.Clamp01(t / dur);
                        var attack = Mathf.Clamp01(t / 0.08f);
                        var env = attack * Mathf.Exp(-t * 4.8f) * (1f - u * u);
                        var fRoot = Mathf.Lerp(523.25f, 220.00f, u);
                        var sig = Mathf.Sin(2f * Mathf.PI * fRoot * t) * 0.68f +
                                  Mathf.Sin(2f * Mathf.PI * (fRoot * 0.62996f) * t) * 0.32f;
                        buf[i] = Mathf.Clamp(sig * env * 0.24f, -1f, 1f);
                    }
                    return buf;
                }
                case SpatialUiSound.EnvironmentChange:
                {
                    // Gentle shimmering fifth crossfade sweep (~0.68 s) between 360 environments.
                    const float dur = 0.68f;
                    var len = Mathf.Max(1, Mathf.RoundToInt(dur * rate));
                    var buf = new float[len];
                    for (var i = 0; i < len; i++)
                    {
                        var t = i / (float)rate;
                        var u = Mathf.Clamp01(t / dur);
                        var attack = Mathf.Clamp01(t / 0.10f);
                        var env = attack * Mathf.Exp(-t * 4.2f) * (1f - u * u);
                        var f = Mathf.Lerp(329.63f, 493.88f, Mathf.SmoothStep(0f, 1f, u));
                        var sig = Mathf.Sin(2f * Mathf.PI * f * t) * 0.64f +
                                  Mathf.Sin(2f * Mathf.PI * (f * 1.5f) * t) * 0.36f;
                        buf[i] = Mathf.Clamp(sig * env * 0.24f, -1f, 1f);
                    }
                    return buf;
                }
                default:
                {
                    // Rich two-tone crystalline notification chime with bright overtones for sharp HRTF cueing.
                    var len = Mathf.Max(1, Mathf.RoundToInt(0.34f * rate));
                    var split = Mathf.RoundToInt(0.11f * rate);
                    var buf = new float[len];
                    for (var i = 0; i < len; i++)
                    {
                        var t = i / (float)rate;
                        var note1 = Mathf.Sin(2f * Mathf.PI * 880f * t) * 0.55f +
                                    Mathf.Sin(2f * Mathf.PI * 1760f * t) * 0.30f +
                                    Mathf.Sin(2f * Mathf.PI * 2640f * t) * 0.15f;
                        var env1 = Mathf.Min(1f, t / 0.005f) * Mathf.Exp(-t * 16f);

                        var s2 = 0f;
                        if (i >= split)
                        {
                            var t2 = (i - split) / (float)rate;
                            var note2 = Mathf.Sin(2f * Mathf.PI * 1318.51f * t2) * 0.52f +
                                        Mathf.Sin(2f * Mathf.PI * 2637.02f * t2) * 0.32f +
                                        Mathf.Sin(2f * Mathf.PI * 3955.53f * t2) * 0.16f;
                            var env2 = Mathf.Min(1f, t2 / 0.004f) * Mathf.Exp(-t2 * 13f);
                            s2 = note2 * env2;
                        }
                        buf[i] = (note1 * env1 * 0.72f + s2) * 0.44f;
                    }
                    return buf;
                }
            }
        }

        void Awake()
        {
            Instance = this;
            m_SampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
            for (var i = 0; i < m_Voices.Length; i++)
                m_Voices[i].DelayLine = new float[k_DelayBufferSize];
            for (var i = 0; i < m_Clips.Length; i++)
                m_Clips[i] = BuildClipSamples((SpatialUiSound)i, m_SampleRate);
            EnsureAudioDriver();
        }

        void OnEnable()
        {
            Instance = this;
            EnsureAudioDriver();
        }

        void OnDisable()
        {
            if (Instance == this)
                Instance = null;
        }

        void OnDestroy()
        {
            if (m_SilentCarrier != null)
            {
                if (Application.isPlaying)
                    Destroy(m_SilentCarrier);
                else
                    DestroyImmediate(m_SilentCarrier);
                m_SilentCarrier = null;
            }
        }

        void EnsureAudioDriver()
        {
            if (!Application.isPlaying)
                return;
            if (GetComponent<AudioListener>() == null && FindAnyObjectByType<AudioListener>() == null)
                gameObject.AddComponent<AudioListener>();
            if (m_Source == null)
                m_Source = GetComponent<AudioSource>() ?? gameObject.AddComponent<AudioSource>();
            if (m_SilentCarrier == null)
                m_SilentCarrier = AudioClip.Create("SpatialAudioCarrier", m_SampleRate / 2, 1, m_SampleRate, false);
            m_Source.clip = m_SilentCarrier;
            m_Source.loop = true;
            m_Source.playOnAwake = true;
            m_Source.spatialBlend = 0f;
            m_Source.volume = 1f;
            if (!m_Source.isPlaying)
                m_Source.Play();
        }

        void EnqueueSound(SpatialUiSound sound, Vector3 worldPosition, float volume)
        {
            var clipIdx = (int)sound;
            if (clipIdx < 0 || clipIdx >= m_Clips.Length || m_Clips[clipIdx] == null)
                return;

            var initialParams = ComputeBinauralParams(transform.position, transform.rotation, worldPosition, m_SampleRate);
            var clampedVol = Mathf.Clamp(volume, 0f, 1.5f);

            lock (m_VoiceLock)
            {
                var slot = -1;
                var oldestCursor = -1;
                for (var i = 0; i < m_Voices.Length; i++)
                {
                    if (!m_Voices[i].Active)
                    {
                        slot = i;
                        break;
                    }
                    if (m_Voices[i].Cursor > oldestCursor)
                    {
                        oldestCursor = m_Voices[i].Cursor;
                        slot = i;
                    }
                }
                if (slot < 0)
                    return;

                var delayLine = m_Voices[slot].DelayLine;
                Array.Clear(delayLine, 0, delayLine.Length);
                if (!m_Voices[slot].Active)
                    m_ActiveVoiceCount++;

                m_Voices[slot] = new Voice
                {
                    Active = true,
                    Samples = m_Clips[clipIdx],
                    SampleCount = m_Clips[clipIdx].Length,
                    Cursor = 0,
                    WorldPosition = worldPosition,
                    Volume = clampedVol,
                    Params = initialParams,
                    DelayLine = delayLine,
                    DelayWritePos = 0,
                    LeftLpState = 0f,
                    RightLpState = 0f,
                };
            }
        }

        void LateUpdate()
        {
            if (m_ActiveVoiceCount == 0)
                return;
            var pos = transform.position;
            var rot = transform.rotation;
            lock (m_VoiceLock)
            {
                for (var i = 0; i < m_Voices.Length; i++)
                {
                    if (m_Voices[i].Active)
                        m_Voices[i].Params = ComputeBinauralParams(pos, rot, m_Voices[i].WorldPosition, m_SampleRate);
                }
            }
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            if (channels <= 0 || m_ActiveVoiceCount == 0)
                return;

            var frames = data.Length / channels;
            var rate = (float)m_SampleRate;

            lock (m_VoiceLock)
            {
                if (m_ActiveVoiceCount == 0)
                    return;

                for (var v = 0; v < m_Voices.Length; v++)
                {
                    if (!m_Voices[v].Active)
                        continue;

                    var p = m_Voices[v].Params;
                    var alphaL = CutoffAlpha(p.LeftCutoffHz, rate);
                    var alphaR = CutoffAlpha(p.RightCutoffHz, rate);
                    var gainScale = m_Voices[v].Volume * p.DistanceAttenuation * p.RearPresence;
                    var gainL = p.LeftGain * gainScale;
                    var gainR = p.RightGain * gainScale;
                    var delayLine = m_Voices[v].DelayLine;
                    var writePos = m_Voices[v].DelayWritePos;
                    var lpL = m_Voices[v].LeftLpState;
                    var lpR = m_Voices[v].RightLpState;
                    var cursor = m_Voices[v].Cursor;
                    var sampleCount = m_Voices[v].SampleCount;
                    var samples = m_Voices[v].Samples;
                    var tailRemaining = 0;

                    for (var f = 0; f < frames; f++)
                    {
                        var dry = cursor < sampleCount ? samples[cursor] : 0f;
                        if (cursor >= sampleCount)
                        {
                            tailRemaining++;
                            if (tailRemaining > 32)
                                break;
                        }
                        cursor++;

                        delayLine[writePos] = dry;
                        var rawL = SampleDelayed(delayLine, writePos, p.LeftDelaySamples);
                        var rawR = SampleDelayed(delayLine, writePos, p.RightDelaySamples);
                        writePos = (writePos + 1) & k_DelayMask;

                        lpL += alphaL * (rawL - lpL);
                        lpR += alphaR * (rawR - lpR);

                        var baseIdx = f * channels;
                        if (channels >= 2)
                        {
                            data[baseIdx] += lpL * gainL;
                            data[baseIdx + 1] += lpR * gainR;
                        }
                        else
                        {
                            data[baseIdx] += 0.5f * (lpL * gainL + lpR * gainR);
                        }
                    }

                    m_Voices[v].Cursor = cursor;
                    m_Voices[v].DelayWritePos = writePos;
                    m_Voices[v].LeftLpState = lpL;
                    m_Voices[v].RightLpState = lpR;

                    if (cursor >= sampleCount + 32)
                    {
                        m_Voices[v].Active = false;
                        m_ActiveVoiceCount = Mathf.Max(0, m_ActiveVoiceCount - 1);
                    }
                }
            }
        }

        static float CutoffAlpha(float cutoffHz, float sampleRate)
        {
            var omega = 2f * Mathf.PI * Mathf.Clamp(cutoffHz, 200f, 20000f) / sampleRate;
            return omega / (1f + omega);
        }

        static float SampleDelayed(float[] delayLine, int writePos, float delaySamples)
        {
            var intDelay = (int)delaySamples;
            var frac = delaySamples - intDelay;
            var i0 = (writePos - intDelay) & k_DelayMask;
            var i1 = (writePos - intDelay - 1) & k_DelayMask;
            return delayLine[i0] * (1f - frac) + delayLine[i1] * frac;
        }
    }
}
