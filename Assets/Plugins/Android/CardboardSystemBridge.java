package com.brenpoly.cardboardxr.system;

import android.app.Activity;
import android.app.Application;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Bitmap;
import android.media.AudioManager;
import android.media.MediaMetadata;
import android.media.session.MediaController;
import android.media.session.MediaSessionManager;
import android.media.session.PlaybackState;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Bundle;
import android.os.PowerManager;
import android.os.SystemClock;
import android.provider.Settings;
import android.text.TextUtils;
import android.util.Log;
import android.view.KeyEvent;
import android.view.Window;
import android.view.WindowManager;

import com.brenpoly.cardboardxr.phoneapps.ShizukuAppService;
import com.brenpoly.cardboardxr.phoneapps.ShizukuSessionManager;

import java.io.ByteArrayOutputStream;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

// Single Android bridge exposed to CardboardXR's SystemBridge.cs for:
//   - Shared Shizuku status, permission prompts, and auto-granting notification access
//   - Active media session metadata, album cover art PNG, timeline seek, and playback controls
//   - Live notification banner triggers, history snapshots, and circular package icons
public final class CardboardSystemBridge {
    private static final String TAG = "CardboardXRSys";
    private static final int MAX_ART_DIM = 384;

    private final Activity mActivity;
    private final Context mAppContext;
    private final ShizukuSessionManager mShizuku;
    private final MediaSessionManager mMediaSessionManager;
    private final AudioManager mAudioManager;
    private final NotificationManager mNotificationManager;
    private final PowerManager mPowerManager;
    private final ComponentName mListenerComponent;
    private final ExecutorService mControlExecutor = Executors.newSingleThreadExecutor();
    private volatile boolean mLocalDnd;

    private List<CardboardNotificationListener.NotificationItem> mCachedNotifs = new ArrayList<>();
    private int mLastSyncedNotifVersion = -1;
    private CardboardNotificationListener.UrgentEventItem mCachedUrgent;
    private int mLastSyncedUrgentVersion = -1;
    private CardboardNotificationListener.CallEventItem mCachedCall;
    private int mLastSyncedCallVersion = -1;

    private MediaController mActiveController;
    private boolean mMediaHasSession;
    private boolean mMediaPlaying;
    private String mMediaPackage = "";
    private String mMediaTitle = "";
    private String mMediaArtist = "";
    private String mMediaAlbum = "";
    private long mMediaDurationMs;
    private long mMediaPositionMs;
    private String mLastArtSignature = "";
    private byte[] mMediaArtPng;
    private int mMediaArtVersion = 1;
    private Application.ActivityLifecycleCallbacks mLifecycleCallbacks;

    public CardboardSystemBridge(Activity activity) {
        mActivity = activity;
        mAppContext = activity.getApplicationContext();
        mShizuku = ShizukuSessionManager.getInstance(activity);
        mMediaSessionManager = (MediaSessionManager) mAppContext.getSystemService(Context.MEDIA_SESSION_SERVICE);
        mAudioManager = (AudioManager) mAppContext.getSystemService(Context.AUDIO_SERVICE);
        mNotificationManager = (NotificationManager) mAppContext.getSystemService(Context.NOTIFICATION_SERVICE);
        mPowerManager = (PowerManager) mAppContext.getSystemService(Context.POWER_SERVICE);
        mListenerComponent = new ComponentName(mAppContext.getPackageName(), CardboardNotificationListener.class.getName());

        setSuppressHeadsUp(true);
        Application app = activity.getApplication();
        if (app != null) {
            mLifecycleCallbacks = new Application.ActivityLifecycleCallbacks() {
                @Override public void onActivityCreated(Activity a, Bundle savedInstanceState) {}
                @Override public void onActivityStarted(Activity a) {}
                @Override public void onActivityResumed(Activity a) {
                    if (a == mActivity) {
                        setSuppressHeadsUp(true);
                    }
                }
                @Override public void onActivityPaused(Activity a) {}
                @Override public void onActivityStopped(Activity a) {
                    if (a == mActivity) {
                        setSuppressHeadsUp(false);
                    }
                }
                @Override public void onActivitySaveInstanceState(Activity a, Bundle outState) {}
                @Override public void onActivityDestroyed(Activity a) {
                    if (a == mActivity) {
                        setSuppressHeadsUp(false);
                    }
                }
            };
            app.registerActivityLifecycleCallbacks(mLifecycleCallbacks);
        }
    }

    public void setSuppressHeadsUp(boolean suppress) {
        CardboardNotificationListener.setSuppressHeadsUp(suppress);
        if (!mControlExecutor.isShutdown()) {
            mControlExecutor.execute(() -> mShizuku.setHeadsUpSuppressedViaShizuku(suppress));
        }
    }

    public void dispose() {
        CardboardNotificationListener.setSuppressHeadsUp(false);
        try {
            mShizuku.setHeadsUpSuppressedViaShizuku(false);
        } catch (Throwable ignored) {
        }
        Application app = mActivity != null ? mActivity.getApplication() : null;
        if (app != null && mLifecycleCallbacks != null) {
            app.unregisterActivityLifecycleCallbacks(mLifecycleCallbacks);
            mLifecycleCallbacks = null;
        }
        mControlExecutor.shutdownNow();
    }

    // --- Shizuku & Notification Access ---

    public int getShizukuStatusCode() {
        return mShizuku.getStatusCode();
    }

    public String getShizukuStatusMessage() {
        return mShizuku.getStatusMessage();
    }

    public int getShizukuStatusVersion() {
        return mShizuku.getStatusVersion();
    }

    public void refreshShizuku() {
        mShizuku.refreshStatus();
        if (mShizuku.isReady() && !isNotificationAccessEnabled()) {
            mShizuku.grantNotificationListener(mListenerComponent.flattenToString());
        }
    }

    public void requestShizukuPermission() {
        mShizuku.requestPermission(mActivity);
    }

    public void openShizukuApp() {
        mShizuku.openShizukuApp(mActivity);
    }

    public boolean grantNotificationAccessViaShizuku() {
        if (!mShizuku.isReady()) {
            return false;
        }
        return mShizuku.grantNotificationListener(mListenerComponent.flattenToString());
    }

    public boolean isNotificationAccessEnabled() {
        return CardboardNotificationListener.isAccessEnabled(mAppContext);
    }

    public void openNotificationAccessSettings() {
        try {
            Intent intent = new Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS);
            intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
            mActivity.startActivity(intent);
        } catch (Throwable t) {
            Log.w(TAG, "Unable to open notification listener settings: " + t.getMessage());
        }
    }

    // --- Notifications ---

    public int getNotificationHistoryVersion() {
        return CardboardNotificationListener.getHistoryVersion();
    }

    public int getLatestIncomingNotificationId() {
        return CardboardNotificationListener.getLatestIncomingId();
    }

    public int syncNotifications() {
        int ver = CardboardNotificationListener.getHistoryVersion();
        if (ver != mLastSyncedNotifVersion) {
            mLastSyncedNotifVersion = ver;
            mCachedNotifs = CardboardNotificationListener.snapshot();
        }
        return mCachedNotifs.size();
    }

    public int getNotifId(int index) {
        return index >= 0 && index < mCachedNotifs.size() ? mCachedNotifs.get(index).id : -1;
    }

    public String getNotifKey(int index) {
        return index >= 0 && index < mCachedNotifs.size() ? mCachedNotifs.get(index).key : "";
    }

    public String getNotifPackage(int index) {
        return index >= 0 && index < mCachedNotifs.size() ? mCachedNotifs.get(index).packageName : "";
    }

    public String getNotifAppName(int index) {
        return index >= 0 && index < mCachedNotifs.size() ? mCachedNotifs.get(index).appName : "";
    }

    public String getNotifTitle(int index) {
        return index >= 0 && index < mCachedNotifs.size() ? mCachedNotifs.get(index).title : "";
    }

    public String getNotifText(int index) {
        return index >= 0 && index < mCachedNotifs.size() ? mCachedNotifs.get(index).text : "";
    }

    public long getNotifPostTimeMs(int index) {
        return index >= 0 && index < mCachedNotifs.size() ? mCachedNotifs.get(index).postTimeMs : 0L;
    }

    public byte[] getAppIconPng(String pkg) {
        return CardboardNotificationListener.getIconPng(mAppContext, pkg);
    }

    public void dismissNotification(String key) {
        CardboardNotificationListener.dismissByKey(key);
    }

    public void clearNotifications() {
        CardboardNotificationListener.clearAll();
    }

    // --- Urgent Phone Events (Alarms, Timers, Calls, Fullscreen System Alerts) ---

    public int getUrgentEventVersion() {
        return CardboardNotificationListener.getUrgentEventVersion();
    }

    public boolean syncUrgentEvent() {
        int ver = CardboardNotificationListener.getUrgentEventVersion();
        if (ver != mLastSyncedUrgentVersion) {
            mLastSyncedUrgentVersion = ver;
            mCachedUrgent = CardboardNotificationListener.getTopUrgentEvent();
        }
        return mCachedUrgent != null;
    }

    public boolean hasActiveUrgentEvent() { return mCachedUrgent != null; }
    public String getUrgentEventKey() { return mCachedUrgent != null ? mCachedUrgent.key : ""; }
    public String getUrgentEventPackage() { return mCachedUrgent != null ? mCachedUrgent.packageName : ""; }
    public String getUrgentEventAppName() { return mCachedUrgent != null ? mCachedUrgent.appName : ""; }
    public String getUrgentEventTitle() { return mCachedUrgent != null ? mCachedUrgent.title : ""; }
    public String getUrgentEventText() { return mCachedUrgent != null ? mCachedUrgent.text : ""; }
    public int getUrgentEventType() { return mCachedUrgent != null ? mCachedUrgent.eventType : 0; }
    public String getUrgentEventAction0Label() { return mCachedUrgent != null ? mCachedUrgent.action0Label : ""; }
    public String getUrgentEventAction1Label() { return mCachedUrgent != null ? mCachedUrgent.action1Label : ""; }

    public void triggerUrgentEventAction(String key, int actionIndex) {
        CardboardNotificationListener.triggerUrgentAction(key, actionIndex);
        mLastSyncedUrgentVersion = -1;
        syncUrgentEvent();
    }

    public void dismissUrgentEvent(String key) {
        CardboardNotificationListener.dismissUrgentEvent(key);
        mLastSyncedUrgentVersion = -1;
        syncUrgentEvent();
    }

    // --- Incoming Voice & Video Calls ---

    public int getIncomingCallVersion() {
        return CardboardNotificationListener.getCallEventVersion();
    }

    public boolean syncIncomingCall() {
        int ver = CardboardNotificationListener.getCallEventVersion();
        if (ver != mLastSyncedCallVersion) {
            mLastSyncedCallVersion = ver;
            mCachedCall = CardboardNotificationListener.getIncomingCall();
        }
        return mCachedCall != null;
    }

    public boolean hasIncomingCall() { return mCachedCall != null; }
    public String getIncomingCallKey() { return mCachedCall != null ? mCachedCall.key : ""; }
    public String getIncomingCallPackage() { return mCachedCall != null ? mCachedCall.packageName : ""; }
    public String getIncomingCallAppName() { return mCachedCall != null ? mCachedCall.appName : ""; }
    public String getIncomingCallCaller() { return mCachedCall != null ? mCachedCall.callerName : ""; }
    public String getIncomingCallText() { return mCachedCall != null ? mCachedCall.statusText : ""; }
    public boolean isIncomingCallVideo() { return mCachedCall != null && mCachedCall.isVideoCall; }

    public void answerIncomingCall(String key, boolean preferRearCamera) {
        PendingIntent[] actions = CardboardNotificationListener.resolveCallActions(key);
        String pkg = CardboardNotificationListener.resolveCallPackage(key);
        CardboardNotificationListener.clearIncomingCallState(key, false);
        mLastSyncedCallVersion = -1;
        syncIncomingCall();

        PendingIntent target = actions[0] != null ? actions[0] : actions[2];
        if (target == null && key != null && !key.isEmpty()) {
            target = CardboardNotificationListener.getContentIntent(key);
        }
        final PendingIntent finalTarget = target;
        final Context sendCtx = mActivity != null ? mActivity : mAppContext;
        mControlExecutor.execute(() -> {
            boolean handled = false;
            if (mShizuku.isReady()) {
                handled = mShizuku.performCallActionViaShizuku(
                        ShizukuAppService.CALL_ACTION_ANSWER, finalTarget, pkg, preferRearCamera);
            }
            if (!handled && finalTarget != null) {
                Intent fill = null;
                if (preferRearCamera) {
                    fill = new Intent();
                    fill.putExtra("android.intent.extras.CAMERA_FACING", 0);
                    fill.putExtra("android.intent.extra.USE_FRONT_CAMERA", false);
                    fill.putExtra("camerafacing", "back");
                }
                CardboardNotificationListener.sendPendingIntentWithBal(sendCtx, finalTarget, fill);
            }
        });
    }

    public void silenceIncomingCall(String key) {
        mControlExecutor.execute(() -> {
            if (mShizuku.isReady()) {
                mShizuku.performCallActionViaShizuku(ShizukuAppService.CALL_ACTION_SILENCE, null, "", false);
            }
            try {
                Object tm = mAppContext.getSystemService(Context.TELECOM_SERVICE);
                if (tm != null) {
                    tm.getClass().getMethod("silenceRinger").invoke(tm);
                }
            } catch (Throwable ignored) {
            }
            if (mAudioManager != null) {
                try {
                    mAudioManager.adjustStreamVolume(AudioManager.STREAM_RING,
                            AudioManager.ADJUST_LOWER, AudioManager.FLAG_REMOVE_SOUND_AND_VIBRATE);
                } catch (Throwable ignored) {
                }
            }
        });
    }

    public void declineIncomingCall(String key) {
        PendingIntent[] actions = CardboardNotificationListener.resolveCallActions(key);
        String pkg = CardboardNotificationListener.resolveCallPackage(key);
        CardboardNotificationListener.clearIncomingCallState(key, true);
        mLastSyncedCallVersion = -1;
        syncIncomingCall();

        final PendingIntent decline = actions[1];
        final Context sendCtx = mActivity != null ? mActivity : mAppContext;
        mControlExecutor.execute(() -> {
            boolean handled = false;
            if (mShizuku.isReady()) {
                handled = mShizuku.performCallActionViaShizuku(
                        ShizukuAppService.CALL_ACTION_DECLINE, decline, pkg, false);
            }
            if (!handled && decline != null) {
                CardboardNotificationListener.sendPendingIntentWithBal(sendCtx, decline, null);
            }
            CardboardNotificationListener.dismissByKey(key);
        });
    }

    public boolean isCallOngoing() {
        if (CardboardNotificationListener.hasActiveCallNotification()) {
            return true;
        }
        if (mAudioManager != null) {
            try {
                int mode = mAudioManager.getMode();
                if (mode == AudioManager.MODE_IN_CALL
                        || mode == AudioManager.MODE_IN_COMMUNICATION
                        || mode == AudioManager.MODE_RINGTONE) {
                    return true;
                }
            } catch (Throwable ignored) {
            }
        }
        return false;
    }

    // --- Media Session Control ---

    public void refreshMediaState() {
        MediaController chosen = findBestController();
        if (chosen == null) {
            mActiveController = null;
            mMediaHasSession = false;
            mMediaPlaying = false;
            mMediaPackage = "";
            mMediaTitle = "";
            mMediaArtist = "";
            mMediaAlbum = "";
            mMediaDurationMs = 0L;
            mMediaPositionMs = 0L;
            if (mMediaArtPng != null) {
                mMediaArtPng = null;
                mLastArtSignature = "";
                mMediaArtVersion++;
            }
            return;
        }

        mActiveController = chosen;
        mMediaHasSession = true;
        mMediaPackage = chosen.getPackageName() != null ? chosen.getPackageName() : "";

        PlaybackState ps = chosen.getPlaybackState();
        if (ps != null) {
            int state = ps.getState();
            mMediaPlaying = state == PlaybackState.STATE_PLAYING
                    || state == PlaybackState.STATE_BUFFERING
                    || state == PlaybackState.STATE_FAST_FORWARDING
                    || state == PlaybackState.STATE_REWINDING;
            long pos = ps.getPosition();
            if (mMediaPlaying && pos >= 0 && ps.getLastPositionUpdateTime() > 0) {
                long delta = Math.max(0L, SystemClock.elapsedRealtime() - ps.getLastPositionUpdateTime());
                pos += Math.round(delta * Math.max(0f, ps.getPlaybackSpeed()));
            }
            mMediaPositionMs = Math.max(0L, pos);
        } else {
            mMediaPlaying = false;
            mMediaPositionMs = 0L;
        }

        MediaMetadata meta = chosen.getMetadata();
        if (meta != null) {
            String title = getMetaText(meta, MediaMetadata.METADATA_KEY_DISPLAY_TITLE);
            if (title.isEmpty()) {
                title = getMetaText(meta, MediaMetadata.METADATA_KEY_TITLE);
            }
            String artist = getMetaText(meta, MediaMetadata.METADATA_KEY_ARTIST);
            if (artist.isEmpty()) {
                artist = getMetaText(meta, MediaMetadata.METADATA_KEY_ALBUM_ARTIST);
            }
            String album = getMetaText(meta, MediaMetadata.METADATA_KEY_ALBUM);
            mMediaTitle = title;
            mMediaArtist = artist;
            mMediaAlbum = album;
            mMediaDurationMs = Math.max(0L, meta.getLong(MediaMetadata.METADATA_KEY_DURATION));
            if (mMediaDurationMs > 0 && mMediaPositionMs > mMediaDurationMs) {
                mMediaPositionMs = mMediaDurationMs;
            }

            String artSig = mMediaPackage + "|" + mMediaTitle + "|" + mMediaArtist + "|" + mMediaAlbum;
            if (!artSig.equals(mLastArtSignature)) {
                mLastArtSignature = artSig;
                Bitmap bmp = meta.getBitmap(MediaMetadata.METADATA_KEY_ALBUM_ART);
                if (bmp == null) {
                    bmp = meta.getBitmap(MediaMetadata.METADATA_KEY_ART);
                }
                if (bmp == null) {
                    bmp = meta.getBitmap(MediaMetadata.METADATA_KEY_DISPLAY_ICON);
                }
                mMediaArtPng = encodeArtPng(bmp);
                mMediaArtVersion++;
            }
        } else {
            mMediaTitle = "";
            mMediaArtist = "";
            mMediaAlbum = "";
            mMediaDurationMs = 0L;
        }
    }

    private MediaController findBestController() {
        if (mMediaSessionManager == null) {
            return null;
        }
        try {
            List<MediaController> list = mMediaSessionManager.getActiveSessions(mListenerComponent);
            if (list == null || list.isEmpty()) {
                return null;
            }
            MediaController fallback = null;
            for (MediaController mc : list) {
                if (mc == null) {
                    continue;
                }
                PlaybackState ps = mc.getPlaybackState();
                int st = ps != null ? ps.getState() : PlaybackState.STATE_NONE;
                if (st == PlaybackState.STATE_PLAYING) {
                    return mc;
                }
                if (fallback == null && st != PlaybackState.STATE_NONE && st != PlaybackState.STATE_STOPPED) {
                    fallback = mc;
                }
            }
            return fallback != null ? fallback : list.get(0);
        } catch (SecurityException se) {
            return null;
        } catch (Throwable t) {
            Log.w(TAG, "getActiveSessions failed: " + t.getMessage());
            return null;
        }
    }

    public boolean isMediaHasSession() { return mMediaHasSession; }
    public boolean isMediaPlaying() { return mMediaPlaying; }
    public String getMediaPackage() { return mMediaPackage; }
    public String getMediaTitle() { return mMediaTitle; }
    public String getMediaArtist() { return mMediaArtist; }
    public String getMediaAlbum() { return mMediaAlbum; }
    public long getMediaDurationMs() { return mMediaDurationMs; }
    public long getMediaPositionMs() { return mMediaPositionMs; }
    public int getMediaArtVersion() { return mMediaArtVersion; }
    public byte[] getMediaArtPng() { return mMediaArtPng; }

    public void mediaTogglePlayPause() {
        MediaController mc = mActiveController != null ? mActiveController : findBestController();
        if (mc != null) {
            try {
                PlaybackState ps = mc.getPlaybackState();
                boolean playing = ps != null && ps.getState() == PlaybackState.STATE_PLAYING;
                if (playing) {
                    mc.getTransportControls().pause();
                } else {
                    mc.getTransportControls().play();
                }
                return;
            } catch (Throwable ignored) {
            }
        }
        dispatchMediaKey(KeyEvent.KEYCODE_MEDIA_PLAY_PAUSE);
    }

    public void mediaNext() {
        MediaController mc = mActiveController != null ? mActiveController : findBestController();
        if (mc != null) {
            try {
                mc.getTransportControls().skipToNext();
                return;
            } catch (Throwable ignored) {
            }
        }
        dispatchMediaKey(KeyEvent.KEYCODE_MEDIA_NEXT);
    }

    public void mediaPrevious() {
        MediaController mc = mActiveController != null ? mActiveController : findBestController();
        if (mc != null) {
            try {
                mc.getTransportControls().skipToPrevious();
                return;
            } catch (Throwable ignored) {
            }
        }
        dispatchMediaKey(KeyEvent.KEYCODE_MEDIA_PREVIOUS);
    }

    public void mediaSeekTo(long positionMs) {
        MediaController mc = mActiveController != null ? mActiveController : findBestController();
        if (mc != null) {
            try {
                mc.getTransportControls().seekTo(Math.max(0L, positionMs));
            } catch (Throwable ignored) {
            }
        }
    }

    // --- System Quick Controls (Multi-Stream Volumes, Battery Saver, Brightness, Wi-Fi, Bluetooth, DND) ---

    private float getStreamVolume01(int stream, float fallback) {
        if (mAudioManager == null) {
            return fallback;
        }
        try {
            int max = Math.max(1, mAudioManager.getStreamMaxVolume(stream));
            int cur = mAudioManager.getStreamVolume(stream);
            return Math.max(0f, Math.min(1f, (float) cur / max));
        } catch (Throwable t) {
            return fallback;
        }
    }

    private void setStreamVolume01(int stream, float level01) {
        if (mAudioManager == null) {
            return;
        }
        try {
            float clamped = Math.max(0f, Math.min(1f, level01));
            int max = Math.max(1, mAudioManager.getStreamMaxVolume(stream));
            int vol = Math.max(0, Math.min(max, Math.round(clamped * max)));
            mAudioManager.setStreamVolume(stream, vol, 0);
        } catch (Throwable t) {
            Log.w(TAG, "setStreamVolume01(" + stream + ") failed: " + t.getMessage());
        }
    }

    public float getMediaVolume01() {
        return getStreamVolume01(AudioManager.STREAM_MUSIC, 0.7f);
    }

    public void setMediaVolume01(float level01) {
        setStreamVolume01(AudioManager.STREAM_MUSIC, level01);
    }

    public float getCallVolume01() {
        return getStreamVolume01(AudioManager.STREAM_VOICE_CALL, 0.75f);
    }

    public void setCallVolume01(float level01) {
        setStreamVolume01(AudioManager.STREAM_VOICE_CALL, level01);
    }

    public float getAlarmVolume01() {
        return getStreamVolume01(AudioManager.STREAM_ALARM, 0.80f);
    }

    public void setAlarmVolume01(float level01) {
        setStreamVolume01(AudioManager.STREAM_ALARM, level01);
    }

    public float getNotificationVolume01() {
        return getStreamVolume01(AudioManager.STREAM_NOTIFICATION, 0.70f);
    }

    public void setNotificationVolume01(float level01) {
        setStreamVolume01(AudioManager.STREAM_NOTIFICATION, level01);
    }

    public float getRingVolume01() {
        return getStreamVolume01(AudioManager.STREAM_RING, 0.75f);
    }

    public void setRingVolume01(float level01) {
        setStreamVolume01(AudioManager.STREAM_RING, level01);
    }

    public boolean isBatterySaverEnabled() {
        try {
            if (mPowerManager != null) {
                return mPowerManager.isPowerSaveMode();
            }
            return Settings.Global.getInt(mAppContext.getContentResolver(), "low_power", 0) != 0;
        } catch (Throwable t) {
            return false;
        }
    }

    public void setBatterySaverEnabled(boolean on) {
        mControlExecutor.execute(() -> mShizuku.setBatterySaverViaShizuku(on));
    }

    public boolean isAirplaneModeEnabled() {
        try {
            return Settings.Global.getInt(mAppContext.getContentResolver(), Settings.Global.AIRPLANE_MODE_ON, 0) != 0;
        } catch (Throwable t) {
            return false;
        }
    }

    public void setAirplaneModeEnabled(boolean on) {
        mControlExecutor.execute(() -> mShizuku.setAirplaneModeViaShizuku(on));
    }

    public float getBrightness01() {
        try {
            int raw = Settings.System.getInt(mAppContext.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS, -1);
            if (raw >= 0) {
                return Math.max(0.02f, Math.min(1f, raw / 255f));
            }
        } catch (Throwable ignored) {
        }
        try {
            if (mActivity != null && mActivity.getWindow() != null) {
                float winB = mActivity.getWindow().getAttributes().screenBrightness;
                if (winB >= 0f) {
                    return Math.max(0.02f, Math.min(1f, winB));
                }
            }
        } catch (Throwable ignored) {
        }
        return 0.9f;
    }

    public void setBrightness01(float level01) {
        final float clamped = Math.max(0.02f, Math.min(1f, level01));
        if (mActivity != null) {
            mActivity.runOnUiThread(() -> {
                try {
                    Window w = mActivity.getWindow();
                    if (w != null) {
                        WindowManager.LayoutParams lp = w.getAttributes();
                        lp.screenBrightness = clamped;
                        w.setAttributes(lp);
                    }
                } catch (Throwable ignored) {
                }
            });
        }
        mControlExecutor.execute(() -> mShizuku.setBrightnessViaShizuku(clamped));
    }

    public boolean isWifiEnabled() {
        try {
            return Settings.Global.getInt(mAppContext.getContentResolver(), Settings.Global.WIFI_ON, 1) != 0;
        } catch (Throwable t) {
            return true;
        }
    }

    public void setWifiEnabled(boolean on) {
        mControlExecutor.execute(() -> mShizuku.setWifiViaShizuku(on));
    }

    public boolean isBluetoothEnabled() {
        try {
            return Settings.Global.getInt(mAppContext.getContentResolver(), Settings.Global.BLUETOOTH_ON, 1) != 0;
        } catch (Throwable t) {
            return true;
        }
    }

    public void setBluetoothEnabled(boolean on) {
        mControlExecutor.execute(() -> mShizuku.setBluetoothViaShizuku(on));
    }

    public boolean isDndEnabled() {
        if (mLocalDnd) {
            return true;
        }
        try {
            if (mNotificationManager != null) {
                int filter = mNotificationManager.getCurrentInterruptionFilter();
                if (filter != NotificationManager.INTERRUPTION_FILTER_ALL
                        && filter != NotificationManager.INTERRUPTION_FILTER_UNKNOWN) {
                    return true;
                }
            }
            return Settings.Global.getInt(mAppContext.getContentResolver(), "zen_mode", 0) != 0;
        } catch (Throwable t) {
            return false;
        }
    }

    public void setDndEnabled(boolean on) {
        mLocalDnd = on;
        try {
            if (mNotificationManager != null && mNotificationManager.isNotificationPolicyAccessGranted()) {
                mNotificationManager.setInterruptionFilter(on
                        ? NotificationManager.INTERRUPTION_FILTER_PRIORITY
                        : NotificationManager.INTERRUPTION_FILTER_ALL);
            }
        } catch (Throwable ignored) {
        }
        mControlExecutor.execute(() -> mShizuku.setDndViaShizuku(on));
    }

    private void dispatchMediaKey(int keyCode) {
        if (mAudioManager == null) {
            return;
        }
        try {
            long now = SystemClock.uptimeMillis();
            mAudioManager.dispatchMediaKeyEvent(new KeyEvent(now, now, KeyEvent.ACTION_DOWN, keyCode, 0));
            mAudioManager.dispatchMediaKeyEvent(new KeyEvent(now, now + 10, KeyEvent.ACTION_UP, keyCode, 0));
        } catch (Throwable t) {
            Log.w(TAG, "dispatchMediaKey failed: " + t.getMessage());
        }
    }

    public float getBatteryTemperatureCelsius() {
        try {
            Intent intent = mAppContext.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
            if (intent != null) {
                int tenths = intent.getIntExtra(BatteryManager.EXTRA_TEMPERATURE, -1000);
                if (tenths > -500) {
                    return tenths / 10.0f;
                }
            }
        } catch (Throwable t) {
            Log.w(TAG, "getBatteryTemperatureCelsius failed: " + t.getMessage());
        }
        return -1.0f;
    }

    private static String getMetaText(MediaMetadata meta, String key) {
        CharSequence cs = meta.getText(key);
        if (TextUtils.isEmpty(cs)) {
            String s = meta.getString(key);
            return s != null ? s.trim() : "";
        }
        return cs.toString().trim();
    }

    private static byte[] encodeArtPng(Bitmap src) {
        if (src == null || src.isRecycled() || src.getWidth() <= 0 || src.getHeight() <= 0) {
            return null;
        }
        Bitmap scaled = src;
        boolean ownsScaled = false;
        int w = src.getWidth();
        int h = src.getHeight();
        if (w > MAX_ART_DIM || h > MAX_ART_DIM) {
            float scale = (float) MAX_ART_DIM / Math.max(w, h);
            int nw = Math.max(1, Math.round(w * scale));
            int nh = Math.max(1, Math.round(h * scale));
            scaled = Bitmap.createScaledBitmap(src, nw, nh, true);
            ownsScaled = scaled != src;
        }
        ByteArrayOutputStream baos = new ByteArrayOutputStream();
        scaled.compress(Bitmap.CompressFormat.JPEG, 88, baos);
        if (ownsScaled) {
            scaled.recycle();
        }
        return baos.toByteArray();
    }
}
