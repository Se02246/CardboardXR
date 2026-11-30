using System;
using System.Collections.Generic;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos
{
    // Floating Material 3 keyboard for Poly Haven / Mesh search.
    // Opens directly into a compact Voice Dictation screen (round mic button + Spazio / Canc / A capo
    // + switch to QWERTY keys) with no redundant text preview bar.
    public class EnvironmentSearchKeyboard : MonoBehaviour
    {
        const float k_DefaultDistance = 1.26f;
        const float k_DefaultPitch = -18f;
        const float k_KeyHeight = 44f;
        const float k_KeyGap = 6f;

        static readonly Vector2 k_VoicePanelSize = new(492f, 214f);
        static readonly Vector2 k_KeysPanelSize = new(860f, 304f);

        RectTransform m_Panel;
        RectTransform m_VoiceRoot;
        RectTransform m_KeysRoot;
        M3Button m_ShiftButton;
        M3Button m_VoiceMicButton;
        M3Button m_KeysVoiceButton;
        Image m_VoiceMicHalo;
        readonly List<(M3Button button, string lower, string upper)> m_LetterKeys = new();
        Func<Transform> m_HeadProvider;
        Action<string> m_OnQueryChanged;
        Action<string> m_OnSubmit;
        string m_Buffer = "";
        string m_LivePartialSent = "";
        string m_SubmitLabel = "Cerca";
        bool m_Shift;
        bool m_KeysMode;
        bool m_WasDictating;

        public RectTransform Panel => m_Panel;
        public RectTransform VoiceRoot => m_VoiceRoot;
        public RectTransform KeysRoot => m_KeysRoot;
        public bool IsKeysMode => m_KeysMode;
        public bool IsOpen => m_Panel != null && M3Fade.IsShown(m_Panel.gameObject);
        public M3Button DictationButton => m_VoiceMicButton;
        public string PreviewTextValue => "";

        public static EnvironmentSearchKeyboard Create(Transform parent, Func<Transform> headProvider,
            Action<string> onQueryChanged, string placeholder = null, Action<string> onSubmit = null,
            string submitLabel = null)
        {
            var panel = WorldUi.Panel("Environment Search Keyboard", parent, k_VoicePanelSize, k_DefaultDistance,
                radius: 44f, scaleFactor: 0.72f);
            var kb = panel.gameObject.AddComponent<EnvironmentSearchKeyboard>();
            kb.m_Panel = panel;
            kb.m_HeadProvider = headProvider;
            kb.m_OnQueryChanged = onQueryChanged;
            kb.m_OnSubmit = onSubmit;
            if (!string.IsNullOrWhiteSpace(submitLabel))
                kb.m_SubmitLabel = submitLabel;
            kb.BuildUi();
            FloatingWindowHandle.Configure(panel, kb.Hide, restoreOnRecenter: false);
            UiRenderQueue.ApplyRecursive(panel, UiRenderQueue.k_PalmOverlayQueue);
            panel.gameObject.SetActive(false);
            return kb;
        }

        public void Toggle()
        {
            if (IsOpen)
                Hide();
            else
                Show();
        }

        public void SetQuery(string query)
        {
            m_Buffer = query ?? "";
            m_LivePartialSent = "";
        }

        public void Show()
        {
            SetKeysMode(false);
            var head = m_HeadProvider?.Invoke();
            if (head != null)
                WorldUi.PlaceInFront(m_Panel, head, k_DefaultDistance, k_DefaultPitch);
            M3Fade.Show(m_Panel.gameObject);
            UiRenderQueue.ApplyRecursive(m_Panel, UiRenderQueue.k_PalmOverlayQueue);
        }

        public void Hide()
        {
            CommitLiveDictation();
            VoiceDictation.Stop(this);
            UpdateDictationVisuals(forceReset: true);
            if (!IsOpen)
                return;
            M3Fade.Hide(m_Panel.gameObject);
        }

        public void SwitchToKeysMode() => SetKeysMode(true);

        public void SwitchToVoiceMode() => SetKeysMode(false);

        public void SetKeysMode(bool keysMode)
        {
            m_KeysMode = keysMode;
            if (m_Panel != null)
                m_Panel.sizeDelta = keysMode ? k_KeysPanelSize : k_VoicePanelSize;
            if (m_VoiceRoot != null)
                m_VoiceRoot.gameObject.SetActive(!keysMode);
            if (m_KeysRoot != null)
                m_KeysRoot.gameObject.SetActive(keysMode);
            UpdateDictationVisuals(forceReset: false);
        }

        void OnDestroy() => VoiceDictation.Stop(this);

        void Update()
        {
            if (!IsOpen)
                return;
            if (ReferenceEquals(VoiceDictation.ActiveOwner, this) || VoiceDictation.IsListening)
                VoiceDictation.Poll();
            UpdateDictationVisuals(forceReset: false);
        }

        void BuildUi()
        {
            BuildVoiceScreen();
            BuildKeysScreen();
            SetKeysMode(false);
        }

        void BuildVoiceScreen()
        {
            m_VoiceRoot = M3.Group("Voice Screen", m_Panel, Vector2.zero, k_VoicePanelSize);

            M3.IconButton("Voice_Close", m_VoiceRoot, "close", M3Button.Variant.Tonal,
                new Vector2(212f, 74f), Hide, 36f);

            m_VoiceMicButton = M3.IconButton("Voice_Mic", m_VoiceRoot, "mic", M3Button.Variant.Tonal,
                new Vector2(0f, 34f), OnVoiceDictationClicked, 84f);
            if (m_VoiceMicButton != null)
            {
                m_VoiceMicHalo = M3.Surface("VoiceMicHalo", (RectTransform)m_VoiceMicButton.transform, Vector2.zero,
                    new Vector2(102f, 102f), new Color(0.35f, 0.84f, 1f, 0f), M3Theme.k_ShapeFull,
                    raycastTarget: false, style: VisionSurfaceStyle.Glossy);
                m_VoiceMicHalo.transform.SetAsFirstSibling();
            }

            var toKeys = M3.Button("Voice_ToKeys", m_VoiceRoot, "Tasti", M3Button.Variant.Tonal,
                new Vector2(-170f, -58f), SwitchToKeysMode, "keyboard", width: 98f);
            SizeActionButton(toKeys, 98f);

            M3.Key("Voice_Spazio", m_VoiceRoot, "Spazio", M3Button.Variant.Tonal,
                new Vector2(-60f, -58f), new Vector2(104f, k_KeyHeight), () => TypeChar(" "));
            M3.Key("Voice_Canc", m_VoiceRoot, "Canc", M3Button.Variant.Outlined,
                new Vector2(52f, -58f), new Vector2(102f, k_KeyHeight), Backspace);
            M3.Key("Voice_ACapo", m_VoiceRoot, "A capo", M3Button.Variant.Filled,
                new Vector2(166f, -58f), new Vector2(108f, k_KeyHeight), Submit);
        }

        void BuildKeysScreen()
        {
            m_KeysRoot = M3.Group("Keys Screen", m_Panel, Vector2.zero, k_KeysPanelSize);

            BuildRow(108f, new (string label, float width, Action onClick, M3Button.Variant variant)[]
            {
                ("1", 64f, () => TypeChar("1"), M3Button.Variant.Tonal),
                ("2", 64f, () => TypeChar("2"), M3Button.Variant.Tonal),
                ("3", 64f, () => TypeChar("3"), M3Button.Variant.Tonal),
                ("4", 64f, () => TypeChar("4"), M3Button.Variant.Tonal),
                ("5", 64f, () => TypeChar("5"), M3Button.Variant.Tonal),
                ("6", 64f, () => TypeChar("6"), M3Button.Variant.Tonal),
                ("7", 64f, () => TypeChar("7"), M3Button.Variant.Tonal),
                ("8", 64f, () => TypeChar("8"), M3Button.Variant.Tonal),
                ("9", 64f, () => TypeChar("9"), M3Button.Variant.Tonal),
                ("0", 64f, () => TypeChar("0"), M3Button.Variant.Tonal),
                ("Canc", 94f, Backspace, M3Button.Variant.Outlined),
            });

            BuildLetterRow(54f, new[] { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p" }, 74f);
            BuildLetterRow(0f, new[] { "a", "s", "d", "f", "g", "h", "j", "k", "l", "-" }, 74f);
            BuildShiftRow(-54f);

            m_KeysVoiceButton = M3.Button("Key_ToVoice", m_KeysRoot, "Voce", M3Button.Variant.Tonal,
                new Vector2(-341f, -108f), SwitchToVoiceMode, "mic", width: 112f);
            SizeActionButton(m_KeysVoiceButton, 112f);

            M3.Key("Key_Spazio", m_KeysRoot, "Spazio", M3Button.Variant.Tonal,
                new Vector2(-88f, -108f), new Vector2(382f, k_KeyHeight), () => TypeChar(" "));
            M3.Key("Key_Cerca", m_KeysRoot, m_SubmitLabel, M3Button.Variant.Filled,
                new Vector2(227f, -108f), new Vector2(236f, k_KeyHeight), Submit);
            M3.IconButton("Close", m_KeysRoot, "close", M3Button.Variant.Tonal,
                new Vector2(375f, -108f), Hide, 44f);
        }

        static void SizeActionButton(M3Button btn, float width)
        {
            if (btn == null)
                return;
            if (btn.transform is RectTransform rt)
                rt.sizeDelta = new Vector2(width, k_KeyHeight);
            if (btn.Container != null)
                btn.Container.rectTransform.sizeDelta = new Vector2(width, k_KeyHeight);
        }

        void BuildRow(float y, (string label, float width, Action onClick, M3Button.Variant variant)[] keys)
        {
            var total = (keys.Length - 1) * k_KeyGap;
            for (var i = 0; i < keys.Length; i++)
                total += keys[i].width;
            var cursorX = -total * 0.5f;
            for (var i = 0; i < keys.Length; i++)
            {
                var k = keys[i];
                var centerX = cursorX + k.width * 0.5f;
                M3.Key($"Key_{k.label}", m_KeysRoot, k.label, k.variant, new Vector2(centerX, y),
                    new Vector2(k.width, k_KeyHeight), () => k.onClick());
                cursorX += k.width + k_KeyGap;
            }
        }

        void BuildLetterRow(float y, string[] keys, float keyWidth)
        {
            var total = keys.Length * keyWidth + (keys.Length - 1) * k_KeyGap;
            var cursorX = -total * 0.5f;
            for (var i = 0; i < keys.Length; i++)
            {
                var lower = keys[i];
                var upper = lower.ToUpperInvariant();
                var centerX = cursorX + keyWidth * 0.5f;
                var btn = M3.Key($"Key_{lower}", m_KeysRoot, lower, M3Button.Variant.Tonal, new Vector2(centerX, y),
                    new Vector2(keyWidth, k_KeyHeight), () => TypeChar(m_Shift ? upper : lower));
                if (lower != upper)
                    m_LetterKeys.Add((btn, lower, upper));
                cursorX += keyWidth + k_KeyGap;
            }
        }

        void BuildShiftRow(float y)
        {
            var letters = new[] { "z", "x", "c", "v", "b", "n", "m" };
            const float shiftW = 104f;
            const float letterW = 72f;
            const float symW = 66f;
            var total = shiftW + letters.Length * letterW + symW * 2f + 9f * k_KeyGap;
            var cursorX = -total * 0.5f;

            m_ShiftButton = M3.Key("Key_Shift", m_KeysRoot, "Maiusc", M3Button.Variant.Outlined,
                new Vector2(cursorX + shiftW * 0.5f, y), new Vector2(shiftW, k_KeyHeight), ToggleShift);
            cursorX += shiftW + k_KeyGap;

            for (var i = 0; i < letters.Length; i++)
            {
                var lower = letters[i];
                var upper = lower.ToUpperInvariant();
                var btn = M3.Key($"Key_{lower}", m_KeysRoot, lower, M3Button.Variant.Tonal,
                    new Vector2(cursorX + letterW * 0.5f, y), new Vector2(letterW, k_KeyHeight),
                    () => TypeChar(m_Shift ? upper : lower));
                m_LetterKeys.Add((btn, lower, upper));
                cursorX += letterW + k_KeyGap;
            }

            M3.Key("Key_Underscore", m_KeysRoot, "_", M3Button.Variant.Tonal,
                new Vector2(cursorX + symW * 0.5f, y), new Vector2(symW, k_KeyHeight), () => TypeChar("_"));
            cursorX += symW + k_KeyGap;

            M3.Key("Key_Apostrophe", m_KeysRoot, "'", M3Button.Variant.Tonal,
                new Vector2(cursorX + symW * 0.5f, y), new Vector2(symW, k_KeyHeight), () => TypeChar("'"));
        }

        void ToggleShift()
        {
            m_Shift = !m_Shift;
            if (m_ShiftButton != null)
                m_ShiftButton.Selected = m_Shift;
            for (var i = 0; i < m_LetterKeys.Count; i++)
            {
                var (btn, lower, upper) = m_LetterKeys[i];
                btn.Text = m_Shift ? upper : lower;
            }
        }

        void TypeChar(string ch)
        {
            if (string.IsNullOrEmpty(ch))
                return;
            CommitLiveDictation();
            m_Buffer += ch;
            m_OnQueryChanged?.Invoke(m_Buffer);
        }

        void CommitLiveDictation()
        {
            if (!string.IsNullOrEmpty(m_LivePartialSent))
            {
                m_Buffer += m_LivePartialSent;
                m_LivePartialSent = "";
            }
        }

        public void OnVoiceDictationClicked()
        {
            if (ReferenceEquals(VoiceDictation.ActiveOwner, this) && VoiceDictation.IsListening)
            {
                CommitLiveDictation();
                VoiceDictation.Stop(this);
                UpdateDictationVisuals(forceReset: true);
                return;
            }
            m_LivePartialSent = "";
            VoiceDictation.Toggle(this, OnVoiceFinalText, OnVoicePartialText);
            UpdateDictationVisuals(forceReset: false);
        }

        public void OnVoicePartialText(string partial)
        {
            if (!ReferenceEquals(VoiceDictation.ActiveOwner, this))
                return;
            var targetChunk = VoiceDictation.FormatDictatedAppend(m_Buffer, partial ?? "");
            if (!string.IsNullOrEmpty(targetChunk))
            {
                m_LivePartialSent = targetChunk;
                m_OnQueryChanged?.Invoke(m_Buffer + m_LivePartialSent);
            }
        }

        public void OnVoiceFinalText(string spoken)
        {
            var chunk = VoiceDictation.FormatDictatedAppend(m_Buffer, spoken);
            if (!string.IsNullOrEmpty(chunk))
            {
                m_Buffer += chunk;
                m_LivePartialSent = "";
                m_OnQueryChanged?.Invoke(m_Buffer);
            }
            else
            {
                CommitLiveDictation();
            }
        }

        public void RefreshDictationVisuals(bool forceReset = false) => UpdateDictationVisuals(forceReset);

        void UpdateDictationVisuals(bool forceReset)
        {
            if (m_VoiceMicButton == null)
                return;
            var listeningHere = !forceReset && ReferenceEquals(VoiceDictation.ActiveOwner, this) && VoiceDictation.IsListening;
            if (listeningHere || m_WasDictating || forceReset)
            {
                var (containerColor, haloColor, haloScale) = VoiceDictation.ComputeButtonVisuals(
                    listeningHere, VoiceDictation.VoiceLevel01, Time.unscaledTime);
                ApplyDictationTint(m_VoiceMicButton, listeningHere, forceReset, containerColor);
                ApplyDictationTint(m_KeysVoiceButton, listeningHere, forceReset, containerColor);
                if (m_VoiceMicHalo != null)
                {
                    m_VoiceMicHalo.color = haloColor;
                    m_VoiceMicHalo.rectTransform.localScale = new Vector3(haloScale, haloScale, 1f);
                }
                m_WasDictating = listeningHere;
            }
        }

        static void ApplyDictationTint(M3Button btn, bool listening, bool forceReset, Color containerColor)
        {
            if (btn == null)
                return;
            if (btn.Container != null)
                btn.Container.color = containerColor;
            if (btn.IconGraphic != null)
                btn.IconGraphic.color = listening ? Color.white : M3Theme.OnSecondaryContainer;
            if (btn.Label != null)
                btn.Label.color = listening ? Color.white : M3Theme.OnSecondaryContainer;
            if (!listening && !forceReset)
                btn.Apply();
        }

        void Backspace()
        {
            CommitLiveDictation();
            if (m_Buffer.Length > 0)
            {
                m_Buffer = m_Buffer.Substring(0, m_Buffer.Length - 1);
                m_OnQueryChanged?.Invoke(m_Buffer);
            }
        }

        public void Submit()
        {
            var wasDictating = ReferenceEquals(VoiceDictation.ActiveOwner, this) && VoiceDictation.IsListening;
            CommitLiveDictation();
            if (wasDictating)
            {
                VoiceDictation.Stop(this);
                UpdateDictationVisuals(forceReset: true);
            }
            m_OnQueryChanged?.Invoke(m_Buffer);
            m_OnSubmit?.Invoke(m_Buffer);
            Hide();
        }
    }
}
