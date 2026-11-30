package com.brenpoly.cardboardxr.system;

import android.app.ActivityOptions;
import android.app.Notification;
import android.app.PendingIntent;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ApplicationInfo;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Path;
import android.graphics.drawable.AdaptiveIconDrawable;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.Icon;
import android.os.Build;
import android.os.Bundle;
import android.provider.Settings;
import android.service.notification.NotificationListenerService;
import android.service.notification.StatusBarNotification;
import android.text.TextUtils;
import android.util.Log;

import com.brenpoly.cardboardxr.phoneapps.ShizukuSessionManager;

import java.io.ByteArrayOutputStream;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.atomic.AtomicInteger;

// Listens for live Android notifications on the host phone and maintains a bounded history
// alongside circular app icons for CardboardXR's head-up banner and Notification Center.
public final class CardboardNotificationListener extends NotificationListenerService {
    private static final String TAG = "CardboardXRNotif";
    private static final int MAX_HISTORY = 25;

    public static final class NotificationItem {
        public final int id;
        public final String key;
        public final String packageName;
        public final String appName;
        public final String title;
        public final String text;
        public final long postTimeMs;

        NotificationItem(int id, String key, String packageName, String appName, String title, String text, long postTimeMs) {
            this.id = id;
            this.key = key;
            this.packageName = packageName;
            this.appName = appName;
            this.title = title;
            this.text = text;
            this.postTimeMs = postTimeMs;
        }
    }

    public static final class UrgentEventItem {
        public final String key;
        public final String packageName;
        public final String appName;
        public final String title;
        public final String text;
        public final int eventType; // 1=Alarm, 2=Timer, 3=Call, 4=SystemEvent
        public final String action0Label;
        public final String action1Label;
        public final long postTimeMs;

        UrgentEventItem(String key, String packageName, String appName, String title, String text,
                        int eventType, String action0Label, String action1Label, long postTimeMs) {
            this.key = key;
            this.packageName = packageName;
            this.appName = appName;
            this.title = title;
            this.text = text;
            this.eventType = eventType;
            this.action0Label = action0Label;
            this.action1Label = action1Label;
            this.postTimeMs = postTimeMs;
        }
    }

    public static final class CallEventItem {
        public final String key;
        public final String packageName;
        public final String appName;
        public final String callerName;
        public final String statusText;
        public final boolean isVideoCall;
        public final long postTimeMs;

        CallEventItem(String key, String packageName, String appName, String callerName, String statusText,
                      boolean isVideoCall, long postTimeMs) {
            this.key = key;
            this.packageName = packageName;
            this.appName = appName;
            this.callerName = callerName;
            this.statusText = statusText;
            this.isVideoCall = isVideoCall;
            this.postTimeMs = postTimeMs;
        }
    }

    private static final class CallParseResult {
        boolean isCallNotification;
        boolean isRingingIncoming;
        CallEventItem item;
        PendingIntent answerIntent;
        PendingIntent declineIntent;
        PendingIntent contentIntent;
    }

    private static volatile CardboardNotificationListener sInstance;
    private static volatile boolean sConnected;
    private static final Object sLock = new Object();
    private static final Object sFilterLock = new Object();
    private static final List<NotificationItem> sHistory = new ArrayList<>();
    private static final List<UrgentEventItem> sUrgentEvents = new ArrayList<>();
    private static final ConcurrentHashMap<String, byte[]> sIconCache = new ConcurrentHashMap<>();
    private static final ConcurrentHashMap<String, PendingIntent> sContentIntents = new ConcurrentHashMap<>();
    private static final ConcurrentHashMap<String, PendingIntent[]> sUrgentActions = new ConcurrentHashMap<>();
    private static final ConcurrentHashMap<String, PendingIntent[]> sCallActions = new ConcurrentHashMap<>();
    private static final Set<String> sActiveCallKeys = new HashSet<>();
    private static volatile CallEventItem sIncomingCall;
    private static volatile int sCallVersion = 1;
    private static final AtomicInteger sNextId = new AtomicInteger(1);
    private static volatile int sHistoryVersion = 1;
    private static volatile int sUrgentVersion = 1;
    private static volatile int sLatestIncomingId = 0;
    private static volatile boolean sSuppressRequested;
    private static boolean sDidSuppress;
    private static int sSavedInterruptionFilter = INTERRUPTION_FILTER_ALL;

    @Override
    public void onListenerConnected() {
        super.onListenerConnected();
        sInstance = this;
        sConnected = true;
        Log.i(TAG, "NotificationListenerService connected");
        applySuppressionIfConnected();
        try {
            StatusBarNotification[] active = getActiveNotifications();
            if (active != null) {
                synchronized (sLock) {
                    sHistory.clear();
                    sUrgentEvents.clear();
                    sUrgentActions.clear();
                    sActiveCallKeys.clear();
                    sCallActions.clear();
                    sIncomingCall = null;
                    for (int i = active.length - 1; i >= 0; i--) {
                        CallParseResult callRes = detectCallNotification(this, active[i]);
                        if (callRes.isCallNotification) {
                            String rawKey = active[i].getKey();
                            if (rawKey != null) {
                                sActiveCallKeys.add(rawKey);
                            }
                            if (callRes.isRingingIncoming && callRes.item != null) {
                                sIncomingCall = callRes.item;
                                sCallActions.put(callRes.item.key, new PendingIntent[]{
                                        callRes.answerIntent, callRes.declineIntent, callRes.contentIntent
                                });
                            }
                        }
                        UrgentEventItem urgent = callRes.isCallNotification ? null : tryBuildUrgentEvent(this, active[i]);
                        if (urgent != null) {
                            addUrgentLocked(urgent, false);
                        }
                        NotificationItem item = callRes.isRingingIncoming ? null : buildItem(this, active[i]);
                        if (item != null) {
                            addLocked(item, false);
                        }
                    }
                    sHistoryVersion++;
                    sUrgentVersion++;
                    sCallVersion++;
                }
            }
        } catch (Throwable t) {
            Log.w(TAG, "Failed reading initial active notifications: " + t.getMessage());
        }
    }

    @Override
    public void onListenerDisconnected() {
        synchronized (sFilterLock) {
            if (sDidSuppress && sInstance == this) {
                try {
                    requestInterruptionFilter(sSavedInterruptionFilter);
                } catch (Throwable ignored) {
                }
                sDidSuppress = false;
            }
        }
        sConnected = false;
        if (sInstance == this) {
            sInstance = null;
        }
        Log.i(TAG, "NotificationListenerService disconnected");
        super.onListenerDisconnected();
    }

    public static boolean isHeadsUpSuppressedRequested() {
        return sSuppressRequested;
    }

    public static void setSuppressHeadsUp(boolean suppress) {
        sSuppressRequested = suppress;
        applySuppressionIfConnected();
    }

    private static void applySuppressionIfConnected() {
        CardboardNotificationListener inst = sInstance;
        if (inst == null || !sConnected) {
            return;
        }
        synchronized (sFilterLock) {
            try {
                if (sSuppressRequested) {
                    if (!sDidSuppress) {
                        int current = inst.getCurrentInterruptionFilter();
                        if (current == INTERRUPTION_FILTER_ALL
                                || current == INTERRUPTION_FILTER_PRIORITY
                                || current == INTERRUPTION_FILTER_UNKNOWN) {
                            sSavedInterruptionFilter = current == INTERRUPTION_FILTER_UNKNOWN
                                    ? INTERRUPTION_FILTER_ALL
                                    : current;
                            sDidSuppress = true;
                            inst.requestInterruptionFilter(INTERRUPTION_FILTER_ALARMS);
                            Log.i(TAG, "Heads-up notifications suppressed while in VR (prev=" + sSavedInterruptionFilter + ")");
                        }
                    }
                } else if (sDidSuppress) {
                    sDidSuppress = false;
                    inst.requestInterruptionFilter(sSavedInterruptionFilter);
                    Log.i(TAG, "Restored Android notification filter=" + sSavedInterruptionFilter);
                }
            } catch (Throwable t) {
                Log.w(TAG, "applySuppressionIfConnected failed: " + t.getMessage());
            }
        }
    }

    @Override
    public void onNotificationPosted(StatusBarNotification sbn) {
        if (sbn == null) {
            return;
        }
        String rawKey = sbn.getKey();
        CallParseResult callRes = detectCallNotification(this, sbn);
        UrgentEventItem urgent = callRes.isCallNotification ? null : tryBuildUrgentEvent(this, sbn);
        NotificationItem item = callRes.isRingingIncoming ? null : buildItem(this, sbn);
        if (!callRes.isCallNotification && urgent == null && item == null) {
            if (rawKey != null) {
                synchronized (sLock) {
                    if (removeUrgentByKeyLocked(rawKey)) {
                        sUrgentVersion++;
                    }
                    if (clearCallKeyLocked(rawKey)) {
                        sCallVersion++;
                    }
                }
            }
            return;
        }
        synchronized (sLock) {
            if (callRes.isCallNotification) {
                if (rawKey != null) {
                    sActiveCallKeys.add(rawKey);
                }
                if (callRes.isRingingIncoming && callRes.item != null) {
                    PendingIntent[] prev = sCallActions.get(callRes.item.key);
                    PendingIntent ans = callRes.answerIntent != null ? callRes.answerIntent : (prev != null ? prev[0] : null);
                    PendingIntent dec = callRes.declineIntent != null ? callRes.declineIntent : (prev != null ? prev[1] : null);
                    PendingIntent cnt = callRes.contentIntent != null ? callRes.contentIntent : (prev != null ? prev[2] : null);
                    sIncomingCall = callRes.item;
                    sCallActions.put(callRes.item.key, new PendingIntent[]{ans, dec, cnt});
                    sCallVersion++;
                } else if (rawKey != null && sIncomingCall != null && rawKey.equals(sIncomingCall.key)) {
                    sIncomingCall = null;
                    sCallVersion++;
                }
            } else if (rawKey != null && clearCallKeyLocked(rawKey)) {
                sCallVersion++;
            }
            if (urgent != null) {
                removeUrgentByKeyLocked(urgent.key);
                addUrgentLocked(urgent, true);
                sUrgentVersion++;
            } else if (rawKey != null && removeUrgentByKeyLocked(rawKey)) {
                sUrgentVersion++;
            }
            if (item != null) {
                removeByKeyLocked(item.key);
                addLocked(item, true);
                sHistoryVersion++;
                sLatestIncomingId = item.id;
            }
        }
        if (callRes.item != null) {
            cachePackageIcon(this, callRes.item.packageName, sbn);
        }
        if (callRes.isRingingIncoming && sSuppressRequested) {
            ShizukuSessionManager mgr = ShizukuSessionManager.getExisting();
            if (mgr != null && mgr.isReady()) {
                mgr.suppressCallOverlayViaShizuku(callRes.item != null ? callRes.item.packageName : "");
            }
        }
        if (item != null) {
            cachePackageIcon(this, item.packageName, sbn);
        }
    }

    @Override
    public void onNotificationRemoved(StatusBarNotification sbn) {
        if (sbn == null || sbn.getKey() == null) {
            return;
        }
        synchronized (sLock) {
            if (removeByKeyLocked(sbn.getKey())) {
                sHistoryVersion++;
            }
            if (removeUrgentByKeyLocked(sbn.getKey())) {
                sUrgentVersion++;
            }
            if (clearCallKeyLocked(sbn.getKey())) {
                sCallVersion++;
            }
        }
    }

    private static void addUrgentLocked(UrgentEventItem item, boolean toFront) {
        if (toFront) {
            sUrgentEvents.add(0, item);
        } else {
            sUrgentEvents.add(item);
        }
        while (sUrgentEvents.size() > 8) {
            UrgentEventItem removed = sUrgentEvents.remove(sUrgentEvents.size() - 1);
            sUrgentActions.remove(removed.key);
        }
    }

    private static boolean removeUrgentByKeyLocked(String key) {
        if (key == null) {
            return false;
        }
        sUrgentActions.remove(key);
        for (int i = sUrgentEvents.size() - 1; i >= 0; i--) {
            if (key.equals(sUrgentEvents.get(i).key)) {
                sUrgentEvents.remove(i);
                return true;
            }
        }
        return false;
    }

    private static UrgentEventItem tryBuildUrgentEvent(Context ctx, StatusBarNotification sbn) {
        if (sbn == null) {
            return null;
        }
        String pkg = sbn.getPackageName();
        Notification n = sbn.getNotification();
        if (pkg == null || n == null || pkg.equals(ctx.getPackageName())) {
            return null;
        }
        if ((n.flags & Notification.FLAG_GROUP_SUMMARY) != 0) {
            return null;
        }

        String category = n.category != null ? n.category : "";
        String pkgLower = pkg.toLowerCase();
        String title = "";
        String body = "";
        Bundle extras = n.extras;
        if (extras != null) {
            CharSequence t = extras.getCharSequence(Notification.EXTRA_TITLE);
            if (TextUtils.isEmpty(t)) t = extras.getCharSequence(Notification.EXTRA_TITLE_BIG);
            CharSequence b = extras.getCharSequence(Notification.EXTRA_BIG_TEXT);
            if (TextUtils.isEmpty(b)) b = extras.getCharSequence(Notification.EXTRA_TEXT);
            if (TextUtils.isEmpty(b)) b = extras.getCharSequence(Notification.EXTRA_SUB_TEXT);
            if (!TextUtils.isEmpty(t)) title = t.toString().trim();
            if (!TextUtils.isEmpty(b)) body = b.toString().trim();
        }
        if (title.isEmpty() && n.tickerText != null) {
            title = n.tickerText.toString().trim();
        }

        Notification.Action[] actions = n.actions;
        boolean hasActions = actions != null && actions.length > 0;
        StringBuilder actionsConcat = new StringBuilder();
        if (actions != null) {
            for (Notification.Action a : actions) {
                if (a != null && a.title != null) {
                    actionsConcat.append(' ').append(a.title.toString().toLowerCase());
                }
            }
        }
        String joined = (title + " " + body + " " + actionsConcat).toLowerCase();
        boolean isClockPkg = pkgLower.contains("deskclock") || pkgLower.contains("clock") || pkgLower.contains("alarm");

        // Ignore silent "Prossima sveglia / Upcoming alarm" previews unless they have a ringing stop/dismiss action.
        if (joined.contains("upcoming alarm") || joined.contains("prossima sveglia")) {
            return null;
        }

        boolean isTimer = isClockPkg && (joined.contains("timer") || joined.contains("scadut")
                || joined.contains("time's up") || joined.contains("countdown")
                || joined.contains("stopwatch") || joined.contains("cronometro")
                || joined.contains("+1") || joined.contains("aggiungi"));
        boolean isAlarm = Notification.CATEGORY_ALARM.equals(category)
                || (isClockPkg && !isTimer && (n.fullScreenIntent != null || hasStopOrSnoozeWord(joined)));
        boolean isCall = Notification.CATEGORY_CALL.equals(category);
        if (isCall) {
            return null;
        }
        boolean isSystemFullScreen = n.fullScreenIntent != null
                && !Notification.CATEGORY_TRANSPORT.equals(category);

        if (!isTimer && !isAlarm && !isSystemFullScreen) {
            return null;
        }

        int eventType = isTimer ? 2 : (isAlarm ? 1 : 4);
        String appName = resolveAppName(ctx, pkg);
        if (title.isEmpty()) {
            title = eventType == 1 ? "Sveglia" : (eventType == 2 ? "Timer" : appName);
        }
        String itemKey = sbn.getKey() != null ? sbn.getKey() : (pkg + "#" + sbn.getId());

        // Order actions so primary (0) is Dismiss/Stop/Decline and secondary (1) is Snooze/+1 min/Answer.
        PendingIntent p0 = null;
        PendingIntent p1 = null;
        String l0 = "";
        String l1 = "";
        if (actions != null) {
            for (Notification.Action a : actions) {
                if (a == null || a.actionIntent == null || TextUtils.isEmpty(a.title)) {
                    continue;
                }
                String lbl = a.title.toString().trim();
                String low = lbl.toLowerCase();
                boolean looksPrimary = low.contains("dismiss") || low.contains("stop") || low.contains("interrompi")
                        || low.contains("disattiva") || low.contains("spegni") || low.contains("ignora")
                        || low.contains("chiudi") || low.contains("decline") || low.contains("rifiuta");
                boolean looksSecondary = low.contains("snooze") || low.contains("posticipa")
                        || low.contains("ripeti") || low.contains("+1") || low.contains("answer")
                        || low.contains("rispondi");
                if (looksPrimary && p0 == null) {
                    l0 = lbl;
                    p0 = a.actionIntent;
                } else if (looksSecondary && p1 == null) {
                    l1 = lbl;
                    p1 = a.actionIntent;
                } else if (p0 == null) {
                    l0 = lbl;
                    p0 = a.actionIntent;
                } else if (p1 == null) {
                    l1 = lbl;
                    p1 = a.actionIntent;
                }
            }
        }
        if (p0 == null && n.contentIntent != null) {
            p0 = n.contentIntent;
        }
        if (l0.isEmpty()) {
            l0 = "Disattiva";
        }
        sUrgentActions.put(itemKey, new PendingIntent[]{p0, p1});
        return new UrgentEventItem(itemKey, pkg, appName, title, body, eventType, l0, l1, sbn.getPostTime());
    }

    private static boolean hasStopOrSnoozeWord(String low) {
        return low.contains("dismiss") || low.contains("stop") || low.contains("snooze")
                || low.contains("interrompi") || low.contains("disattiva") || low.contains("posticipa")
                || low.contains("ignora") || low.contains("alarm") || low.contains("sveglia");
    }

    private static void addLocked(NotificationItem item, boolean toFront) {
        if (toFront) {
            sHistory.add(0, item);
        } else {
            sHistory.add(item);
        }
        while (sHistory.size() > MAX_HISTORY) {
            sHistory.remove(sHistory.size() - 1);
        }
    }

    private static boolean removeByKeyLocked(String key) {
        if (key == null) {
            return false;
        }
        for (int i = sHistory.size() - 1; i >= 0; i--) {
            if (key.equals(sHistory.get(i).key)) {
                sHistory.remove(i);
                sContentIntents.remove(key);
                return true;
            }
        }
        sContentIntents.remove(key);
        return false;
    }

    private static NotificationItem buildItem(Context ctx, StatusBarNotification sbn) {
        if (sbn == null) {
            return null;
        }
        String pkg = sbn.getPackageName();
        Notification n = sbn.getNotification();
        if (pkg == null || n == null || pkg.equals(ctx.getPackageName())) {
            return null;
        }
        if ((n.flags & Notification.FLAG_GROUP_SUMMARY) != 0) {
            return null;
        }
        Bundle extras = n.extras;
        if (Notification.CATEGORY_TRANSPORT.equals(n.category)
                || (extras != null && extras.containsKey(Notification.EXTRA_MEDIA_SESSION))) {
            return null;
        }
        boolean isSystemPkg = "android".equals(pkg) || "com.android.systemui".equals(pkg);
        if (sbn.isOngoing() && (isSystemPkg || (n.flags & Notification.FLAG_FOREGROUND_SERVICE) != 0)) {
            return null;
        }

        String title = "";
        String body = "";
        if (extras != null) {
            CharSequence t = extras.getCharSequence(Notification.EXTRA_TITLE);
            if (TextUtils.isEmpty(t)) {
                t = extras.getCharSequence(Notification.EXTRA_TITLE_BIG);
            }
            CharSequence b = extras.getCharSequence(Notification.EXTRA_BIG_TEXT);
            if (TextUtils.isEmpty(b)) {
                b = extras.getCharSequence(Notification.EXTRA_TEXT);
            }
            if (TextUtils.isEmpty(b)) {
                b = extras.getCharSequence(Notification.EXTRA_SUB_TEXT);
            }
            if (!TextUtils.isEmpty(t)) {
                title = t.toString().trim();
            }
            if (!TextUtils.isEmpty(b)) {
                body = b.toString().trim();
            }
        }
        if (title.isEmpty() && n.tickerText != null) {
            title = n.tickerText.toString().trim();
        }
        if (title.isEmpty() && body.isEmpty()) {
            return null;
        }

        String appName = resolveAppName(ctx, pkg);
        if (title.isEmpty()) {
            title = appName;
        }
        String itemKey = sbn.getKey() != null ? sbn.getKey() : (pkg + "#" + sbn.getId());
        if (n.contentIntent != null) {
            sContentIntents.put(itemKey, n.contentIntent);
        }
        cachePackageIcon(ctx, pkg, sbn);
        return new NotificationItem(
                sNextId.getAndIncrement(),
                itemKey,
                pkg,
                appName,
                title,
                body,
                sbn.getPostTime());
    }

    private static String resolveAppName(Context ctx, String pkg) {
        try {
            PackageManager pm = ctx.getPackageManager();
            ApplicationInfo ai = pm.getApplicationInfo(pkg, 0);
            CharSequence lbl = pm.getApplicationLabel(ai);
            if (!TextUtils.isEmpty(lbl)) {
                return lbl.toString().trim();
            }
        } catch (Throwable ignored) {
        }
        return pkg;
    }

    static byte[] cachePackageIcon(Context ctx, String pkg, StatusBarNotification sbn) {
        if (pkg == null || pkg.isEmpty()) {
            return null;
        }
        byte[] existing = sIconCache.get(pkg);
        if (existing != null) {
            return existing;
        }
        Drawable drawable = null;
        try {
            PackageManager pm = ctx.getPackageManager();
            drawable = pm.getApplicationIcon(pkg);
        } catch (Throwable ignored) {
        }
        if (drawable == null && sbn != null && sbn.getNotification() != null && Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) {
            try {
                Icon small = sbn.getNotification().getSmallIcon();
                if (small != null) {
                    drawable = small.loadDrawable(ctx);
                }
            } catch (Throwable ignored) {
            }
        }
        byte[] png = renderCircularIconPng(drawable);
        if (png != null) {
            sIconCache.put(pkg, png);
        }
        return png;
    }

    static byte[] renderCircularIconPng(Drawable icon) {
        if (icon == null) {
            return null;
        }
        final int size = 96;
        Bitmap bmp = Bitmap.createBitmap(size, size, Bitmap.Config.ARGB_8888);
        Canvas canvas = new Canvas(bmp);
        Path circle = new Path();
        circle.addCircle(size * 0.5f, size * 0.5f, size * 0.5f, Path.Direction.CW);
        canvas.clipPath(circle);

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && icon instanceof AdaptiveIconDrawable) {
            AdaptiveIconDrawable adaptive = (AdaptiveIconDrawable) icon;
            int inset = size / 4;
            Drawable bg = adaptive.getBackground();
            if (bg != null) {
                bg.setBounds(-inset, -inset, size + inset, size + inset);
                bg.draw(canvas);
            }
            Drawable fg = adaptive.getForeground();
            if (fg != null) {
                fg.setBounds(-inset, -inset, size + inset, size + inset);
                fg.draw(canvas);
            }
        } else {
            icon.setBounds(0, 0, size, size);
            icon.draw(canvas);
        }

        ByteArrayOutputStream baos = new ByteArrayOutputStream();
        bmp.compress(Bitmap.CompressFormat.PNG, 92, baos);
        bmp.recycle();
        return baos.toByteArray();
    }

    public static boolean isConnected() {
        return sConnected;
    }

    public static boolean isAccessEnabled(Context context) {
        if (sConnected) {
            return true;
        }
        if (context == null) {
            return false;
        }
        try {
            String flat = Settings.Secure.getString(context.getContentResolver(), "enabled_notification_listeners");
            if (TextUtils.isEmpty(flat)) {
                return false;
            }
            String full = new ComponentName(context.getPackageName(), CardboardNotificationListener.class.getName()).flattenToString();
            String shortName = new ComponentName(context.getPackageName(), CardboardNotificationListener.class.getName()).flattenToShortString();
            return flat.contains(full) || flat.contains(shortName);
        } catch (Throwable ignored) {
            return false;
        }
    }

    public static int getHistoryVersion() {
        return sHistoryVersion;
    }

    public static int getLatestIncomingId() {
        return sLatestIncomingId;
    }

    public static int getUrgentEventVersion() {
        return sUrgentVersion;
    }

    public static UrgentEventItem getTopUrgentEvent() {
        synchronized (sLock) {
            return sUrgentEvents.isEmpty() ? null : sUrgentEvents.get(0);
        }
    }

    public static void triggerUrgentAction(String key, int actionIndex) {
        if (key == null || key.isEmpty()) {
            return;
        }
        PendingIntent[] intents = sUrgentActions.get(key);
        PendingIntent target = (intents != null && actionIndex >= 0 && actionIndex < intents.length)
                ? intents[actionIndex]
                : null;
        if (target != null) {
            try {
                target.send();
            } catch (Throwable t) {
                Log.w(TAG, "triggerUrgentAction send failed: " + t.getMessage());
            }
        } else {
            dismissByKey(key);
        }
        synchronized (sLock) {
            if (removeUrgentByKeyLocked(key)) {
                sUrgentVersion++;
            }
        }
    }

    public static void dismissUrgentEvent(String key) {
        if (key == null || key.isEmpty()) {
            return;
        }
        synchronized (sLock) {
            if (removeUrgentByKeyLocked(key)) {
                sUrgentVersion++;
            }
        }
        dismissByKey(key);
    }

    private static boolean clearCallKeyLocked(String key) {
        if (key == null) {
            return false;
        }
        sActiveCallKeys.remove(key);
        sCallActions.remove(key);
        if (sIncomingCall != null && key.equals(sIncomingCall.key)) {
            sIncomingCall = null;
            return true;
        }
        return false;
    }

    @SuppressWarnings("deprecation")
    private static CallParseResult detectCallNotification(Context ctx, StatusBarNotification sbn) {
        CallParseResult res = new CallParseResult();
        if (sbn == null) {
            return res;
        }
        String pkg = sbn.getPackageName();
        Notification n = sbn.getNotification();
        if (pkg == null || n == null || pkg.equals(ctx.getPackageName())
                || (n.flags & Notification.FLAG_GROUP_SUMMARY) != 0) {
            return res;
        }

        Bundle extras = n.extras;
        String category = n.category != null ? n.category : "";
        String template = extras != null ? extras.getString(Notification.EXTRA_TEMPLATE, "") : "";
        boolean isCallStyle = "android.app.Notification$CallStyle".equals(template);
        boolean isCallCat = Notification.CATEGORY_CALL.equals(category);

        String title = "";
        String body = "";
        int callType = 0;
        boolean callIsVideoExtra = false;
        PendingIntent extraAnswer = null;
        PendingIntent extraDecline = null;

        if (extras != null) {
            CharSequence t = extras.getCharSequence(Notification.EXTRA_TITLE);
            if (TextUtils.isEmpty(t)) t = extras.getCharSequence(Notification.EXTRA_TITLE_BIG);
            CharSequence b = extras.getCharSequence(Notification.EXTRA_BIG_TEXT);
            if (TextUtils.isEmpty(b)) b = extras.getCharSequence(Notification.EXTRA_TEXT);
            if (TextUtils.isEmpty(b)) b = extras.getCharSequence(Notification.EXTRA_SUB_TEXT);
            if (!TextUtils.isEmpty(t)) title = t.toString().trim();
            if (!TextUtils.isEmpty(b)) body = b.toString().trim();
            callType = extras.getInt("android.callType", 0);
            callIsVideoExtra = extras.getBoolean("android.callIsVideo", false);
            try {
                extraAnswer = readExtraPendingIntent(extras, "android.answerIntent");
                extraDecline = readExtraPendingIntent(extras, "android.declineIntent");
                if (extraDecline == null) {
                    extraDecline = readExtraPendingIntent(extras, "android.hangUpIntent");
                }
            } catch (Throwable ignored) {
            }
        }
        if (title.isEmpty() && n.tickerText != null) {
            title = n.tickerText.toString().trim();
        }

        PendingIntent actionAnswer = extraAnswer;
        PendingIntent actionDecline = extraDecline;
        StringBuilder actionsText = new StringBuilder();
        if (n.actions != null) {
            for (Notification.Action a : n.actions) {
                if (a == null || TextUtils.isEmpty(a.title)) {
                    continue;
                }
                String low = a.title.toString().trim().toLowerCase();
                actionsText.append(' ').append(low);
                if (a.actionIntent == null) {
                    continue;
                }
                if (actionAnswer == null && (low.contains("answer") || low.contains("rispondi")
                        || low.contains("accetta") || low.contains("accept")
                        || low.contains("pick up") || low.contains("video"))) {
                    actionAnswer = a.actionIntent;
                } else if (actionDecline == null && (low.contains("decline") || low.contains("rifiuta")
                        || low.contains("reject") || low.contains("ignora") || low.contains("dismiss")
                        || low.contains("hang up") || low.contains("termina")
                        || low.contains("riaggancia") || low.contains("end") || low.contains("chiudi"))) {
                    actionDecline = a.actionIntent;
                }
            }
            // Canonical CallStyle action slot fallback if localized labels didn't match keywords.
            if (isCallStyle && n.actions.length >= 2 && (actionAnswer == null || actionDecline == null)) {
                if (actionDecline == null && n.actions[0] != null) {
                    actionDecline = n.actions[0].actionIntent;
                }
                if (actionAnswer == null && n.actions[1] != null) {
                    actionAnswer = n.actions[1].actionIntent;
                }
            }
        }

        String pkgLow = pkg.toLowerCase();
        boolean knownCallApp = pkgLow.contains("whatsapp") || pkgLow.contains("dialer")
                || pkgLow.contains("incallui") || pkgLow.contains("telegram")
                || pkgLow.contains("orca") || pkgLow.contains("tachyon")
                || pkgLow.contains("discord") || pkgLow.contains("skype")
                || pkgLow.contains("viber") || pkgLow.contains("zoom");

        res.isCallNotification = isCallCat || isCallStyle || (knownCallApp && actionAnswer != null && actionDecline != null);
        if (!res.isCallNotification) {
            return res;
        }

        String joined = (title + " " + body + " " + actionsText).toLowerCase();
        boolean hasRingButtons = actionAnswer != null && actionDecline != null;
        boolean explicitRinging = callType == 1 || (callType != 2 && hasRingButtons);
        res.isRingingIncoming = explicitRinging;
        if (!res.isRingingIncoming) {
            return res;
        }

        boolean isVideo = callIsVideoExtra || joined.contains("videochiamata")
                || joined.contains("video call") || joined.contains("videocall")
                || joined.contains("chiamata video") || joined.contains("video");
        String appName = resolveAppName(ctx, pkg);
        String callerName = title.isEmpty() ? appName : title;
        String statusText = body.isEmpty()
                ? (isVideo ? "Videochiamata in arrivo" : "Chiamata in arrivo")
                : body;
        String itemKey = sbn.getKey() != null ? sbn.getKey() : (pkg + "#" + sbn.getId());
        if (n.contentIntent != null) {
            sContentIntents.put(itemKey, n.contentIntent);
        }
        cachePackageIcon(ctx, pkg, sbn);

        res.answerIntent = actionAnswer != null ? actionAnswer : n.contentIntent;
        res.declineIntent = actionDecline;
        res.contentIntent = n.contentIntent;
        res.item = new CallEventItem(itemKey, pkg, appName, callerName, statusText, isVideo, sbn.getPostTime());
        return res;
    }

    @SuppressWarnings("deprecation")
    private static PendingIntent readExtraPendingIntent(Bundle extras, String key) {
        if (extras == null || key == null) {
            return null;
        }
        try {
            if (Build.VERSION.SDK_INT >= 33) {
                return extras.getParcelable(key, PendingIntent.class);
            }
            Object obj = extras.get(key);
            return obj instanceof PendingIntent ? (PendingIntent) obj : null;
        } catch (Throwable ignored) {
            return null;
        }
    }

    public static PendingIntent[] resolveCallActions(String key) {
        if (key == null || key.isEmpty()) {
            return new PendingIntent[]{null, null, null};
        }
        PendingIntent[] cached;
        synchronized (sLock) {
            cached = sCallActions.get(key);
        }
        if (cached != null && (cached[0] != null || cached[1] != null)) {
            return cached;
        }
        CardboardNotificationListener inst = sInstance;
        if (inst != null && sConnected) {
            try {
                StatusBarNotification[] active = inst.getActiveNotifications();
                if (active != null) {
                    for (StatusBarNotification sbn : active) {
                        if (sbn != null && key.equals(sbn.getKey())) {
                            CallParseResult res = detectCallNotification(inst, sbn);
                            PendingIntent[] live = new PendingIntent[]{
                                    res.answerIntent != null ? res.answerIntent : (cached != null ? cached[0] : null),
                                    res.declineIntent != null ? res.declineIntent : (cached != null ? cached[1] : null),
                                    res.contentIntent != null ? res.contentIntent : (cached != null ? cached[2] : null),
                            };
                            synchronized (sLock) {
                                sCallActions.put(key, live);
                            }
                            return live;
                        }
                    }
                }
            } catch (Throwable ignored) {
            }
        }
        return cached != null ? cached : new PendingIntent[]{null, null, getContentIntent(key)};
    }

    public static String resolveCallPackage(String key) {
        synchronized (sLock) {
            if (sIncomingCall != null && (key == null || key.isEmpty() || key.equals(sIncomingCall.key))) {
                return sIncomingCall.packageName != null ? sIncomingCall.packageName : "";
            }
        }
        CardboardNotificationListener inst = sInstance;
        if (inst != null && sConnected && key != null && !key.isEmpty()) {
            try {
                StatusBarNotification[] active = inst.getActiveNotifications();
                if (active != null) {
                    for (StatusBarNotification sbn : active) {
                        if (sbn != null && key.equals(sbn.getKey()) && sbn.getPackageName() != null) {
                            return sbn.getPackageName();
                        }
                    }
                }
            } catch (Throwable ignored) {
            }
        }
        return "";
    }

    public static void clearIncomingCallState(String key, boolean removeActiveKey) {
        if (key == null || key.isEmpty()) {
            return;
        }
        synchronized (sLock) {
            if (removeActiveKey) {
                clearCallKeyLocked(key);
                sCallVersion++;
            } else if (sIncomingCall != null && key.equals(sIncomingCall.key)) {
                sIncomingCall = null;
                sCallVersion++;
            }
        }
    }

    public static boolean sendPendingIntentWithBal(Context ctx, PendingIntent pi, Intent fillIn) {
        if (pi == null) {
            return false;
        }
        Bundle optsBundle = null;
        try {
            ActivityOptions opts = ActivityOptions.makeBasic();
            if (Build.VERSION.SDK_INT >= 34) {
                try {
                    ActivityOptions.class.getMethod("setPendingIntentBackgroundActivityStartMode", int.class).invoke(opts, 1);
                } catch (Throwable ignored) {
                }
                try {
                    ActivityOptions.class.getMethod("setPendingIntentCreatorBackgroundActivityStartMode", int.class).invoke(opts, 1);
                } catch (Throwable ignored) {
                }
            }
            optsBundle = opts.toBundle();
        } catch (Throwable ignored) {
        }
        if (ctx != null) {
            try {
                pi.send(ctx, 0, fillIn, null, null, null, optsBundle);
                return true;
            } catch (Throwable t) {
                if (fillIn != null) {
                    try {
                        pi.send(ctx, 0, null, null, null, null, optsBundle);
                        return true;
                    } catch (Throwable ignored) {
                    }
                }
            }
        }
        try {
            pi.send();
            return true;
        } catch (Throwable t) {
            Log.w(TAG, "sendPendingIntentWithBal failed: " + t.getMessage());
            return false;
        }
    }

    public static int getCallEventVersion() {
        return sCallVersion;
    }

    public static CallEventItem getIncomingCall() {
        synchronized (sLock) {
            return sIncomingCall;
        }
    }

    public static boolean hasActiveCallNotification() {
        synchronized (sLock) {
            return !sActiveCallKeys.isEmpty();
        }
    }

    public static boolean answerCall(Context ctx, String key, boolean preferRearCamera) {
        if (key == null || key.isEmpty()) {
            return false;
        }
        PendingIntent[] actions = resolveCallActions(key);
        clearIncomingCallState(key, false);
        PendingIntent target = actions[0] != null ? actions[0] : actions[2];
        if (target == null) {
            target = getContentIntent(key);
        }
        Intent fill = null;
        if (preferRearCamera) {
            fill = new Intent();
            fill.putExtra("android.intent.extras.CAMERA_FACING", 0);
            fill.putExtra("android.intent.extra.USE_FRONT_CAMERA", false);
            fill.putExtra("camerafacing", "back");
        }
        return sendPendingIntentWithBal(ctx, target, fill);
    }

    public static boolean declineCall(Context ctx, String key) {
        if (key == null || key.isEmpty()) {
            return false;
        }
        PendingIntent[] actions = resolveCallActions(key);
        clearIncomingCallState(key, true);
        PendingIntent decline = actions[1];
        boolean sent = sendPendingIntentWithBal(ctx, decline, null);
        dismissByKey(key);
        return sent;
    }

    public static List<NotificationItem> snapshot() {
        synchronized (sLock) {
            return new ArrayList<>(sHistory);
        }
    }

    public static byte[] getIconPng(Context ctx, String pkg) {
        if (pkg == null || pkg.isEmpty()) {
            return null;
        }
        byte[] cached = sIconCache.get(pkg);
        if (cached != null) {
            return cached;
        }
        return cachePackageIcon(ctx, pkg, null);
    }

    public static void dismissByKey(String key) {
        if (key == null || key.isEmpty()) {
            return;
        }
        synchronized (sLock) {
            if (removeByKeyLocked(key)) {
                sHistoryVersion++;
            }
        }
        CardboardNotificationListener inst = sInstance;
        if (inst != null && sConnected) {
            try {
                inst.cancelNotification(key);
            } catch (Throwable ignored) {
            }
        }
    }

    public static void clearAll() {
        synchronized (sLock) {
            sHistory.clear();
            sHistoryVersion++;
        }
        sContentIntents.clear();
    }

    public static PendingIntent getContentIntent(String key) {
        if (key == null || key.isEmpty()) {
            return null;
        }
        PendingIntent pi = sContentIntents.get(key);
        if (pi != null) {
            return pi;
        }
        CardboardNotificationListener inst = sInstance;
        if (inst != null && sConnected) {
            try {
                StatusBarNotification[] active = inst.getActiveNotifications();
                if (active != null) {
                    for (StatusBarNotification sbn : active) {
                        if (sbn != null && key.equals(sbn.getKey()) && sbn.getNotification() != null) {
                            PendingIntent activePi = sbn.getNotification().contentIntent;
                            if (activePi != null) {
                                sContentIntents.put(key, activePi);
                                return activePi;
                            }
                        }
                    }
                }
            } catch (Throwable ignored) {
            }
        }
        return null;
    }

    public static boolean sendContentIntentToDisplay(Context ctx, String key, int displayId) {
        if (ctx == null || displayId < 0) {
            return false;
        }
        PendingIntent pi = getContentIntent(key);
        if (pi == null) {
            return false;
        }
        try {
            ActivityOptions opts = ActivityOptions.makeBasic();
            if (Build.VERSION.SDK_INT >= 26) {
                opts.setLaunchDisplayId(displayId);
            }
            if (Build.VERSION.SDK_INT >= 34) {
                try {
                    ActivityOptions.class.getMethod("setPendingIntentBackgroundActivityStartMode", int.class).invoke(opts, 1);
                } catch (Throwable ignored) {
                }
                try {
                    ActivityOptions.class.getMethod("setPendingIntentCreatorBackgroundActivityStartMode", int.class).invoke(opts, 1);
                } catch (Throwable ignored) {
                }
            }
            pi.send(ctx, 0, null, null, null, null, opts.toBundle());
            return true;
        } catch (Throwable t) {
            Log.w(TAG, "sendContentIntentToDisplay failed for key=" + key + ": " + t.getMessage());
            return false;
        }
    }
}
