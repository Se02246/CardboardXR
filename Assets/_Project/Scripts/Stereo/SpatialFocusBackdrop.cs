using System;
using System.Collections.Generic;
using UnityEngine;

namespace CardboardXR.Stereo
{
    // Coordinates smartphone-optimized, zero-shader-overhead background focus dimming when modal
    // system overlays (Control Center or Notification Center) are open:
    //   1. Other spatial UI windows smoothly recede by 15 cm along Z, desaturate lightly, and receive a gentle 22% dim.
    //   2. Live Passthrough freezes its peripheral blur updates while open and both Passthrough and EnvironmentDome
    //      apply a very gentle 20% dim, avoiding expensive per-frame fullscreen blur passes.
    public static class SpatialFocusBackdrop
    {
        public const float k_WindowRecedeMeters = 0.15f;
        public const float k_WindowVeilAlpha = 0.22f;
        public const float k_WindowDesaturation = 0.18f;
        public const float k_PassthroughVeilAlpha = 0.20f;
        public const float k_PassthroughBlurMix = 0.0f;
        public const float k_MinTheaterBrightness = 0.08f;

        static readonly int k_CinemaDimAmountId = Shader.PropertyToID("_CinemaDimAmount");
        static readonly Dictionary<int, float> s_Owners = new();

        public static float Amount { get; private set; }
        public static float CinemaDimAmount { get; private set; }
        public static bool IsActive => Amount > 0.001f;
        public static event Action<float> Changed;

        public static float EvaluateTheaterBrightness(float cinemaDim01) =>
            Mathf.Lerp(1f, k_MinTheaterBrightness, Mathf.Clamp01(cinemaDim01));

        public static void SetCinemaDimAmount(float amount)
        {
            var clamped = Mathf.Clamp01(amount);
            if (Mathf.Approximately(CinemaDimAmount, clamped))
                return;
            CinemaDimAmount = clamped;
            Shader.SetGlobalFloat(k_CinemaDimAmountId, clamped);
        }

        public static void SetOwnerAmount(int ownerId, float amount)
        {
            var clamped = Mathf.Clamp01(amount);
            if (clamped <= 0.001f)
                s_Owners.Remove(ownerId);
            else
                s_Owners[ownerId] = clamped;

            var maxAmount = 0f;
            foreach (var v in s_Owners.Values)
            {
                if (v > maxAmount)
                    maxAmount = v;
            }
            if (Mathf.Approximately(Amount, maxAmount))
                return;
            Amount = maxAmount;
            Changed?.Invoke(Amount);
        }

        public static void SetAmount(float amount) => SetOwnerAmount(0, amount);

        public static void ResetAll()
        {
            s_Owners.Clear();
            SetCinemaDimAmount(0f);
            if (Mathf.Approximately(Amount, 0f))
                return;
            Amount = 0f;
            Changed?.Invoke(0f);
        }

        public static void EvaluateWindowDim(float focusAmount, float baseDepthBrightness,
            out float textBrightness, out float desaturation, out float recedeMeters)
        {
            var t = Mathf.Clamp01(focusAmount);
            textBrightness = Mathf.Clamp01(baseDepthBrightness) * (1f - k_WindowVeilAlpha * t);
            desaturation = k_WindowDesaturation * t;
            recedeMeters = k_WindowRecedeMeters * t;
        }

        public static void EvaluatePassthroughDim(float focusAmount,
            out float brightnessMultiplier, out float lowResBlurMix, out bool freezeBlurUpdate)
        {
            var t = Mathf.Clamp01(focusAmount);
            brightnessMultiplier = 1f - k_PassthroughVeilAlpha * t;
            lowResBlurMix = k_PassthroughBlurMix * t;
            freezeBlurUpdate = t >= 0.05f;
        }
    }
}
