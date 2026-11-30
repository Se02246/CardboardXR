package com.brenpoly.cardboardxr.input;

import android.Manifest;
import android.annotation.SuppressLint;
import android.app.Activity;
import android.bluetooth.BluetoothAdapter;
import android.bluetooth.BluetoothDevice;
import android.bluetooth.BluetoothGatt;
import android.bluetooth.BluetoothGattCallback;
import android.bluetooth.BluetoothGattCharacteristic;
import android.bluetooth.BluetoothGattDescriptor;
import android.bluetooth.BluetoothGattService;
import android.bluetooth.BluetoothManager;
import android.bluetooth.BluetoothProfile;
import android.bluetooth.le.BluetoothLeScanner;
import android.bluetooth.le.ScanCallback;
import android.bluetooth.le.ScanResult;
import android.bluetooth.le.ScanSettings;
import android.content.Context;
import android.content.pm.PackageManager;
import android.hardware.Sensor;
import android.hardware.SensorEvent;
import android.hardware.SensorEventListener;
import android.hardware.SensorManager;
import android.hardware.input.InputManager;
import android.os.Build;
import android.os.Handler;
import android.os.HandlerThread;
import android.os.Looper;
import android.os.ParcelUuid;
import android.util.Log;
import android.util.SparseArray;
import android.view.InputDevice;
import android.view.KeyEvent;
import android.view.MotionEvent;
import android.view.Window;

import java.lang.ref.WeakReference;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Proxy;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.util.ArrayDeque;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.UUID;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Native Android external input bridge for CardboardXR:
 *  1) Bluetooth selfie shutter remotes (AB Shutter 3 / generic HID camera remotes):
 *     Intercepts VOLUME_UP/VOLUME_DOWN/CAMERA/ENTER/DPAD_CENTER/MEDIA_PLAY_PAUSE from external
 *     non-gamepad HID devices via Window.Callback, consumes them before volume/camera triggers,
 *     and reports press/release + hold state.
 *  2) Nintendo Switch 1 Joy-Con & Pro Controller (Bluetooth HID + Android 12+ InputDevice.getSensorManager IMU).
 *  3) Nintendo Switch 2 Joy-Con 2 (direct Android BLE GATT client targeting Nintendo Switch 2 service).
 */
public final class ExternalInputBridge {
    private static final String TAG = "CardboardXRInput";

    // Nintendo VID & Switch 2 BLE manufacturer ID
    private static final int NINTENDO_VENDOR_ID = 0x057E;
    private static final int SWITCH2_MANUFACTURER_ID = 0x0553;

    // Nintendo Switch 2 BLE GATT UUIDs
    private static final UUID SW2_SERVICE_UUID = UUID.fromString("ab7de9be-89fe-49ad-828f-118f09df7fd0");
    private static final UUID SW2_CHAR_COMMON_INPUT = UUID.fromString("ab7de9be-89fe-49ad-828f-118f09df7fd2");
    private static final UUID SW2_CHAR_JOYCON_L = UUID.fromString("cc1bbbb5-7354-4d32-a716-a81cb241a32a");
    private static final UUID SW2_CHAR_JOYCON_R = UUID.fromString("d5a9e01e-2ffc-4cca-b20c-8b67142bf442");
    private static final UUID SW2_CHAR_PRO2 = UUID.fromString("7492866c-ec3e-4619-8258-32755ffcc0f8");
    private static final UUID SW2_CHAR_COMMAND = UUID.fromString("649d4ac9-8eb7-4e6c-af44-1ea54fe5f005");
    private static final UUID CCCD_UUID = UUID.fromString("00002902-0000-1000-8000-00805f9b34fb");

    private static final byte[] SW2_CMD_ENABLE_IMU = new byte[] {
            0x0C, (byte) 0x91, 0x01, 0x02, 0x00, 0x04, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00
    };
    private static final byte[] SW2_CMD_ACTIVATE_FEATURES = new byte[] {
            0x0C, (byte) 0x91, 0x01, 0x04, 0x00, 0x04, 0x00, 0x00, 0x04, 0x00, 0x00, 0x00
    };

    // Canonical JoyConButton bit indices shared with ExternalControllerInput.cs
    public static final int BTN_ZR = 0;
    public static final int BTN_ZL = 1;
    public static final int BTN_R = 2;
    public static final int BTN_L = 3;
    public static final int BTN_A = 4;
    public static final int BTN_B = 5;
    public static final int BTN_X = 6;
    public static final int BTN_Y = 7;
    public static final int BTN_PLUS = 8;
    public static final int BTN_MINUS = 9;
    public static final int BTN_HOME = 10;
    public static final int BTN_CAPTURE = 11;
    public static final int BTN_STICK_CLICK = 12;
    public static final int BTN_DPAD_UP = 13;
    public static final int BTN_DPAD_DOWN = 14;
    public static final int BTN_DPAD_LEFT = 15;
    public static final int BTN_DPAD_RIGHT = 16;
    public static final int BTN_SR = 17;
    public static final int BTN_SL = 18;

    private static final float GYRO_DEADZONE_RAD_S = 0.024f;
    private static final float SW2_GYRO_RAD_PER_LSB = 34.8f / 32767f;
    private static final float SW2_ACCEL_G_PER_LSB = 1f / 4096f;
    private static final long GYRO_EMIT_INTERVAL_NS = 10_000_000L;
    private static final long BLE_SCAN_TIMEOUT_MS = 18_000L;

    private static final Object LOCK = new Object();
    private static WeakReference<Activity> sActivityRef;
    private static Window.Callback sOriginalCallback;
    private static Window.Callback sProxyCallback;
    private static InputManager sInputManager;
    private static HandlerThread sSensorThread;
    private static Handler sSensorHandler;
    private static final Handler MAIN_HANDLER = new Handler(Looper.getMainLooper());

    private static volatile boolean sStarted;
    private static volatile boolean sSelfieRemoteEnabled = true;

    // Selfie shutter state
    private static final Set<Integer> sHeldShutterKeys = new HashSet<>();
    private static final AtomicInteger sShutterDowns = new AtomicInteger();
    private static final AtomicInteger sShutterUps = new AtomicInteger();
    private static volatile boolean sShutterHeld;

    // Switch 1 HID state
    private static final SparseArray<SensorManager> sActiveHidSensors = new SparseArray<>();
    private static volatile int sHidJoyConDeviceId = -1;
    private static volatile String sHidJoyConName = "";
    private static volatile int sHidButtonMask;
    private static volatile float sHidStickX;
    private static volatile float sHidStickY;

    // Switch 2 BLE GATT state
    private static BluetoothLeScanner sScanner;
    private static BluetoothGatt sGatt;
    private static volatile boolean sBleScanning;
    private static volatile boolean sBleConnected;
    private static volatile boolean sBleHasImu;
    private static volatile String sBleJoyConName = "";
    private static volatile String sScanStatus = "Inattivo";
    private static volatile int sBleButtonMask;
    private static volatile float sBleStickX;
    private static volatile float sBleStickY;
    private static volatile boolean sBleLeftSide;
    private static final ArrayDeque<Runnable> sGattWriteQueue = new ArrayDeque<>();
    private static volatile boolean sGattWriteBusy;

    // Combined button edges & gyro integration
    private static int sLastCombinedMask;
    private static final AtomicInteger sButtonDownMask = new AtomicInteger();
    private static final AtomicInteger sButtonUpMask = new AtomicInteger();
    private static final AtomicInteger sGyroYawMicro = new AtomicInteger();
    private static final AtomicInteger sGyroPitchMicro = new AtomicInteger();

    // Shared gravity-aligned gyro filter
    private static final float[] sGrav = new float[] { 0f, 0f, 9.81f };
    private static boolean sHasGrav;
    private static long sLastGyroNs;
    private static long sLastGyroEmitNs;
    private static float sAccumYawRad;
    private static float sAccumPitchRad;
    private static boolean sHidHasImu;

    private ExternalInputBridge() {}

    public static void start(final Activity activity) {
        if (activity == null) return;
        synchronized (LOCK) {
            sActivityRef = new WeakReference<>(activity);
            if (!sStarted) {
                sStarted = true;
                sSensorThread = new HandlerThread("joycon-imu", android.os.Process.THREAD_PRIORITY_URGENT_DISPLAY);
                sSensorThread.start();
                sSensorHandler = new Handler(sSensorThread.getLooper());
                sInputManager = (InputManager) activity.getSystemService(Context.INPUT_SERVICE);
                if (sInputManager != null) {
                    sInputManager.registerInputDeviceListener(sInputDeviceListener, MAIN_HANDLER);
                }
            }
        }
        MAIN_HANDLER.post(() -> {
            installWindowCallback(activity);
            scanExistingInputDevices();
        });
        Log.i(TAG, "ExternalInputBridge started");
    }

    public static void stop() {
        stopJoyCon2Scan();
        disconnectJoyCon2();
        synchronized (LOCK) {
            sStarted = false;
            detachAllHidSensors();
            if (sInputManager != null) {
                try { sInputManager.unregisterInputDeviceListener(sInputDeviceListener); } catch (Throwable ignored) {}
                sInputManager = null;
            }
            if (sSensorThread != null) {
                sSensorThread.quitSafely();
                sSensorThread = null;
                sSensorHandler = null;
            }
            Activity activity = sActivityRef != null ? sActivityRef.get() : null;
            if (activity != null && sOriginalCallback != null && activity.getWindow() != null) {
                final Activity act = activity;
                final Window.Callback orig = sOriginalCallback;
                MAIN_HANDLER.post(() -> {
                    if (act.getWindow() != null && act.getWindow().getCallback() == sProxyCallback) {
                        act.getWindow().setCallback(orig);
                    }
                });
            }
            sOriginalCallback = null;
            sProxyCallback = null;
        }
    }

    public static void setSelfieRemoteEnabled(boolean enabled) {
        sSelfieRemoteEnabled = enabled;
        if (!enabled) {
            synchronized (LOCK) {
                sHeldShutterKeys.clear();
                if (sShutterHeld) {
                    sShutterHeld = false;
                    sShutterUps.incrementAndGet();
                }
            }
        }
    }

    private static void installWindowCallback(Activity activity) {
        Window window = activity.getWindow();
        if (window == null) return;
        Window.Callback current = window.getCallback();
        if (current == null || current == sProxyCallback) return;
        sOriginalCallback = current;
        sProxyCallback = (Window.Callback) Proxy.newProxyInstance(
                Window.Callback.class.getClassLoader(),
                new Class<?>[] { Window.Callback.class },
                (proxy, method, args) -> {
                    String name = method.getName();
                    if ("dispatchKeyEvent".equals(name) && args != null && args.length == 1 && args[0] instanceof KeyEvent) {
                        if (handleKeyEvent((KeyEvent) args[0])) {
                            return Boolean.TRUE;
                        }
                    } else if ("dispatchGenericMotionEvent".equals(name) && args != null && args.length == 1 && args[0] instanceof MotionEvent) {
                        if (handleGenericMotionEvent((MotionEvent) args[0])) {
                            return Boolean.TRUE;
                        }
                    }
                    try {
                        return method.invoke(sOriginalCallback, args);
                    } catch (InvocationTargetException e) {
                        Throwable cause = e.getCause();
                        if (cause != null) throw cause;
                        throw e;
                    }
                }
        );
        window.setCallback(sProxyCallback);
    }

    // -------------------------------------------------------------------------
    // Window Key & Motion Interception (Selfie Shutter + Switch 1 HID Joy-Con)
    // -------------------------------------------------------------------------

    private static boolean handleKeyEvent(KeyEvent event) {
        int keyCode = event.getKeyCode();
        InputDevice device = event.getDevice();

        if (isJoyConDevice(device)) {
            trackHidJoyConDevice(device);
            int bit = mapKeyCodeToJoyConBit(keyCode);
            if (bit >= 0) {
                if (event.getAction() == KeyEvent.ACTION_DOWN) {
                    if (event.getRepeatCount() == 0) {
                        setHidBit(bit, true);
                    }
                    return true;
                } else if (event.getAction() == KeyEvent.ACTION_UP) {
                    setHidBit(bit, false);
                    return true;
                }
            }
            // Swallow Back from Joy-Con so Android never exits the activity.
            if (keyCode == KeyEvent.KEYCODE_BACK) {
                return true;
            }
            return false;
        }

        if (!sSelfieRemoteEnabled || !isSelfieShutterEvent(keyCode, device)) {
            return false;
        }

        int action = event.getAction();
        synchronized (LOCK) {
            if (action == KeyEvent.ACTION_DOWN) {
                if (event.getRepeatCount() == 0) {
                    boolean wasEmpty = sHeldShutterKeys.isEmpty();
                    sHeldShutterKeys.add(keyCode);
                    if (wasEmpty && !sShutterHeld) {
                        sShutterHeld = true;
                        sShutterDowns.incrementAndGet();
                    }
                }
                return true;
            } else if (action == KeyEvent.ACTION_UP) {
                sHeldShutterKeys.remove(keyCode);
                if (sHeldShutterKeys.isEmpty() && sShutterHeld) {
                    sShutterHeld = false;
                    sShutterUps.incrementAndGet();
                }
                return true;
            }
        }
        return true;
    }

    private static boolean handleGenericMotionEvent(MotionEvent event) {
        InputDevice device = event.getDevice();
        if (!isJoyConDevice(device)) {
            return false;
        }
        trackHidJoyConDevice(device);

        float x = event.getAxisValue(MotionEvent.AXIS_X);
        float y = event.getAxisValue(MotionEvent.AXIS_Y);
        float z = event.getAxisValue(MotionEvent.AXIS_Z);
        float rz = event.getAxisValue(MotionEvent.AXIS_RZ);
        if (Math.abs(x) < 0.08f) x = Math.abs(z) >= 0.08f ? z : 0f;
        if (Math.abs(y) < 0.08f) y = Math.abs(rz) >= 0.08f ? rz : 0f;
        sHidStickX = x;
        sHidStickY = -y;

        float hatX = event.getAxisValue(MotionEvent.AXIS_HAT_X);
        float hatY = event.getAxisValue(MotionEvent.AXIS_HAT_Y);
        setHidBit(BTN_DPAD_LEFT, hatX < -0.5f);
        setHidBit(BTN_DPAD_RIGHT, hatX > 0.5f);
        setHidBit(BTN_DPAD_UP, hatY < -0.5f);
        setHidBit(BTN_DPAD_DOWN, hatY > 0.5f);

        float rt = Math.max(event.getAxisValue(MotionEvent.AXIS_RTRIGGER), event.getAxisValue(MotionEvent.AXIS_GAS));
        float lt = Math.max(event.getAxisValue(MotionEvent.AXIS_LTRIGGER), event.getAxisValue(MotionEvent.AXIS_BRAKE));
        if (rt > 0.01f || (sHidButtonMask & (1 << BTN_ZR)) != 0) {
            setHidBit(BTN_ZR, rt > 0.5f);
        }
        if (lt > 0.01f || (sHidButtonMask & (1 << BTN_ZL)) != 0) {
            setHidBit(BTN_ZL, lt > 0.5f);
        }
        return false;
    }

    private static boolean isSelfieShutterEvent(int keyCode, InputDevice device) {
        if (keyCode == KeyEvent.KEYCODE_CAMERA) {
            return true;
        }
        if (device == null || !device.isExternal()) {
            return false;
        }
        int sources = device.getSources();
        boolean isGamepad = (sources & InputDevice.SOURCE_GAMEPAD) == InputDevice.SOURCE_GAMEPAD
                || (sources & InputDevice.SOURCE_JOYSTICK) == InputDevice.SOURCE_JOYSTICK;
        if (isGamepad) {
            return false;
        }
        switch (keyCode) {
            case KeyEvent.KEYCODE_VOLUME_UP:
            case KeyEvent.KEYCODE_VOLUME_DOWN:
            case KeyEvent.KEYCODE_ENTER:
            case KeyEvent.KEYCODE_DPAD_CENTER:
            case KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE:
            case KeyEvent.KEYCODE_HEADSETHOOK:
                return true;
            default:
                return false;
        }
    }

    private static boolean isJoyConDevice(InputDevice device) {
        if (device == null) return false;
        if (device.getVendorId() == NINTENDO_VENDOR_ID) {
            return true;
        }
        String name = device.getName();
        if (name != null) {
            String lower = name.toLowerCase();
            if (lower.contains("joy-con") || lower.contains("nintendo") || lower.contains("switch pro")) {
                return true;
            }
        }
        return false;
    }

    private static int mapKeyCodeToJoyConBit(int keyCode) {
        switch (keyCode) {
            case KeyEvent.KEYCODE_BUTTON_R2: return BTN_ZR;
            case KeyEvent.KEYCODE_BUTTON_L2: return BTN_ZL;
            case KeyEvent.KEYCODE_BUTTON_R1: return BTN_R;
            case KeyEvent.KEYCODE_BUTTON_L1: return BTN_L;
            case KeyEvent.KEYCODE_BUTTON_A: return BTN_A;
            case KeyEvent.KEYCODE_BUTTON_B:
            case KeyEvent.KEYCODE_BACK: return BTN_B;
            case KeyEvent.KEYCODE_BUTTON_X: return BTN_X;
            case KeyEvent.KEYCODE_BUTTON_Y: return BTN_Y;
            case KeyEvent.KEYCODE_BUTTON_START: return BTN_PLUS;
            case KeyEvent.KEYCODE_BUTTON_SELECT: return BTN_MINUS;
            case KeyEvent.KEYCODE_BUTTON_MODE:
            case KeyEvent.KEYCODE_HOME: return BTN_HOME;
            case KeyEvent.KEYCODE_SYSRQ:
            case KeyEvent.KEYCODE_MEDIA_RECORD: return BTN_CAPTURE;
            case KeyEvent.KEYCODE_BUTTON_THUMBR:
            case KeyEvent.KEYCODE_BUTTON_THUMBL: return BTN_STICK_CLICK;
            case KeyEvent.KEYCODE_DPAD_UP: return BTN_DPAD_UP;
            case KeyEvent.KEYCODE_DPAD_DOWN: return BTN_DPAD_DOWN;
            case KeyEvent.KEYCODE_DPAD_LEFT: return BTN_DPAD_LEFT;
            case KeyEvent.KEYCODE_DPAD_RIGHT: return BTN_DPAD_RIGHT;
            case KeyEvent.KEYCODE_BUTTON_C: return BTN_SR;
            case KeyEvent.KEYCODE_BUTTON_Z: return BTN_SL;
            default: return -1;
        }
    }

    private static synchronized void setHidBit(int bit, boolean pressed) {
        int mask = 1 << bit;
        if (pressed) sHidButtonMask |= mask;
        else sHidButtonMask &= ~mask;
        syncCombinedButtons();
    }

    private static synchronized void setBleButtonMask(int mask) {
        sBleButtonMask = mask;
        syncCombinedButtons();
    }

    private static void syncCombinedButtons() {
        int combined = sHidButtonMask | sBleButtonMask;
        int diff = combined ^ sLastCombinedMask;
        if (diff == 0) return;
        int downs = diff & combined;
        int ups = diff & sLastCombinedMask;
        sLastCombinedMask = combined;
        if (downs != 0) sButtonDownMask.getAndUpdate(v -> v | downs);
        if (ups != 0) sButtonUpMask.getAndUpdate(v -> v | ups);
    }

    // -------------------------------------------------------------------------
    // Switch 1 HID InputDevice + SensorManager Listener (Android 12+)
    // -------------------------------------------------------------------------

    private static final InputManager.InputDeviceListener sInputDeviceListener = new InputManager.InputDeviceListener() {
        @Override
        public void onInputDeviceAdded(int deviceId) {
            InputDevice dev = InputDevice.getDevice(deviceId);
            if (isJoyConDevice(dev)) {
                trackHidJoyConDevice(dev);
            }
        }

        @Override
        public void onInputDeviceRemoved(int deviceId) {
            synchronized (LOCK) {
                detachHidSensors(deviceId);
                if (sHidJoyConDeviceId == deviceId) {
                    sHidJoyConDeviceId = -1;
                    sHidJoyConName = "";
                    sHidButtonMask = 0;
                    sHidStickX = 0f;
                    sHidStickY = 0f;
                    sHidHasImu = false;
                    syncCombinedButtons();
                    scanExistingInputDevices();
                }
            }
        }

        @Override
        public void onInputDeviceChanged(int deviceId) {
            onInputDeviceAdded(deviceId);
        }
    };

    private static void scanExistingInputDevices() {
        for (int id : InputDevice.getDeviceIds()) {
            InputDevice dev = InputDevice.getDevice(id);
            if (isJoyConDevice(dev)) {
                trackHidJoyConDevice(dev);
                break;
            }
        }
    }

    private static void trackHidJoyConDevice(InputDevice dev) {
        if (dev == null) return;
        int devId = dev.getId();
        synchronized (LOCK) {
            if (sHidJoyConDeviceId == devId && sActiveHidSensors.get(devId) != null) {
                return;
            }
            sHidJoyConDeviceId = devId;
            sHidJoyConName = dev.getName() != null ? dev.getName() : "Nintendo Joy-Con";
            attachHidSensors(dev);
        }
    }

    private static void attachHidSensors(InputDevice dev) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.S || sSensorHandler == null) {
            return;
        }
        int devId = dev.getId();
        if (sActiveHidSensors.get(devId) != null) {
            return;
        }
        try {
            SensorManager sm = dev.getSensorManager();
            if (sm == null) return;
            Sensor gyro = sm.getDefaultSensor(Sensor.TYPE_GYROSCOPE);
            Sensor accel = sm.getDefaultSensor(Sensor.TYPE_ACCELEROMETER);
            if (gyro != null || accel != null) {
                if (gyro != null) sm.registerListener(sHidSensorListener, gyro, SensorManager.SENSOR_DELAY_GAME, 0, sSensorHandler);
                if (accel != null) sm.registerListener(sHidSensorListener, accel, SensorManager.SENSOR_DELAY_GAME, 0, sSensorHandler);
                sActiveHidSensors.put(devId, sm);
                sHidHasImu = gyro != null;
                sLastGyroNs = 0L;
                sHasGrav = false;
                Log.i(TAG, "Attached HID IMU sensors for " + dev.getName() + " (gyro=" + (gyro != null) + ")");
            }
        } catch (Throwable t) {
            Log.w(TAG, "Could not attach InputDevice SensorManager", t);
        }
    }

    private static void detachHidSensors(int deviceId) {
        SensorManager sm = sActiveHidSensors.get(deviceId);
        if (sm != null) {
            try { sm.unregisterListener(sHidSensorListener); } catch (Throwable ignored) {}
            sActiveHidSensors.remove(deviceId);
        }
    }

    private static void detachAllHidSensors() {
        for (int i = 0; i < sActiveHidSensors.size(); i++) {
            SensorManager sm = sActiveHidSensors.valueAt(i);
            if (sm != null) {
                try { sm.unregisterListener(sHidSensorListener); } catch (Throwable ignored) {}
            }
        }
        sActiveHidSensors.clear();
        sHidHasImu = false;
    }

    private static final SensorEventListener sHidSensorListener = new SensorEventListener() {
        @Override
        public void onSensorChanged(SensorEvent event) {
            float[] v = event.values;
            if (event.sensor.getType() == Sensor.TYPE_ACCELEROMETER) {
                updateGravity(v[0], v[1], v[2]);
            } else if (event.sensor.getType() == Sensor.TYPE_GYROSCOPE) {
                integrateGyro(v[0], v[1], v[2], event.timestamp);
            }
        }

        @Override
        public void onAccuracyChanged(Sensor sensor, int accuracy) {}
    };

    private static void updateGravity(float ax, float ay, float az) {
        if (!sHasGrav) {
            sGrav[0] = ax;
            sGrav[1] = ay;
            sGrav[2] = az;
            sHasGrav = true;
            return;
        }
        float alpha = 0.08f;
        sGrav[0] += (ax - sGrav[0]) * alpha;
        sGrav[1] += (ay - sGrav[1]) * alpha;
        sGrav[2] += (az - sGrav[2]) * alpha;
    }

    private static void integrateGyro(float wx, float wy, float wz, long tsNs) {
        if (sLastGyroNs == 0L) {
            sLastGyroNs = tsNs;
            sLastGyroEmitNs = tsNs;
            return;
        }
        float dt = (tsNs - sLastGyroNs) * 1e-9f;
        sLastGyroNs = tsNs;
        if (dt <= 0f || dt > 0.05f) return;

        float gNorm = (float) Math.sqrt(sGrav[0] * sGrav[0] + sGrav[1] * sGrav[1] + sGrav[2] * sGrav[2]);
        float gx = 0f, gy = 0f, gz = 1f;
        if (gNorm > 0.25f) {
            gx = sGrav[0] / gNorm;
            gy = sGrav[1] / gNorm;
            gz = sGrav[2] / gNorm;
        }

        // Yaw around vertical gravity axis (+ = turning right)
        float wYaw = -(wx * gx + wy * gy + wz * gz);

        // Pitch around horizontal axis perpendicular to forward (+Y) and gravity: cross((0,1,0), g) = (gz, 0, -gx)
        float pNorm = (float) Math.sqrt(gz * gz + gx * gx);
        float px = 1f, pz = 0f;
        if (pNorm >= 0.25f) {
            px = gz / pNorm;
            pz = -gx / pNorm;
        }
        float wPitch = wx * px + wz * pz;

        if (Math.abs(wYaw) < GYRO_DEADZONE_RAD_S) wYaw = 0f;
        if (Math.abs(wPitch) < GYRO_DEADZONE_RAD_S) wPitch = 0f;

        sAccumYawRad += wYaw * dt;
        sAccumPitchRad += wPitch * dt;

        if (tsNs - sLastGyroEmitNs >= GYRO_EMIT_INTERVAL_NS) {
            sLastGyroEmitNs = tsNs;
            if (Math.abs(sAccumYawRad) > 0.0004f || Math.abs(sAccumPitchRad) > 0.0004f) {
                sGyroYawMicro.addAndGet((int) (sAccumYawRad * 1_000_000f));
                sGyroPitchMicro.addAndGet((int) (sAccumPitchRad * 1_000_000f));
                sAccumYawRad = 0f;
                sAccumPitchRad = 0f;
            }
        }
    }

    // -------------------------------------------------------------------------
    // Nintendo Switch 2 Joy-Con 2 BLE GATT Driver
    // -------------------------------------------------------------------------

    @SuppressLint("MissingPermission")
    public static void startJoyCon2Scan() {
        Activity activity = sActivityRef != null ? sActivityRef.get() : null;
        if (activity == null) {
            sScanStatus = "Activity non disponibile";
            return;
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S) {
            boolean hasScan = activity.checkSelfPermission(Manifest.permission.BLUETOOTH_SCAN) == PackageManager.PERMISSION_GRANTED;
            boolean hasConn = activity.checkSelfPermission(Manifest.permission.BLUETOOTH_CONNECT) == PackageManager.PERMISSION_GRANTED;
            if (!hasScan || !hasConn) {
                sScanStatus = "Richiesta permessi Bluetooth…";
                activity.requestPermissions(new String[] {
                        Manifest.permission.BLUETOOTH_SCAN,
                        Manifest.permission.BLUETOOTH_CONNECT
                }, 4021);
                return;
            }
        }

        BluetoothManager bm = (BluetoothManager) activity.getSystemService(Context.BLUETOOTH_SERVICE);
        BluetoothAdapter adapter = bm != null ? bm.getAdapter() : null;
        if (adapter == null || !adapter.isEnabled()) {
            sScanStatus = "Attiva il Bluetooth sul telefono";
            return;
        }
        BluetoothLeScanner scanner = adapter.getBluetoothLeScanner();
        if (scanner == null) {
            sScanStatus = "Scanner BLE non disponibile";
            return;
        }

        stopJoyCon2Scan();
        sScanner = scanner;
        sBleScanning = true;
        sScanStatus = "Ricerca Joy-Con 2 in corso…";

        ScanSettings settings = new ScanSettings.Builder()
                .setScanMode(ScanSettings.SCAN_MODE_LOW_LATENCY)
                .build();
        scanner.startScan(null, settings, sBleScanCallback);
        MAIN_HANDLER.postDelayed(() -> {
            if (sBleScanning) {
                stopJoyCon2Scan();
                if (!sBleConnected) {
                    sScanStatus = "Nessun Joy-Con 2 trovato (tieni premuto SYNC)";
                }
            }
        }, BLE_SCAN_TIMEOUT_MS);
        Log.i(TAG, "Started Switch 2 Joy-Con 2 BLE scan");
    }

    @SuppressLint("MissingPermission")
    public static void stopJoyCon2Scan() {
        if (!sBleScanning) return;
        sBleScanning = false;
        BluetoothLeScanner scanner = sScanner;
        if (scanner != null) {
            try { scanner.stopScan(sBleScanCallback); } catch (Throwable ignored) {}
        }
    }

    @SuppressLint("MissingPermission")
    public static void disconnectJoyCon2() {
        BluetoothGatt gatt = sGatt;
        sGatt = null;
        sBleConnected = false;
        sBleHasImu = false;
        sBleJoyConName = "";
        setBleButtonMask(0);
        sBleStickX = 0f;
        sBleStickY = 0f;
        synchronized (sGattWriteQueue) {
            sGattWriteQueue.clear();
            sGattWriteBusy = false;
        }
        if (gatt != null) {
            try { gatt.disconnect(); } catch (Throwable ignored) {}
            try { gatt.close(); } catch (Throwable ignored) {}
        }
        if (!sBleScanning) {
            sScanStatus = "Disconnesso";
        }
    }

    private static final ScanCallback sBleScanCallback = new ScanCallback() {
        @SuppressLint("MissingPermission")
        @Override
        public void onScanResult(int callbackType, ScanResult result) {
            if (result == null || result.getDevice() == null || !sBleScanning) return;
            BluetoothDevice dev = result.getDevice();
            String devName = dev.getName();
            boolean isSw2 = false;

            if (result.getScanRecord() != null) {
                if (result.getScanRecord().getManufacturerSpecificData(SWITCH2_MANUFACTURER_ID) != null) {
                    isSw2 = true;
                }
                List<ParcelUuid> uuids = result.getScanRecord().getServiceUuids();
                if (uuids != null) {
                    for (ParcelUuid pu : uuids) {
                        if (SW2_SERVICE_UUID.equals(pu.getUuid())) {
                            isSw2 = true;
                            break;
                        }
                    }
                }
            }
            if (!isSw2 && devName != null) {
                String lower = devName.toLowerCase();
                if (lower.contains("joy-con 2") || lower.contains("nintendo") || lower.contains("pro controller 2")) {
                    isSw2 = true;
                }
            }
            if (!isSw2) return;

            stopJoyCon2Scan();
            String label = devName != null && !devName.isEmpty() ? devName : "Joy-Con 2";
            sScanStatus = "Connessione a " + label + "…";
            Activity activity = sActivityRef != null ? sActivityRef.get() : null;
            if (activity != null) {
                sBleLeftSide = label.toLowerCase().contains("(l)") || label.toLowerCase().contains("left");
                sBleJoyConName = label;
                sGatt = dev.connectGatt(activity.getApplicationContext(), false, sGattCallback, BluetoothDevice.TRANSPORT_LE);
            }
        }

        @Override
        public void onScanFailed(int errorCode) {
            sBleScanning = false;
            sScanStatus = "Errore scansione BLE (" + errorCode + ")";
        }
    };

    private static final BluetoothGattCallback sGattCallback = new BluetoothGattCallback() {
        @SuppressLint("MissingPermission")
        @Override
        public void onConnectionStateChange(BluetoothGatt gatt, int status, int newState) {
            if (newState == BluetoothProfile.STATE_CONNECTED) {
                sBleConnected = true;
                sScanStatus = "Connesso: " + sBleJoyConName;
                synchronized (sGattWriteQueue) {
                    sGattWriteQueue.clear();
                    sGattWriteBusy = false;
                }
                gatt.requestConnectionPriority(BluetoothGatt.CONNECTION_PRIORITY_HIGH);
                gatt.discoverServices();
            } else if (newState == BluetoothProfile.STATE_DISCONNECTED) {
                disconnectJoyCon2();
            }
        }

        @Override
        public void onServicesDiscovered(BluetoothGatt gatt, int status) {
            if (status != BluetoothGatt.GATT_SUCCESS) return;
            BluetoothGattService svc = gatt.getService(SW2_SERVICE_UUID);
            if (svc == null) {
                Log.w(TAG, "Switch 2 GATT service not found");
                return;
            }
            UUID[] inputUuids = new UUID[] { SW2_CHAR_JOYCON_R, SW2_CHAR_JOYCON_L, SW2_CHAR_PRO2, SW2_CHAR_COMMON_INPUT };
            for (UUID u : inputUuids) {
                BluetoothGattCharacteristic ch = svc.getCharacteristic(u);
                if (ch != null) {
                    enqueueEnableNotifications(gatt, ch);
                }
            }
            BluetoothGattCharacteristic cmdChar = svc.getCharacteristic(SW2_CHAR_COMMAND);
            if (cmdChar != null) {
                enqueueWriteChar(gatt, cmdChar, SW2_CMD_ENABLE_IMU);
                MAIN_HANDLER.postDelayed(() -> {
                    if (sBleConnected && sGatt == gatt) {
                        enqueueWriteChar(gatt, cmdChar, SW2_CMD_ACTIVATE_FEATURES);
                    }
                }, 300L);
            }
        }

        @Override
        public void onDescriptorWrite(BluetoothGatt gatt, BluetoothGattDescriptor descriptor, int status) {
            pumpGattQueue();
        }

        @Override
        public void onCharacteristicWrite(BluetoothGatt gatt, BluetoothGattCharacteristic characteristic, int status) {
            pumpGattQueue();
        }

        @Override
        public void onCharacteristicChanged(BluetoothGatt gatt, BluetoothGattCharacteristic ch, byte[] value) {
            handleSw2Packet(value);
        }

        @SuppressWarnings("deprecation")
        @Override
        public void onCharacteristicChanged(BluetoothGatt gatt, BluetoothGattCharacteristic ch) {
            handleSw2Packet(ch != null ? ch.getValue() : null);
        }
    };

    @SuppressLint("MissingPermission")
    private static void enqueueEnableNotifications(BluetoothGatt gatt, BluetoothGattCharacteristic ch) {
        BluetoothGattDescriptor cccd = ch.getDescriptor(CCCD_UUID);
        enqueueGattOp(() -> {
            gatt.setCharacteristicNotification(ch, true);
            if (cccd != null) {
                if (Build.VERSION.SDK_INT >= 33) {
                    gatt.writeDescriptor(cccd, BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE);
                } else {
                    cccd.setValue(BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE);
                    gatt.writeDescriptor(cccd);
                }
            } else {
                pumpGattQueue();
            }
        });
    }

    @SuppressLint("MissingPermission")
    private static void enqueueWriteChar(BluetoothGatt gatt, BluetoothGattCharacteristic ch, byte[] data) {
        enqueueGattOp(() -> {
            if (Build.VERSION.SDK_INT >= 33) {
                gatt.writeCharacteristic(ch, data, BluetoothGattCharacteristic.WRITE_TYPE_NO_RESPONSE);
            } else {
                ch.setWriteType(BluetoothGattCharacteristic.WRITE_TYPE_NO_RESPONSE);
                ch.setValue(data);
                gatt.writeCharacteristic(ch);
            }
        });
    }

    private static void enqueueGattOp(Runnable op) {
        boolean runNow;
        synchronized (sGattWriteQueue) {
            sGattWriteQueue.addLast(op);
            runNow = !sGattWriteBusy;
            if (runNow) sGattWriteBusy = true;
        }
        if (runNow) {
            op.run();
        }
    }

    private static void pumpGattQueue() {
        Runnable next = null;
        synchronized (sGattWriteQueue) {
            sGattWriteQueue.pollFirst();
            next = sGattWriteQueue.peekFirst();
            if (next == null) {
                sGattWriteBusy = false;
            }
        }
        if (next != null) {
            next.run();
        }
    }

    // Parses Switch 2 BLE common/controller plaintext input report (buttons, stick, 6-axis IMU)
    private static void handleSw2Packet(byte[] data) {
        if (data == null || data.length < 16) return;

        ByteBuffer bb = ByteBuffer.wrap(data).order(ByteOrder.LITTLE_ENDIAN);
        int rawButtons = bb.getInt(4);

        int mapped = 0;
        // Common right/left Joy-Con 2 button bits in bytes 4..7
        if ((rawButtons & (1 << 0)) != 0) mapped |= (1 << BTN_Y);
        if ((rawButtons & (1 << 1)) != 0) mapped |= (1 << BTN_X);
        if ((rawButtons & (1 << 2)) != 0) mapped |= (1 << BTN_B);
        if ((rawButtons & (1 << 3)) != 0) mapped |= (1 << BTN_A);
        if ((rawButtons & (1 << 4)) != 0) mapped |= (1 << BTN_SR);
        if ((rawButtons & (1 << 5)) != 0) mapped |= (1 << BTN_SL);
        if ((rawButtons & (1 << 6)) != 0) mapped |= (1 << BTN_R);
        if ((rawButtons & (1 << 7)) != 0) mapped |= (1 << BTN_ZR);
        if ((rawButtons & (1 << 8)) != 0) mapped |= (1 << BTN_MINUS);
        if ((rawButtons & (1 << 9)) != 0) mapped |= (1 << BTN_PLUS);
        if ((rawButtons & (1 << 10)) != 0) mapped |= (1 << BTN_STICK_CLICK);
        if ((rawButtons & (1 << 11)) != 0) mapped |= (1 << BTN_STICK_CLICK);
        if ((rawButtons & (1 << 12)) != 0) mapped |= (1 << BTN_HOME);
        if ((rawButtons & (1 << 13)) != 0) mapped |= (1 << BTN_CAPTURE);
        if ((rawButtons & (1 << 16)) != 0) mapped |= (1 << BTN_DPAD_DOWN);
        if ((rawButtons & (1 << 17)) != 0) mapped |= (1 << BTN_DPAD_UP);
        if ((rawButtons & (1 << 18)) != 0) mapped |= (1 << BTN_DPAD_RIGHT);
        if ((rawButtons & (1 << 19)) != 0) mapped |= (1 << BTN_DPAD_LEFT);
        if ((rawButtons & (1 << 22)) != 0) mapped |= (1 << BTN_L);
        if ((rawButtons & (1 << 23)) != 0) mapped |= (1 << BTN_ZL);
        setBleButtonMask(mapped);

        // 12-bit analog stick at offset 0x0A
        if (data.length >= 13) {
            int b0 = data[10] & 0xFF;
            int b1 = data[11] & 0xFF;
            int b2 = data[12] & 0xFF;
            int sx = b0 | ((b1 & 0x0F) << 8);
            int sy = (b1 >> 4) | (b2 << 4);
            float fx = (sx - 2048) / 1400f;
            float fy = (sy - 2048) / 1400f;
            sBleStickX = Math.abs(fx) < 0.10f ? 0f : Math.max(-1f, Math.min(1f, fx));
            sBleStickY = Math.abs(fy) < 0.10f ? 0f : Math.max(-1f, Math.min(1f, fy));
        }

        // 6-axis IMU sample (ax, ay, az, gx, gy, gz as Int16LE near end of report)
        int imuOffset = data.length >= 48 ? 36 : (data.length >= 28 ? data.length - 12 : -1);
        if (imuOffset >= 0 && imuOffset + 12 <= data.length) {
            sBleHasImu = true;
            float ax = bb.getShort(imuOffset) * SW2_ACCEL_G_PER_LSB * 9.81f;
            float az = bb.getShort(imuOffset + 2) * SW2_ACCEL_G_PER_LSB * 9.81f;
            float ay = -bb.getShort(imuOffset + 4) * SW2_ACCEL_G_PER_LSB * 9.81f;
            float wx = bb.getShort(imuOffset + 6) * SW2_GYRO_RAD_PER_LSB;
            float wz = bb.getShort(imuOffset + 8) * SW2_GYRO_RAD_PER_LSB;
            float wy = -bb.getShort(imuOffset + 10) * SW2_GYRO_RAD_PER_LSB;
            if (sBleLeftSide) {
                float tmpA = ax; ax = -ay; ay = tmpA;
                float tmpW = wx; wx = -wy; wy = tmpW;
            }
            updateGravity(ax, ay, az);
            integrateGyro(wx, wy, wz, android.os.SystemClock.elapsedRealtimeNanos());
        }
    }

    // -------------------------------------------------------------------------
    // Unity Polling API
    // -------------------------------------------------------------------------

    public static int pollShutterDowns() {
        return sShutterDowns.getAndSet(0);
    }

    public static int pollShutterUps() {
        return sShutterUps.getAndSet(0);
    }

    public static boolean isShutterHeld() {
        return sShutterHeld;
    }

    public static boolean isJoyConConnected() {
        return sHidJoyConDeviceId != -1 || sBleConnected;
    }

    public static boolean isJoyConSwitch2() {
        return sBleConnected;
    }

    public static boolean hasJoyConImu() {
        return sHidHasImu || sBleHasImu;
    }

    public static String getJoyConName() {
        if (sBleConnected) return sBleJoyConName;
        if (sHidJoyConDeviceId != -1) return sHidJoyConName;
        return "";
    }

    public static boolean isScanningJoyCon2() {
        return sBleScanning;
    }

    public static String getScanStatus() {
        return sScanStatus;
    }

    public static int getJoyConButtonMask() {
        return sLastCombinedMask;
    }

    public static int pollJoyConButtonDownMask() {
        return sButtonDownMask.getAndSet(0);
    }

    public static int pollJoyConButtonUpMask() {
        return sButtonUpMask.getAndSet(0);
    }

    public static int pollJoyConGyroYawMicro() {
        return sGyroYawMicro.getAndSet(0);
    }

    public static int pollJoyConGyroPitchMicro() {
        return sGyroPitchMicro.getAndSet(0);
    }

    public static float getJoyConStickX() {
        return sBleConnected ? sBleStickX : sHidStickX;
    }

    public static float getJoyConStickY() {
        return sBleConnected ? sBleStickY : sHidStickY;
    }
}
