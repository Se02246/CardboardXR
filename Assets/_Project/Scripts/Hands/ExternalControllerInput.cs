using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CardboardXR.Hands
{
    // Canonical Joy-Con button indices (bit positions matching ExternalInputBridge.java)
    public enum JoyConButton
    {
        ZR = 0,
        ZL = 1,
        R = 2,
        L = 3,
        A = 4,
        B = 5,
        X = 6,
        Y = 7,
        Plus = 8,
        Minus = 9,
        Home = 10,
        Capture = 11,
        StickClick = 12,
        DpadUp = 13,
        DpadDown = 14,
        DpadLeft = 15,
        DpadRight = 16,
        SR = 17,
        SL = 18,
    }

    public enum JoyConAction
    {
        None = 0,
        Pinch = 1,
        AppBack = 2,
        AppList = 3,
        NotificationCenter = 4,
        ControlCenter = 5,
        CloseApp = 6,
        RecenterCursor = 7,
    }

    /// <summary>
    /// Persistent PlayerPrefs-backed remapping table for Switch 1 & 2 Joy-Con buttons,
    /// plus interactive learn-mode capture.
    /// </summary>
    public static class JoyConMappingStore
    {
        const string k_PrefPrefix = "CardboardXR.JoyConMap.";
        const int k_ButtonCount = 19;
        const float k_LearnTimeoutSeconds = 6.0f;

        static readonly JoyConAction[] s_Bindings = new JoyConAction[k_ButtonCount];
        static bool s_Loaded;
        static JoyConAction s_LearningAction = JoyConAction.None;
        static float s_LearnDeadline;

        public static JoyConAction LearningAction
        {
            get
            {
                if (s_LearningAction != JoyConAction.None && Time.unscaledTime > s_LearnDeadline)
                    s_LearningAction = JoyConAction.None;
                return s_LearningAction;
            }
        }

        public static JoyConAction DefaultActionFor(JoyConButton button) => button switch
        {
            JoyConButton.ZR or JoyConButton.ZL => JoyConAction.Pinch,
            JoyConButton.B or JoyConButton.DpadDown => JoyConAction.AppBack,
            JoyConButton.Home or JoyConButton.X or JoyConButton.DpadUp => JoyConAction.AppList,
            JoyConButton.Y or JoyConButton.DpadLeft => JoyConAction.NotificationCenter,
            JoyConButton.Plus or JoyConButton.Minus or JoyConButton.DpadRight => JoyConAction.ControlCenter,
            JoyConButton.A or JoyConButton.Capture => JoyConAction.CloseApp,
            JoyConButton.StickClick or JoyConButton.R or JoyConButton.L => JoyConAction.RecenterCursor,
            _ => JoyConAction.None,
        };

        public static string ButtonDisplayName(JoyConButton button) => button switch
        {
            JoyConButton.ZR => "ZR",
            JoyConButton.ZL => "ZL",
            JoyConButton.R => "R",
            JoyConButton.L => "L",
            JoyConButton.A => "A",
            JoyConButton.B => "B",
            JoyConButton.X => "X",
            JoyConButton.Y => "Y",
            JoyConButton.Plus => "+",
            JoyConButton.Minus => "−",
            JoyConButton.Home => "Home",
            JoyConButton.Capture => "Cattura",
            JoyConButton.StickClick => "Stick",
            JoyConButton.DpadUp => "Su",
            JoyConButton.DpadDown => "Giù",
            JoyConButton.DpadLeft => "Sinistra",
            JoyConButton.DpadRight => "Destra",
            JoyConButton.SR => "SR",
            JoyConButton.SL => "SL",
            _ => button.ToString(),
        };

        public static string ActionDisplayName(JoyConAction action) => action switch
        {
            JoyConAction.Pinch => "Pinch / Trascina",
            JoyConAction.AppBack => "Indietro App",
            JoyConAction.AppList => "Lista App",
            JoyConAction.NotificationCenter => "Centro Notifiche",
            JoyConAction.ControlCenter => "Centro Controllo",
            JoyConAction.CloseApp => "Chiudi App",
            JoyConAction.RecenterCursor => "Ricentra Cursore",
            _ => "Nessuno",
        };

        static void EnsureLoaded()
        {
            if (s_Loaded)
                return;
            s_Loaded = true;
            for (var i = 0; i < k_ButtonCount; i++)
            {
                var btn = (JoyConButton)i;
                var key = k_PrefPrefix + i;
                s_Bindings[i] = PlayerPrefs.HasKey(key)
                    ? (JoyConAction)Mathf.Clamp(PlayerPrefs.GetInt(key, (int)DefaultActionFor(btn)), 0, (int)JoyConAction.RecenterCursor)
                    : DefaultActionFor(btn);
            }
        }

        public static JoyConAction GetAction(JoyConButton button)
        {
            EnsureLoaded();
            var idx = (int)button;
            return idx is >= 0 and < k_ButtonCount ? s_Bindings[idx] : JoyConAction.None;
        }

        public static void SetAction(JoyConButton button, JoyConAction action)
        {
            EnsureLoaded();
            var idx = (int)button;
            if (idx < 0 || idx >= k_ButtonCount)
                return;
            s_Bindings[idx] = action;
            PlayerPrefs.SetInt(k_PrefPrefix + idx, (int)action);
            PlayerPrefs.Save();
        }

        public static void ResetDefaults()
        {
            s_Loaded = true;
            s_LearningAction = JoyConAction.None;
            for (var i = 0; i < k_ButtonCount; i++)
            {
                var def = DefaultActionFor((JoyConButton)i);
                s_Bindings[i] = def;
                PlayerPrefs.DeleteKey(k_PrefPrefix + i);
            }
            PlayerPrefs.Save();
        }

        public static void BeginLearnAction(JoyConAction action)
        {
            EnsureLoaded();
            s_LearningAction = action;
            s_LearnDeadline = Time.unscaledTime + k_LearnTimeoutSeconds;
        }

        public static void CancelLearn() => s_LearningAction = JoyConAction.None;

        public static bool TryCaptureButton(JoyConButton button)
        {
            var target = LearningAction;
            if (target == JoyConAction.None)
                return false;
            SetAction(button, target);
            s_LearningAction = JoyConAction.None;
            return true;
        }

        public static bool TryProcessLearnMask(int downMask)
        {
            if (LearningAction == JoyConAction.None || downMask == 0)
                return false;
            for (var i = 0; i < k_ButtonCount; i++)
            {
                if ((downMask & (1 << i)) != 0)
                    return TryCaptureButton((JoyConButton)i);
            }
            return false;
        }

        // Cycles the main quick binding cleanly when user taps "Cambia" without holding a hardware button.
        public static void CyclePresetBinding(JoyConAction action)
        {
            EnsureLoaded();
            JoyConButton[][] presets = action switch
            {
                JoyConAction.Pinch => new[] { new[] { JoyConButton.ZR, JoyConButton.ZL }, new[] { JoyConButton.R, JoyConButton.L }, new[] { JoyConButton.A } },
                JoyConAction.AppBack => new[] { new[] { JoyConButton.B, JoyConButton.DpadDown }, new[] { JoyConButton.Y, JoyConButton.DpadLeft }, new[] { JoyConButton.Minus } },
                JoyConAction.AppList => new[] { new[] { JoyConButton.Home, JoyConButton.X, JoyConButton.DpadUp }, new[] { JoyConButton.Plus }, new[] { JoyConButton.SR } },
                JoyConAction.NotificationCenter => new[] { new[] { JoyConButton.Y, JoyConButton.DpadLeft }, new[] { JoyConButton.Minus }, new[] { JoyConButton.Capture } },
                JoyConAction.ControlCenter => new[] { new[] { JoyConButton.Plus, JoyConButton.Minus, JoyConButton.DpadRight }, new[] { JoyConButton.X }, new[] { JoyConButton.SL } },
                JoyConAction.CloseApp => new[] { new[] { JoyConButton.A, JoyConButton.Capture }, new[] { JoyConButton.B }, new[] { JoyConButton.Home } },
                JoyConAction.RecenterCursor => new[] { new[] { JoyConButton.StickClick, JoyConButton.R, JoyConButton.L }, new[] { JoyConButton.SL, JoyConButton.SR }, new[] { JoyConButton.X } },
                _ => new[] { new[] { JoyConButton.A } },
            };

            // Pick next preset whose primary button isn't already bound to this action.
            var nextIdx = 0;
            for (var p = 0; p < presets.Length; p++)
            {
                if (GetAction(presets[p][0]) == action)
                {
                    nextIdx = (p + 1) % presets.Length;
                    break;
                }
            }
            for (var i = 0; i < k_ButtonCount; i++)
            {
                if (s_Bindings[i] == action)
                    SetAction((JoyConButton)i, JoyConAction.None);
            }
            foreach (var b in presets[nextIdx])
                SetAction(b, action);
        }

        public static string GetBoundButtonsSummary(JoyConAction action)
        {
            EnsureLoaded();
            var list = new List<string>();
            for (var i = 0; i < k_ButtonCount; i++)
            {
                if (s_Bindings[i] == action)
                    list.Add(ButtonDisplayName((JoyConButton)i));
            }
            return list.Count > 0 ? string.Join(" / ", list) : "Nessuno";
        }
    }

    /// <summary>
    /// Unity runtime interface to ExternalInputBridge (Bluetooth selfie shutter remotes +
    /// Nintendo Switch 1/2 Joy-Con HID & BLE IMU controllers) with Input System Gamepad fallback.
    /// </summary>
    public static class ExternalControllerInput
    {
        const string k_SelfiePrefKey = "CardboardXR.SelfieRemoteEnabled";
        const string k_JoyConCursorPrefKey = "CardboardXR.JoyConCursorEnabled";
        const string k_JoyConInvertYPrefKey = "CardboardXR.JoyConInvertY";
        const int k_ButtonCount = 19;

        static bool s_PrefsLoaded;
        static bool s_SelfieEnabled = true;
        static bool s_JoyConCursorEnabled = true;
        static bool s_JoyConInvertY;

#if UNITY_ANDROID && !UNITY_EDITOR
        const string k_BridgeClass = "com.brenpoly.cardboardxr.input.ExternalInputBridge";
        static AndroidJavaClass s_Bridge;
        static bool s_BridgeFailed;
#endif
        static int s_PrevFallbackMask;
        static int s_TriggeredActionMask;

        public static int ShutterDowns { get; private set; }
        public static int ShutterUps { get; private set; }
        public static bool IsShutterHeld { get; private set; }

        public static int JoyConPinchDowns { get; private set; }
        public static int JoyConPinchUps { get; private set; }
        public static bool IsJoyConPinchHeld { get; private set; }

        public static bool IsJoyConConnected { get; private set; }
        public static bool IsJoyConSwitch2 { get; private set; }
        public static bool HasJoyConImu { get; private set; }
        public static string JoyConName { get; private set; } = "";
        public static bool IsScanningJoyCon2 { get; private set; }
        public static string ScanStatus { get; private set; } = "Inattivo";

        public static Vector2 JoyConGyroDeltaRad { get; private set; }
        public static Vector2 JoyConStick { get; private set; }

        static void EnsurePrefsLoaded()
        {
            if (s_PrefsLoaded)
                return;
            s_PrefsLoaded = true;
            s_SelfieEnabled = PlayerPrefs.GetInt(k_SelfiePrefKey, 1) != 0;
            s_JoyConCursorEnabled = PlayerPrefs.GetInt(k_JoyConCursorPrefKey, 1) != 0;
            s_JoyConInvertY = PlayerPrefs.GetInt(k_JoyConInvertYPrefKey, 0) != 0;
        }

        public static bool SelfieRemoteEnabled
        {
            get { EnsurePrefsLoaded(); return s_SelfieEnabled; }
        }

        public static void SetSelfieRemoteEnabled(bool enabled)
        {
            EnsurePrefsLoaded();
            s_SelfieEnabled = enabled;
            PlayerPrefs.SetInt(k_SelfiePrefKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
#if UNITY_ANDROID && !UNITY_EDITOR
            if (EnsureBridge())
            {
                try { s_Bridge.CallStatic("setSelfieRemoteEnabled", enabled); }
                catch (Exception) { }
            }
#endif
        }

        public static bool JoyConCursorEnabled
        {
            get { EnsurePrefsLoaded(); return s_JoyConCursorEnabled; }
        }

        public static void SetJoyConCursorEnabled(bool enabled)
        {
            EnsurePrefsLoaded();
            s_JoyConCursorEnabled = enabled;
            PlayerPrefs.SetInt(k_JoyConCursorPrefKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static bool JoyConInvertY
        {
            get { EnsurePrefsLoaded(); return s_JoyConInvertY; }
        }

        public static void SetJoyConInvertY(bool invert)
        {
            EnsurePrefsLoaded();
            s_JoyConInvertY = invert;
            PlayerPrefs.SetInt(k_JoyConInvertYPrefKey, invert ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static bool HasActionTriggered(JoyConAction action) =>
            action != JoyConAction.None && (s_TriggeredActionMask & (1 << (int)action)) != 0;

        public static void StartJoyCon2Scan()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (EnsureBridge())
            {
                try { s_Bridge.CallStatic("startJoyCon2Scan"); }
                catch (Exception e) { Debug.LogWarning($"[Input] BLE scan failed: {e.Message}"); }
            }
#endif
        }

        public static void StopJoyCon2Scan()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (EnsureBridge())
            {
                try { s_Bridge.CallStatic("stopJoyCon2Scan"); }
                catch (Exception) { }
            }
#endif
        }

        public static void DisconnectJoyCon2()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (EnsureBridge())
            {
                try { s_Bridge.CallStatic("disconnectJoyCon2"); }
                catch (Exception) { }
            }
#endif
        }

        public static void Poll()
        {
            EnsurePrefsLoaded();
            ShutterDowns = 0;
            ShutterUps = 0;
            JoyConPinchDowns = 0;
            JoyConPinchUps = 0;
            JoyConGyroDeltaRad = Vector2.zero;
            JoyConStick = Vector2.zero;
            s_TriggeredActionMask = 0;

            var btnDownMask = 0;
            var btnUpMask = 0;
            var btnHeldMask = 0;

#if UNITY_ANDROID && !UNITY_EDITOR
            if (EnsureBridge())
            {
                try
                {
                    if (s_SelfieEnabled)
                    {
                        ShutterDowns = s_Bridge.CallStatic<int>("pollShutterDowns");
                        ShutterUps = s_Bridge.CallStatic<int>("pollShutterUps");
                        IsShutterHeld = s_Bridge.CallStatic<bool>("isShutterHeld");
                    }
                    else
                    {
                        s_Bridge.CallStatic<int>("pollShutterDowns");
                        s_Bridge.CallStatic<int>("pollShutterUps");
                        IsShutterHeld = false;
                    }

                    IsJoyConConnected = s_Bridge.CallStatic<bool>("isJoyConConnected");
                    IsJoyConSwitch2 = s_Bridge.CallStatic<bool>("isJoyConSwitch2");
                    HasJoyConImu = s_Bridge.CallStatic<bool>("hasJoyConImu");
                    JoyConName = s_Bridge.CallStatic<string>("getJoyConName") ?? "";
                    IsScanningJoyCon2 = s_Bridge.CallStatic<bool>("isScanningJoyCon2");
                    ScanStatus = s_Bridge.CallStatic<string>("getScanStatus") ?? "Inattivo";

                    btnHeldMask = s_Bridge.CallStatic<int>("getJoyConButtonMask");
                    btnDownMask = s_Bridge.CallStatic<int>("pollJoyConButtonDownMask");
                    btnUpMask = s_Bridge.CallStatic<int>("pollJoyConButtonUpMask");

                    var yawMicro = s_Bridge.CallStatic<int>("pollJoyConGyroYawMicro");
                    var pitchMicro = s_Bridge.CallStatic<int>("pollJoyConGyroPitchMicro");
                    var ySign = s_JoyConInvertY ? -1f : 1f;
                    JoyConGyroDeltaRad = new Vector2(yawMicro * 1e-6f, pitchMicro * 1e-6f * ySign);
                    JoyConStick = new Vector2(
                        s_Bridge.CallStatic<float>("getJoyConStickX"),
                        s_Bridge.CallStatic<float>("getJoyConStickY"));
                }
                catch (Exception e)
                {
                    s_BridgeFailed = true;
                    Debug.LogWarning($"[Input] ExternalInputBridge poll failed: {e.Message}");
                }
            }
#endif

            // Unity Input System Gamepad fallback (works in Editor or for generic HID controllers without Java events)
            var gp = Gamepad.current;
            if (gp != null)
            {
                if (!IsJoyConConnected)
                {
                    var name = gp.displayName ?? gp.name ?? "";
                    if (name.IndexOf("Joy-Con", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Nintendo", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("Switch", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        IsJoyConConnected = true;
                        JoyConName = name;
                    }
                }

                var fbMask = ReadFallbackGamepadMask(gp);
                var diff = fbMask ^ s_PrevFallbackMask;
                s_PrevFallbackMask = fbMask;
                btnHeldMask |= fbMask;
                btnDownMask |= (diff & fbMask);
                btnUpMask |= (diff & ~fbMask);

                if (JoyConStick.sqrMagnitude < 0.01f)
                {
                    var ls = gp.leftStick.ReadValue();
                    var rs = gp.rightStick.ReadValue();
                    JoyConStick = ls.sqrMagnitude >= rs.sqrMagnitude ? ls : rs;
                }
            }
            else
            {
                s_PrevFallbackMask = 0;
            }

            if (JoyConMappingStore.LearningAction != JoyConAction.None && btnDownMask != 0)
            {
                JoyConMappingStore.TryProcessLearnMask(btnDownMask);
                IsJoyConPinchHeld = false;
                return;
            }

            var pinchHeld = false;
            for (var i = 0; i < k_ButtonCount; i++)
            {
                var bit = 1 << i;
                var action = JoyConMappingStore.GetAction((JoyConButton)i);
                if (action == JoyConAction.None)
                    continue;

                if (action == JoyConAction.Pinch)
                {
                    if ((btnDownMask & bit) != 0) JoyConPinchDowns++;
                    if ((btnUpMask & bit) != 0) JoyConPinchUps++;
                    if ((btnHeldMask & bit) != 0) pinchHeld = true;
                }
                else if ((btnDownMask & bit) != 0)
                {
                    s_TriggeredActionMask |= 1 << (int)action;
                }
            }
            IsJoyConPinchHeld = pinchHeld;
        }

        static int ReadFallbackGamepadMask(Gamepad gp)
        {
            var m = 0;
            if (gp.rightTrigger.isPressed) m |= 1 << (int)JoyConButton.ZR;
            if (gp.leftTrigger.isPressed) m |= 1 << (int)JoyConButton.ZL;
            if (gp.rightShoulder.isPressed) m |= 1 << (int)JoyConButton.R;
            if (gp.leftShoulder.isPressed) m |= 1 << (int)JoyConButton.L;
            if (gp.buttonEast.isPressed) m |= 1 << (int)JoyConButton.A;
            if (gp.buttonSouth.isPressed) m |= 1 << (int)JoyConButton.B;
            if (gp.buttonNorth.isPressed) m |= 1 << (int)JoyConButton.X;
            if (gp.buttonWest.isPressed) m |= 1 << (int)JoyConButton.Y;
            if (gp.startButton.isPressed) m |= 1 << (int)JoyConButton.Plus;
            if (gp.selectButton.isPressed) m |= 1 << (int)JoyConButton.Minus;
            if (gp.leftStickButton.isPressed || gp.rightStickButton.isPressed) m |= 1 << (int)JoyConButton.StickClick;
            if (gp.dpad.up.isPressed) m |= 1 << (int)JoyConButton.DpadUp;
            if (gp.dpad.down.isPressed) m |= 1 << (int)JoyConButton.DpadDown;
            if (gp.dpad.left.isPressed) m |= 1 << (int)JoyConButton.DpadLeft;
            if (gp.dpad.right.isPressed) m |= 1 << (int)JoyConButton.DpadRight;
            return m;
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        static bool EnsureBridge()
        {
            if (s_BridgeFailed)
                return false;
            if (s_Bridge != null)
                return true;
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                s_Bridge = new AndroidJavaClass(k_BridgeClass);
                s_Bridge.CallStatic("start", activity);
                s_Bridge.CallStatic("setSelfieRemoteEnabled", s_SelfieEnabled);
                return true;
            }
            catch (Exception e)
            {
                s_BridgeFailed = true;
                Debug.LogWarning($"[Input] ExternalInputBridge unavailable: {e.Message}");
                return false;
            }
        }
#endif
    }
}
