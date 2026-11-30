package com.brenpoly.cardboardxr.recording;

import android.app.Activity;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.media.MediaCodec;
import android.media.MediaCodecInfo;
import android.media.MediaFormat;
import android.media.MediaMuxer;
import android.net.Uri;
import android.opengl.EGL14;
import android.opengl.EGLConfig;
import android.opengl.EGLContext;
import android.opengl.EGLDisplay;
import android.opengl.EGLExt;
import android.opengl.EGLSurface;
import android.opengl.GLES20;
import android.os.Build;
import android.os.Environment;
import android.os.Handler;
import android.os.HandlerThread;
import android.provider.MediaStore;
import android.util.Log;
import android.view.Surface;

import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.io.OutputStream;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.FloatBuffer;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

// Native hardware H.264/MP4 video encoder using MediaCodec Surface input + EGL14/GLES20
// on a dedicated worker thread, fed via zero-copy DirectByteBuffer slots and stamped with
// real monotonic eglPresentationTimeANDROID timestamps so videos play at true 1:1 speed.
public final class ScreenRecorderBridge {
    private static final String TAG = "CardboardRecorder";
    private static final String MIME_TYPE = MediaFormat.MIMETYPE_VIDEO_AVC;
    private static final int EGL_RECORDABLE_ANDROID = 0x3142;
    private static final int NUM_SLOTS = 3;

    private static final String VERT_SHADER =
            "attribute vec2 aPosition;\n" +
            "attribute vec2 aTexCoord;\n" +
            "varying vec2 vTexCoord;\n" +
            "uniform float uFlipUvY;\n" +
            "void main() {\n" +
            "    gl_Position = vec4(aPosition, 0.0, 1.0);\n" +
            "    vTexCoord = vec2(aTexCoord.x, mix(aTexCoord.y, 1.0 - aTexCoord.y, uFlipUvY));\n" +
            "}\n";

    private static final String FRAG_SHADER =
            "precision mediump float;\n" +
            "varying vec2 vTexCoord;\n" +
            "uniform sampler2D uTexture;\n" +
            "void main() {\n" +
            "    gl_FragColor = texture2D(uTexture, vTexCoord);\n" +
            "}\n";

    private static final float[] QUAD_POS = { -1f, -1f, 1f, -1f, -1f, 1f, 1f, 1f };
    private static final float[] QUAD_UV = { 0f, 0f, 1f, 0f, 0f, 1f, 1f, 1f };

    private final Context mAppContext;
    private HandlerThread mThread;
    private Handler mHandler;

    private final Object mStateLock = new Object();
    private final Object mFrameLock = new Object();

    private MediaCodec mCodec;
    private Surface mInputSurface;
    private MediaMuxer mMuxer;
    private int mTrackIndex = -1;
    private boolean mMuxerStarted;
    private int mWidth;
    private int mHeight;
    private int mFps = 30;
    private long mFrameIndex;
    private File mTempFile;

    private final ByteBuffer[] mDirectBuffers = new ByteBuffer[NUM_SLOTS];
    private final boolean[] mSlotFlipY = new boolean[NUM_SLOTS];
    private final long[] mSlotPtsUs = new long[NUM_SLOTS];
    private int mUnityWritingSlot = -1;
    private int mLatestReadySlot = -1;
    private int mWorkerReadingSlot = -1;
    private boolean mEncodeScheduled;

    private long mFallbackStartNs;
    private long mPausedAccumNs;
    private long mPauseStartedNs;
    private long mLastSubmittedPtsUs;
    private boolean mHasLastPts;

    private EGLDisplay mEglDisplay = EGL14.EGL_NO_DISPLAY;
    private EGLContext mEglContext = EGL14.EGL_NO_CONTEXT;
    private EGLSurface mEglSurface = EGL14.EGL_NO_SURFACE;
    private int mGlProgram;
    private int mGlTexture;
    private int mPosLoc = -1;
    private int mUvLoc = -1;
    private int mFlipLoc = -1;
    private int mTexLoc = -1;
    private FloatBuffer mPosBuf;
    private FloatBuffer mUvBuf;

    private volatile boolean mRecording;
    private volatile boolean mPaused;
    private volatile String mLastSavedPath = "";
    private volatile String mLastError = "";

    public ScreenRecorderBridge(Activity activity) {
        mAppContext = activity.getApplicationContext();
    }

    public boolean start(int width, int height, int fps, int bitrate) {
        synchronized (mStateLock) {
            if (mRecording) {
                return true;
            }
            mLastError = "";
            mWidth = (width & ~15);
            mHeight = (height & ~15);
            if (mWidth < 320 || mHeight < 240) {
                mWidth = 1280;
                mHeight = 720;
            }
            mFps = Math.max(15, Math.min(60, fps));
            int targetBitrate = Math.max(1_000_000, bitrate);

            try {
                ensureWorker();
                File cacheDir = mAppContext.getCacheDir();
                mTempFile = new File(cacheDir, "rec_" + System.currentTimeMillis() + ".mp4");
                if (mTempFile.exists()) {
                    //noinspection ResultOfMethodCallIgnored
                    mTempFile.delete();
                }

                MediaFormat format = MediaFormat.createVideoFormat(MIME_TYPE, mWidth, mHeight);
                format.setInteger(MediaFormat.KEY_COLOR_FORMAT, MediaCodecInfo.CodecCapabilities.COLOR_FormatSurface);
                format.setInteger(MediaFormat.KEY_BIT_RATE, targetBitrate);
                format.setInteger(MediaFormat.KEY_FRAME_RATE, mFps);
                format.setInteger(MediaFormat.KEY_I_FRAME_INTERVAL, 1);

                mCodec = MediaCodec.createEncoderByType(MIME_TYPE);
                mCodec.configure(format, null, null, MediaCodec.CONFIGURE_FLAG_ENCODE);
                mInputSurface = mCodec.createInputSurface();
                mCodec.start();

                mMuxer = new MediaMuxer(mTempFile.getAbsolutePath(), MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4);
                mTrackIndex = -1;
                mMuxerStarted = false;
                mFrameIndex = 0;
                mPaused = false;
                mFallbackStartNs = System.nanoTime();
                mPausedAccumNs = 0L;
                mPauseStartedNs = 0L;
                mLastSubmittedPtsUs = 0L;
                mHasLastPts = false;

                int needed = mWidth * mHeight * 4;
                for (int i = 0; i < NUM_SLOTS; i++) {
                    if (mDirectBuffers[i] == null || mDirectBuffers[i].capacity() != needed) {
                        mDirectBuffers[i] = ByteBuffer.allocateDirect(needed).order(ByteOrder.nativeOrder());
                    }
                    mSlotPtsUs[i] = 0L;
                    mSlotFlipY[i] = true;
                }

                synchronized (mFrameLock) {
                    mUnityWritingSlot = -1;
                    mLatestReadySlot = -1;
                    mWorkerReadingSlot = -1;
                    mEncodeScheduled = false;
                }

                if (!initEglSyncOnWorker()) {
                    throw new IllegalStateException(mLastError.isEmpty() ? "EGL Surface init failed" : mLastError);
                }

                mRecording = true;
                Log.i(TAG, "Hardware Surface recording started " + mWidth + "x" + mHeight + " @ " + mFps + "fps");
                return true;
            } catch (Throwable t) {
                mLastError = t.getMessage() != null ? t.getMessage() : t.getClass().getSimpleName();
                Log.e(TAG, "Failed to start recording: " + mLastError, t);
                releaseAllSync();
                mRecording = false;
                return false;
            }
        }
    }

    public ByteBuffer getDirectBuffer(int slot) {
        if (slot < 0 || slot >= NUM_SLOTS) {
            return null;
        }
        return mDirectBuffers[slot];
    }

    public int acquireWriteSlot() {
        if (!mRecording || mPaused) {
            return -1;
        }
        synchronized (mFrameLock) {
            for (int i = 0; i < NUM_SLOTS; i++) {
                if (i != mWorkerReadingSlot && i != mLatestReadySlot) {
                    mUnityWritingSlot = i;
                    return i;
                }
            }
            return -1;
        }
    }

    public void submitDirectSlot(int slot, boolean flipY, long ptsUs) {
        if (!mRecording || mPaused || slot < 0 || slot >= NUM_SLOTS) {
            synchronized (mFrameLock) {
                if (mUnityWritingSlot == slot) {
                    mUnityWritingSlot = -1;
                }
            }
            return;
        }
        boolean schedule = false;
        synchronized (mFrameLock) {
            if (mUnityWritingSlot == slot) {
                mUnityWritingSlot = -1;
            }
            mSlotFlipY[slot] = flipY;
            mSlotPtsUs[slot] = Math.max(0L, ptsUs);
            mLatestReadySlot = slot;
            if (!mEncodeScheduled) {
                mEncodeScheduled = true;
                schedule = true;
            }
        }
        if (schedule) {
            Handler h = mHandler;
            if (h != null) {
                h.post(this::processPendingFrames);
            }
        }
    }

    public void setPaused(boolean paused) {
        if (mPaused == paused) {
            return;
        }
        mPaused = paused;
        long now = System.nanoTime();
        if (paused) {
            mPauseStartedNs = now;
            synchronized (mFrameLock) {
                mLatestReadySlot = -1;
            }
        } else if (mPauseStartedNs > 0L) {
            mPausedAccumNs += Math.max(0L, now - mPauseStartedNs);
            mPauseStartedNs = 0L;
        }
    }

    public void submitRgbaFrame(byte[] rgba, boolean flipY) {
        if (!mRecording || mPaused || rgba == null) {
            return;
        }
        int expected = mWidth * mHeight * 4;
        if (rgba.length < expected) {
            return;
        }
        int slot = acquireWriteSlot();
        if (slot < 0) {
            return;
        }
        ByteBuffer dst = mDirectBuffers[slot];
        if (dst == null) {
            return;
        }
        dst.clear();
        dst.put(rgba, 0, expected);
        dst.flip();
        long elapsedNs = Math.max(0L, System.nanoTime() - mFallbackStartNs - mPausedAccumNs);
        submitDirectSlot(slot, flipY, elapsedNs / 1000L);
    }

    public void stop() {
        synchronized (mStateLock) {
            if (!mRecording) {
                return;
            }
            mRecording = false;
            mPaused = false;
        }
        synchronized (mFrameLock) {
            mLatestReadySlot = -1;
            mUnityWritingSlot = -1;
        }

        final Object doneLock = new Object();
        final boolean[] finished = new boolean[1];
        Handler h = mHandler;
        if (h != null && mThread != null && mThread.isAlive()) {
            h.post(() -> {
                finalizeEncodingOnWorker();
                synchronized (doneLock) {
                    finished[0] = true;
                    doneLock.notifyAll();
                }
            });
            synchronized (doneLock) {
                long deadline = System.currentTimeMillis() + 4000L;
                while (!finished[0]) {
                    long waitMs = deadline - System.currentTimeMillis();
                    if (waitMs <= 0L) {
                        break;
                    }
                    try {
                        doneLock.wait(waitMs);
                    } catch (InterruptedException ignored) {
                        break;
                    }
                }
            }
        } else {
            finalizeEncodingOnWorker();
        }
    }

    public boolean isRecording() {
        return mRecording;
    }

    public boolean isPaused() {
        return mPaused;
    }

    public String getLastSavedPath() {
        return mLastSavedPath;
    }

    public String getLastError() {
        return mLastError;
    }

    public void dispose() {
        stop();
        synchronized (mStateLock) {
            releaseAllSync();
            if (mThread != null) {
                mThread.quitSafely();
                mThread = null;
                mHandler = null;
            }
        }
    }

    private void ensureWorker() {
        if (mThread == null || !mThread.isAlive()) {
            mThread = new HandlerThread("CardboardScreenRecorder");
            mThread.start();
            mHandler = new Handler(mThread.getLooper());
        }
    }

    private boolean initEglSyncOnWorker() {
        final Object initLock = new Object();
        final boolean[] done = new boolean[1];
        final boolean[] ok = new boolean[1];
        mHandler.post(() -> {
            ok[0] = initEglInternal();
            synchronized (initLock) {
                done[0] = true;
                initLock.notifyAll();
            }
        });
        synchronized (initLock) {
            long deadline = System.currentTimeMillis() + 3000L;
            while (!done[0]) {
                long waitMs = deadline - System.currentTimeMillis();
                if (waitMs <= 0L) {
                    mLastError = "EGL init timeout";
                    return false;
                }
                try {
                    initLock.wait(waitMs);
                } catch (InterruptedException e) {
                    return false;
                }
            }
        }
        return ok[0];
    }

    private boolean initEglInternal() {
        try {
            mEglDisplay = EGL14.eglGetDisplay(EGL14.EGL_DEFAULT_DISPLAY);
            if (mEglDisplay == EGL14.EGL_NO_DISPLAY) {
                mLastError = "eglGetDisplay failed";
                return false;
            }
            int[] version = new int[2];
            if (!EGL14.eglInitialize(mEglDisplay, version, 0, version, 1)) {
                mLastError = "eglInitialize failed";
                return false;
            }
            int[] attribList = {
                    EGL14.EGL_RED_SIZE, 8,
                    EGL14.EGL_GREEN_SIZE, 8,
                    EGL14.EGL_BLUE_SIZE, 8,
                    EGL14.EGL_ALPHA_SIZE, 8,
                    EGL14.EGL_RENDERABLE_TYPE, EGL14.EGL_OPENGL_ES2_BIT,
                    EGL_RECORDABLE_ANDROID, 1,
                    EGL14.EGL_NONE
            };
            EGLConfig[] configs = new EGLConfig[1];
            int[] numConfigs = new int[1];
            if (!EGL14.eglChooseConfig(mEglDisplay, attribList, 0, configs, 0, configs.length, numConfigs, 0)
                    || numConfigs[0] <= 0) {
                mLastError = "eglChooseConfig failed";
                return false;
            }
            int[] ctxAttribs = { EGL14.EGL_CONTEXT_CLIENT_VERSION, 2, EGL14.EGL_NONE };
            mEglContext = EGL14.eglCreateContext(mEglDisplay, configs[0], EGL14.EGL_NO_CONTEXT, ctxAttribs, 0);
            if (mEglContext == null || mEglContext == EGL14.EGL_NO_CONTEXT) {
                mLastError = "eglCreateContext failed";
                return false;
            }
            int[] surfAttribs = { EGL14.EGL_NONE };
            mEglSurface = EGL14.eglCreateWindowSurface(mEglDisplay, configs[0], mInputSurface, surfAttribs, 0);
            if (mEglSurface == null || mEglSurface == EGL14.EGL_NO_SURFACE) {
                mLastError = "eglCreateWindowSurface failed";
                return false;
            }
            if (!EGL14.eglMakeCurrent(mEglDisplay, mEglSurface, mEglSurface, mEglContext)) {
                mLastError = "eglMakeCurrent failed";
                return false;
            }

            mGlProgram = createProgram(VERT_SHADER, FRAG_SHADER);
            if (mGlProgram == 0) {
                mLastError = "GLES shader compile failed";
                return false;
            }
            mPosLoc = GLES20.glGetAttribLocation(mGlProgram, "aPosition");
            mUvLoc = GLES20.glGetAttribLocation(mGlProgram, "aTexCoord");
            mFlipLoc = GLES20.glGetUniformLocation(mGlProgram, "uFlipUvY");
            mTexLoc = GLES20.glGetUniformLocation(mGlProgram, "uTexture");

            mPosBuf = ByteBuffer.allocateDirect(QUAD_POS.length * 4).order(ByteOrder.nativeOrder()).asFloatBuffer();
            mPosBuf.put(QUAD_POS).position(0);
            mUvBuf = ByteBuffer.allocateDirect(QUAD_UV.length * 4).order(ByteOrder.nativeOrder()).asFloatBuffer();
            mUvBuf.put(QUAD_UV).position(0);

            int[] textures = new int[1];
            GLES20.glGenTextures(1, textures, 0);
            mGlTexture = textures[0];
            GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, mGlTexture);
            GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MIN_FILTER, GLES20.GL_LINEAR);
            GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MAG_FILTER, GLES20.GL_LINEAR);
            GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_S, GLES20.GL_CLAMP_TO_EDGE);
            GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_T, GLES20.GL_CLAMP_TO_EDGE);
            GLES20.glPixelStorei(GLES20.GL_UNPACK_ALIGNMENT, 4);
            GLES20.glTexImage2D(GLES20.GL_TEXTURE_2D, 0, GLES20.GL_RGBA, mWidth, mHeight, 0,
                    GLES20.GL_RGBA, GLES20.GL_UNSIGNED_BYTE, null);
            return true;
        } catch (Throwable t) {
            mLastError = t.getMessage() != null ? t.getMessage() : "EGL init error";
            return false;
        }
    }

    private void processPendingFrames() {
        while (true) {
            int slot;
            boolean flipY;
            long ptsUs;
            synchronized (mFrameLock) {
                slot = mLatestReadySlot;
                if (slot < 0 || !mRecording || mPaused) {
                    mWorkerReadingSlot = -1;
                    mEncodeScheduled = false;
                    return;
                }
                mLatestReadySlot = -1;
                mWorkerReadingSlot = slot;
                flipY = mSlotFlipY[slot];
                ptsUs = mSlotPtsUs[slot];
            }

            encodeSlotOnGl(mDirectBuffers[slot], flipY, ptsUs);

            synchronized (mFrameLock) {
                mWorkerReadingSlot = -1;
            }
        }
    }

    private void encodeSlotOnGl(ByteBuffer rgbaBuf, boolean flipY, long ptsUs) {
        synchronized (mStateLock) {
            if (!mRecording || mCodec == null || rgbaBuf == null
                    || mEglDisplay == EGL14.EGL_NO_DISPLAY || mEglSurface == EGL14.EGL_NO_SURFACE) {
                return;
            }
            try {
                if (mHasLastPts && ptsUs <= mLastSubmittedPtsUs) {
                    ptsUs = mLastSubmittedPtsUs + 1000L;
                }
                mLastSubmittedPtsUs = ptsUs;
                mHasLastPts = true;

                rgbaBuf.position(0);
                GLES20.glViewport(0, 0, mWidth, mHeight);
                GLES20.glUseProgram(mGlProgram);
                GLES20.glActiveTexture(GLES20.GL_TEXTURE0);
                GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, mGlTexture);
                GLES20.glTexSubImage2D(GLES20.GL_TEXTURE_2D, 0, 0, 0, mWidth, mHeight,
                        GLES20.GL_RGBA, GLES20.GL_UNSIGNED_BYTE, rgbaBuf);

                GLES20.glUniform1i(mTexLoc, 0);
                // Unity's AsyncGPUReadback places bottom row first, matching GL texture t=0 natively when flipY=true.
                GLES20.glUniform1f(mFlipLoc, flipY ? 0.0f : 1.0f);

                mPosBuf.position(0);
                GLES20.glEnableVertexAttribArray(mPosLoc);
                GLES20.glVertexAttribPointer(mPosLoc, 2, GLES20.GL_FLOAT, false, 0, mPosBuf);

                mUvBuf.position(0);
                GLES20.glEnableVertexAttribArray(mUvLoc);
                GLES20.glVertexAttribPointer(mUvLoc, 2, GLES20.GL_FLOAT, false, 0, mUvBuf);

                GLES20.glDrawArrays(GLES20.GL_TRIANGLE_STRIP, 0, 4);
                EGLExt.eglPresentationTimeANDROID(mEglDisplay, mEglSurface, ptsUs * 1000L);
                EGL14.eglSwapBuffers(mEglDisplay, mEglSurface);

                mFrameIndex++;
                drainEncoder(false);
            } catch (Throwable t) {
                mLastError = t.getMessage() != null ? t.getMessage() : "GL encode error";
                Log.w(TAG, "Frame encode skipped: " + mLastError);
            }
        }
    }

    private void finalizeEncodingOnWorker() {
        synchronized (mStateLock) {
            try {
                if (mCodec != null) {
                    mCodec.signalEndOfInputStream();
                    drainEncoder(true);
                }
            } catch (Throwable t) {
                mLastError = t.getMessage() != null ? t.getMessage() : "finalize error";
                Log.w(TAG, "Finalize drain warning: " + mLastError);
            }
            File savedTemp = mTempFile;
            boolean hadVideo = mMuxerStarted && mFrameIndex > 0;
            releaseAllSync();
            if (hadVideo && savedTemp != null && savedTemp.exists() && savedTemp.length() > 0) {
                mLastSavedPath = publishVideoToGallery(savedTemp);
                Log.i(TAG, "Saved screen recording (" + mFrameIndex + " frames): " + mLastSavedPath);
            }
            if (savedTemp != null && savedTemp.exists()) {
                //noinspection ResultOfMethodCallIgnored
                savedTemp.delete();
            }
            mTempFile = null;
        }
    }

    private void drainEncoder(boolean endOfStream) {
        MediaCodec.BufferInfo info = new MediaCodec.BufferInfo();
        int timeoutUs = endOfStream ? 10_000 : 0;
        int emptyTries = 0;
        while (true) {
            int outIndex = mCodec.dequeueOutputBuffer(info, timeoutUs);
            if (outIndex == MediaCodec.INFO_TRY_AGAIN_LATER) {
                if (!endOfStream || ++emptyTries >= 120) {
                    break;
                }
                continue;
            }
            emptyTries = 0;
            if (outIndex == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) {
                if (!mMuxerStarted && mMuxer != null) {
                    MediaFormat newFormat = mCodec.getOutputFormat();
                    mTrackIndex = mMuxer.addTrack(newFormat);
                    mMuxer.start();
                    mMuxerStarted = true;
                }
            } else if (outIndex >= 0) {
                ByteBuffer encoded = mCodec.getOutputBuffer(outIndex);
                if (encoded != null && (info.flags & MediaCodec.BUFFER_FLAG_CODEC_CONFIG) == 0
                        && info.size > 0 && mMuxerStarted && mTrackIndex >= 0 && mMuxer != null) {
                    encoded.position(info.offset);
                    encoded.limit(info.offset + info.size);
                    mMuxer.writeSampleData(mTrackIndex, encoded, info);
                }
                mCodec.releaseOutputBuffer(outIndex, false);
                if ((info.flags & MediaCodec.BUFFER_FLAG_END_OF_STREAM) != 0) {
                    break;
                }
            }
        }
    }

    private void releaseEglOnCurrentThread() {
        if (mEglDisplay != EGL14.EGL_NO_DISPLAY) {
            if (mGlTexture != 0) {
                int[] t = { mGlTexture };
                GLES20.glDeleteTextures(1, t, 0);
                mGlTexture = 0;
            }
            if (mGlProgram != 0) {
                GLES20.glDeleteProgram(mGlProgram);
                mGlProgram = 0;
            }
            EGL14.eglMakeCurrent(mEglDisplay, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_SURFACE, EGL14.EGL_NO_CONTEXT);
            if (mEglSurface != EGL14.EGL_NO_SURFACE) {
                EGL14.eglDestroySurface(mEglDisplay, mEglSurface);
                mEglSurface = EGL14.EGL_NO_SURFACE;
            }
            if (mEglContext != EGL14.EGL_NO_CONTEXT) {
                EGL14.eglDestroyContext(mEglDisplay, mEglContext);
                mEglContext = EGL14.EGL_NO_CONTEXT;
            }
            EGL14.eglReleaseThread();
            EGL14.eglTerminate(mEglDisplay);
            mEglDisplay = EGL14.EGL_NO_DISPLAY;
        }
    }

    private void releaseAllSync() {
        releaseEglOnCurrentThread();
        if (mInputSurface != null) {
            try {
                mInputSurface.release();
            } catch (Throwable ignored) {}
            mInputSurface = null;
        }
        if (mCodec != null) {
            try {
                mCodec.stop();
            } catch (Throwable ignored) {}
            try {
                mCodec.release();
            } catch (Throwable ignored) {}
            mCodec = null;
        }
        if (mMuxer != null) {
            if (mMuxerStarted) {
                try {
                    mMuxer.stop();
                } catch (Throwable ignored) {}
            }
            try {
                mMuxer.release();
            } catch (Throwable ignored) {}
            mMuxer = null;
        }
        mMuxerStarted = false;
        mTrackIndex = -1;
    }

    private static int createProgram(String vertexSrc, String fragmentSrc) {
        int vs = loadShader(GLES20.GL_VERTEX_SHADER, vertexSrc);
        if (vs == 0) return 0;
        int fs = loadShader(GLES20.GL_FRAGMENT_SHADER, fragmentSrc);
        if (fs == 0) {
            GLES20.glDeleteShader(vs);
            return 0;
        }
        int prog = GLES20.glCreateProgram();
        GLES20.glAttachShader(prog, vs);
        GLES20.glAttachShader(prog, fs);
        GLES20.glLinkProgram(prog);
        int[] linked = new int[1];
        GLES20.glGetProgramiv(prog, GLES20.GL_LINK_STATUS, linked, 0);
        GLES20.glDeleteShader(vs);
        GLES20.glDeleteShader(fs);
        if (linked[0] != GLES20.GL_TRUE) {
            GLES20.glDeleteProgram(prog);
            return 0;
        }
        return prog;
    }

    private static int loadShader(int type, String src) {
        int shader = GLES20.glCreateShader(type);
        GLES20.glShaderSource(shader, src);
        GLES20.glCompileShader(shader);
        int[] compiled = new int[1];
        GLES20.glGetShaderiv(shader, GLES20.GL_COMPILE_STATUS, compiled, 0);
        if (compiled[0] == 0) {
            GLES20.glDeleteShader(shader);
            return 0;
        }
        return shader;
    }

    private String publishVideoToGallery(File mp4File) {
        String stamp = new SimpleDateFormat("yyyyMMdd_HHmmss", Locale.US).format(new Date());
        String displayName = "CardboardXR_" + stamp + ".mp4";

        ContentResolver resolver = mAppContext.getContentResolver();
        ContentValues values = new ContentValues();
        values.put(MediaStore.Video.Media.DISPLAY_NAME, displayName);
        values.put(MediaStore.Video.Media.MIME_TYPE, "video/mp4");
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            values.put(MediaStore.Video.Media.RELATIVE_PATH, Environment.DIRECTORY_MOVIES + "/CardboardXR");
            values.put(MediaStore.Video.Media.IS_PENDING, 1);
        }

        Uri itemUri = resolver.insert(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, values);
        if (itemUri != null) {
            try (FileInputStream in = new FileInputStream(mp4File);
                 OutputStream out = resolver.openOutputStream(itemUri)) {
                if (out != null) {
                    byte[] copyBuf = new byte[65536];
                    int read;
                    while ((read = in.read(copyBuf)) > 0) {
                        out.write(copyBuf, 0, read);
                    }
                    out.flush();
                }
                if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
                    ContentValues done = new ContentValues();
                    done.put(MediaStore.Video.Media.IS_PENDING, 0);
                    resolver.update(itemUri, done, null, null);
                }
                return "Movies/CardboardXR/" + displayName;
            } catch (IOException e) {
                Log.w(TAG, "MediaStore copy failed: " + e.getMessage());
            }
        }

        File extDir = mAppContext.getExternalFilesDir(Environment.DIRECTORY_MOVIES);
        if (extDir != null) {
            if (!extDir.exists()) {
                //noinspection ResultOfMethodCallIgnored
                extDir.mkdirs();
            }
            File dest = new File(extDir, displayName);
            try (FileInputStream in = new FileInputStream(mp4File);
                 OutputStream out = new java.io.FileOutputStream(dest)) {
                byte[] copyBuf = new byte[65536];
                int read;
                while ((read = in.read(copyBuf)) > 0) {
                    out.write(copyBuf, 0, read);
                }
                return dest.getAbsolutePath();
            } catch (IOException e) {
                Log.w(TAG, "Fallback movie write failed: " + e.getMessage());
            }
        }
        return mp4File.getAbsolutePath();
    }
}
