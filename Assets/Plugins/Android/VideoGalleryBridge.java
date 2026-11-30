package com.brenpoly.cardboardxr.video;

import android.app.Activity;
import android.content.ContentResolver;
import android.content.ContentUris;
import android.content.pm.PackageManager;
import android.database.Cursor;
import android.net.Uri;
import android.os.Build;
import android.provider.MediaStore;
import android.util.Log;

import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;

// Native Android video picker bridge for CardboardXR's 360 Video app:
//   - Requests runtime video permission (READ_MEDIA_VIDEO / READ_EXTERNAL_STORAGE)
//   - Queries MediaStore.Video.Media asynchronously (newest first)
//   - Copies user-selected 360/180 videos atomically into VideoLibrary's folder with live progress
public final class VideoGalleryBridge {
    private static final String TAG = "CardboardXRVideoPicker";
    private static final String PERM_READ_MEDIA_VIDEO = "android.permission.READ_MEDIA_VIDEO";
    private static final String PERM_READ_MEDIA_VISUAL_USER_SELECTED = "android.permission.READ_MEDIA_VISUAL_USER_SELECTED";
    private static final String PERM_READ_EXTERNAL_STORAGE = "android.permission.READ_EXTERNAL_STORAGE";
    private static final int MAX_QUERY_VIDEOS = 200;

    private static final class VideoRecord {
        final long id;
        final String name;
        final long durationMs;
        final int width;
        final int height;
        final long sizeBytes;

        VideoRecord(long id, String name, long durationMs, int width, int height, long sizeBytes) {
            this.id = id;
            this.name = name;
            this.durationMs = durationMs;
            this.width = width;
            this.height = height;
            this.sizeBytes = sizeBytes;
        }
    }

    private final Activity mActivity;
    private final ContentResolver mResolver;
    private final ExecutorService mListExecutor = Executors.newSingleThreadExecutor();
    private final ExecutorService mImportExecutor = Executors.newSingleThreadExecutor();

    private volatile List<VideoRecord> mVideos = Collections.emptyList();
    private final AtomicInteger mListVersion = new AtomicInteger(0);
    private final AtomicBoolean mRefreshing = new AtomicBoolean(false);

    private final AtomicBoolean mImporting = new AtomicBoolean(false);
    private final AtomicInteger mImportProgress = new AtomicInteger(0);
    private final AtomicInteger mImportVersion = new AtomicInteger(0);
    private volatile String mLastImportedPath = "";
    private volatile String mLastError = "";
    private volatile boolean mShutdown;

    public VideoGalleryBridge(Activity activity) {
        mActivity = activity;
        mResolver = activity.getApplicationContext().getContentResolver();
    }

    public boolean hasPermission() {
        if (Build.VERSION.SDK_INT >= 34) {
            return mActivity.checkSelfPermission(PERM_READ_MEDIA_VIDEO) == PackageManager.PERMISSION_GRANTED
                    || mActivity.checkSelfPermission(PERM_READ_MEDIA_VISUAL_USER_SELECTED) == PackageManager.PERMISSION_GRANTED;
        }
        if (Build.VERSION.SDK_INT >= 33) {
            return mActivity.checkSelfPermission(PERM_READ_MEDIA_VIDEO) == PackageManager.PERMISSION_GRANTED;
        }
        return mActivity.checkSelfPermission(PERM_READ_EXTERNAL_STORAGE) == PackageManager.PERMISSION_GRANTED;
    }

    public void requestPermission() {
        final String[] perms = Build.VERSION.SDK_INT >= 33
                ? new String[]{PERM_READ_MEDIA_VIDEO}
                : new String[]{PERM_READ_EXTERNAL_STORAGE};
        mActivity.runOnUiThread(() -> {
            try {
                mActivity.requestPermissions(perms, 4103);
            } catch (Throwable t) {
                Log.w(TAG, "requestPermissions failed", t);
            }
        });
    }

    public int getListVersion() {
        return mListVersion.get();
    }

    public boolean isRefreshing() {
        return mRefreshing.get();
    }

    public int getVideoCount() {
        return mVideos.size();
    }

    public long getVideoId(int index) {
        List<VideoRecord> list = mVideos;
        return index >= 0 && index < list.size() ? list.get(index).id : -1L;
    }

    public String getVideoName(int index) {
        List<VideoRecord> list = mVideos;
        return index >= 0 && index < list.size() ? list.get(index).name : "";
    }

    public long getVideoDurationMs(int index) {
        List<VideoRecord> list = mVideos;
        return index >= 0 && index < list.size() ? list.get(index).durationMs : 0L;
    }

    public int getVideoWidth(int index) {
        List<VideoRecord> list = mVideos;
        return index >= 0 && index < list.size() ? list.get(index).width : 0;
    }

    public int getVideoHeight(int index) {
        List<VideoRecord> list = mVideos;
        return index >= 0 && index < list.size() ? list.get(index).height : 0;
    }

    public long getVideoSizeBytes(int index) {
        List<VideoRecord> list = mVideos;
        return index >= 0 && index < list.size() ? list.get(index).sizeBytes : 0L;
    }

    public boolean isImporting() {
        return mImporting.get();
    }

    public int getImportProgress() {
        return mImportProgress.get();
    }

    public int getImportVersion() {
        return mImportVersion.get();
    }

    public String getLastImportedPath() {
        return mLastImportedPath;
    }

    public String getLastError() {
        return mLastError;
    }

    public void refreshAsync() {
        if (mShutdown || !hasPermission()) {
            return;
        }
        if (!mRefreshing.compareAndSet(false, true)) {
            return;
        }
        mListExecutor.execute(() -> {
            List<VideoRecord> found = new ArrayList<>();
            Cursor cursor = null;
            try {
                String[] projection = new String[]{
                        MediaStore.Video.Media._ID,
                        MediaStore.Video.Media.DISPLAY_NAME,
                        MediaStore.Video.Media.DURATION,
                        MediaStore.Video.Media.WIDTH,
                        MediaStore.Video.Media.HEIGHT,
                        MediaStore.Video.Media.SIZE
                };
                cursor = mResolver.query(
                        MediaStore.Video.Media.EXTERNAL_CONTENT_URI,
                        projection,
                        null,
                        null,
                        MediaStore.Video.Media.DATE_MODIFIED + " DESC"
                );
                if (cursor != null) {
                    int idCol = cursor.getColumnIndexOrThrow(MediaStore.Video.Media._ID);
                    int nameCol = cursor.getColumnIndex(MediaStore.Video.Media.DISPLAY_NAME);
                    int durCol = cursor.getColumnIndex(MediaStore.Video.Media.DURATION);
                    int wCol = cursor.getColumnIndex(MediaStore.Video.Media.WIDTH);
                    int hCol = cursor.getColumnIndex(MediaStore.Video.Media.HEIGHT);
                    int sCol = cursor.getColumnIndex(MediaStore.Video.Media.SIZE);
                    while (cursor.moveToNext() && found.size() < MAX_QUERY_VIDEOS) {
                        long id = cursor.getLong(idCol);
                        String name = nameCol >= 0 ? cursor.getString(nameCol) : null;
                        if (name == null || name.trim().isEmpty()) {
                            name = "Video_" + id + ".mp4";
                        }
                        long dur = durCol >= 0 ? Math.max(0L, cursor.getLong(durCol)) : 0L;
                        int w = wCol >= 0 ? Math.max(0, cursor.getInt(wCol)) : 0;
                        int h = hCol >= 0 ? Math.max(0, cursor.getInt(hCol)) : 0;
                        long size = sCol >= 0 ? Math.max(0L, cursor.getLong(sCol)) : 0L;
                        found.add(new VideoRecord(id, name, dur, w, h, size));
                    }
                }
            } catch (Throwable t) {
                Log.w(TAG, "MediaStore video query failed", t);
            } finally {
                if (cursor != null) {
                    try { cursor.close(); } catch (Throwable ignored) {}
                }
                mVideos = Collections.unmodifiableList(found);
                mRefreshing.set(false);
                mListVersion.incrementAndGet();
            }
        });
    }

    public void importVideoAsync(long id, String destFolderPath) {
        if (mShutdown || !hasPermission() || id < 0 || destFolderPath == null || destFolderPath.trim().isEmpty()) {
            return;
        }
        if (!mImporting.compareAndSet(false, true)) {
            return;
        }
        mImportProgress.set(0);
        mLastImportedPath = "";
        mLastError = "";

        VideoRecord matched = null;
        List<VideoRecord> list = mVideos;
        for (int i = 0; i < list.size(); i++) {
            if (list.get(i).id == id) {
                matched = list.get(i);
                break;
            }
        }
        final String rawName = matched != null ? matched.name : ("Video_" + id + ".mp4");
        final long expectedSize = matched != null ? matched.sizeBytes : 0L;
        final String safeName = sanitizeVideoFileName(rawName);

        mImportExecutor.execute(() -> {
            File partFile = null;
            try {
                File destDir = new File(destFolderPath);
                if (!destDir.exists()) {
                    destDir.mkdirs();
                }
                File destFile = new File(destDir, safeName);
                if (destFile.exists() && destFile.length() > 0 && (expectedSize <= 0 || destFile.length() == expectedSize)) {
                    mImportProgress.set(100);
                    mLastImportedPath = destFile.getAbsolutePath();
                    return;
                }

                partFile = new File(destDir, safeName + ".part");
                if (partFile.exists()) {
                    partFile.delete();
                }

                Uri uri = ContentUris.withAppendedId(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, id);
                byte[] buf = new byte[64 * 1024];
                long copied = 0L;
                try (InputStream is = mResolver.openInputStream(uri);
                     FileOutputStream fos = new FileOutputStream(partFile)) {
                    if (is == null) {
                        throw new IllegalStateException("Impossibile aprire il flusso del video");
                    }
                    int read;
                    while ((read = is.read(buf)) > 0) {
                        if (mShutdown) {
                            throw new IllegalStateException("Operazione annullata");
                        }
                        fos.write(buf, 0, read);
                        copied += read;
                        if (expectedSize > 0) {
                            int pct = (int) Math.min(99L, (copied * 100L) / expectedSize);
                            mImportProgress.set(pct);
                        }
                    }
                    fos.getFD().sync();
                }

                if (destFile.exists()) {
                    destFile.delete();
                }
                if (!partFile.renameTo(destFile)) {
                    throw new IllegalStateException("Impossibile salvare " + destFile.getName());
                }
                partFile = null;
                mImportProgress.set(100);
                mLastImportedPath = destFile.getAbsolutePath();
                Log.i(TAG, "Imported video " + safeName + " (" + copied + " bytes)");
            } catch (Throwable t) {
                Log.w(TAG, "Video import failed for " + id, t);
                mLastError = t.getMessage() != null ? t.getMessage() : "Errore importazione video";
            } finally {
                if (partFile != null && partFile.exists()) {
                    partFile.delete();
                }
                mImporting.set(false);
                mImportVersion.incrementAndGet();
            }
        });
    }

    private static String sanitizeVideoFileName(String raw) {
        String name = raw != null ? raw.trim() : "";
        name = name.replace('/', '_').replace('\\', '_').replace(':', '_').replaceAll("[\\x00-\\x1F]", "");
        if (name.isEmpty()) {
            name = "Video_360.mp4";
        }
        String lower = name.toLowerCase(Locale.ROOT);
        if (!(lower.endsWith(".mp4") || lower.endsWith(".mov") || lower.endsWith(".m4v") || lower.endsWith(".webm"))) {
            int dot = name.lastIndexOf('.');
            if (dot > 0) {
                name = name.substring(0, dot);
            }
            name = name + ".mp4";
        }
        return name;
    }

    public void shutdown() {
        mShutdown = true;
        mListExecutor.shutdownNow();
        mImportExecutor.shutdownNow();
    }
}
