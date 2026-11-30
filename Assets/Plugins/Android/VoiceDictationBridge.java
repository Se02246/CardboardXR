package com.brenpoly.cardboardxr.system;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.speech.RecognitionListener;
import android.speech.RecognizerIntent;
import android.speech.SpeechRecognizer;
import android.util.Log;

import java.util.ArrayList;
import java.util.Locale;

// Headless continuous Android SpeechRecognizer bridge for VR keyboards:
// maintains synchronous listening state to prevent Unity frame-0 races,
// streams live partial + unstable text words, and auto-restarts across pauses
// until the user explicitly stops dictation or submits.
public final class VoiceDictationBridge {
    private static final String TAG = "CardboardXRVoice";
    private static final int REQ_AUDIO_PERM = 9241;
    private static final String EXTRA_UNSTABLE_TEXT = "android.speech.extra.UNSTABLE_TEXT";

    private final Activity mActivity;
    private final Handler mMainHandler = new Handler(Looper.getMainLooper());
    private SpeechRecognizer mRecognizer;
    private Runnable mRestartRunnable;

    private volatile int mSessionId;
    private volatile boolean mUserWantsListening;
    private volatile boolean mListening;
    private volatile float mVoiceLevel01;
    private volatile String mLanguageTag = "";
    private volatile String mPendingPartial = "";
    private volatile String mPendingFinal = "";
    private volatile String mStatus = "";
    private boolean mHasNewPartial;
    private boolean mHasNewFinal;

    public VoiceDictationBridge(Activity activity) {
        mActivity = activity;
    }

    public void startListening(final String languageTag) {
        if (mActivity == null) {
            return;
        }
        final int sessionId;
        synchronized (this) {
            sessionId = ++mSessionId;
            mLanguageTag = languageTag != null ? languageTag : "";
            mUserWantsListening = true;
            mListening = true;
            mVoiceLevel01 = 0.25f;
            mPendingPartial = "";
            mPendingFinal = "";
            mHasNewPartial = false;
            mHasNewFinal = false;
            mStatus = "In ascolto...";
        }

        mMainHandler.post(() -> startSessionOnMainThread(sessionId));
    }

    public void stopListening() {
        synchronized (this) {
            mSessionId++;
            mUserWantsListening = false;
            mListening = false;
            mVoiceLevel01 = 0f;
            mStatus = "";
            mPendingPartial = "";
            mPendingFinal = "";
            mHasNewPartial = false;
            mHasNewFinal = false;
        }
        if (mActivity == null) {
            return;
        }
        mMainHandler.post(() -> {
            cancelPendingRestartLocked();
            cancelAndDestroyRecognizerLocked();
        });
    }

    public boolean isListening() {
        return mListening;
    }

    public float getVoiceLevel() {
        return mListening ? mVoiceLevel01 : 0f;
    }

    public synchronized String pollPartialText() {
        if (!mHasNewPartial) {
            return null;
        }
        mHasNewPartial = false;
        return mPendingPartial;
    }

    public synchronized String pollFinalText() {
        if (!mHasNewFinal) {
            return null;
        }
        mHasNewFinal = false;
        String out = mPendingFinal;
        mPendingFinal = "";
        return out;
    }

    public String pollStatus() {
        String s = mStatus;
        return s != null ? s : "";
    }

    public void dispose() {
        stopListening();
    }

    private void startSessionOnMainThread(int sessionId) {
        if (mActivity == null || sessionId != mSessionId || !mUserWantsListening) {
            return;
        }
        try {
            cancelPendingRestartLocked();
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M
                    && mActivity.checkSelfPermission(Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                synchronized (this) {
                    if (sessionId == mSessionId) {
                        mUserWantsListening = false;
                        mListening = false;
                        mVoiceLevel01 = 0f;
                        mStatus = "Concedi il permesso microfono e riprova";
                    }
                }
                mActivity.requestPermissions(new String[] { Manifest.permission.RECORD_AUDIO }, REQ_AUDIO_PERM);
                return;
            }
            if (!SpeechRecognizer.isRecognitionAvailable(mActivity)) {
                synchronized (this) {
                    if (sessionId == mSessionId) {
                        mUserWantsListening = false;
                        mListening = false;
                        mVoiceLevel01 = 0f;
                        mStatus = "Dettazione vocale non disponibile";
                    }
                }
                return;
            }

            cancelAndDestroyRecognizerLocked();
            mRecognizer = SpeechRecognizer.createSpeechRecognizer(mActivity);
            mRecognizer.setRecognitionListener(new Listener(sessionId));

            Intent intent = new Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH);
            intent.putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM);
            String lang = (mLanguageTag != null && !mLanguageTag.isEmpty())
                    ? mLanguageTag
                    : Locale.getDefault().toLanguageTag();
            intent.putExtra(RecognizerIntent.EXTRA_LANGUAGE, lang);
            intent.putExtra(RecognizerIntent.EXTRA_LANGUAGE_PREFERENCE, lang);
            intent.putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true);
            intent.putExtra(RecognizerIntent.EXTRA_MAX_RESULTS, 1);
            intent.putExtra(RecognizerIntent.EXTRA_SPEECH_INPUT_COMPLETE_SILENCE_LENGTH_MILLIS, 3500L);
            intent.putExtra(RecognizerIntent.EXTRA_SPEECH_INPUT_POSSIBLY_COMPLETE_SILENCE_LENGTH_MILLIS, 2500L);

            mListening = true;
            mVoiceLevel01 = 0.25f;
            mStatus = "In ascolto...";
            mRecognizer.startListening(intent);
        } catch (Throwable t) {
            Log.w(TAG, "Failed to start voice dictation", t);
            synchronized (this) {
                if (sessionId == mSessionId) {
                    mUserWantsListening = false;
                    mListening = false;
                    mVoiceLevel01 = 0f;
                    mStatus = "Errore avvio dettazione";
                }
            }
        }
    }

    private void scheduleRestartLocked(final int sessionId, long delayMs) {
        if (sessionId != mSessionId || !mUserWantsListening) {
            return;
        }
        cancelPendingRestartLocked();
        mRestartRunnable = () -> {
            mRestartRunnable = null;
            if (sessionId == mSessionId && mUserWantsListening) {
                startSessionOnMainThread(sessionId);
            }
        };
        mMainHandler.postDelayed(mRestartRunnable, delayMs);
    }

    private void cancelPendingRestartLocked() {
        if (mRestartRunnable != null) {
            mMainHandler.removeCallbacks(mRestartRunnable);
            mRestartRunnable = null;
        }
    }

    private void cancelAndDestroyRecognizerLocked() {
        if (mRecognizer != null) {
            try {
                mRecognizer.cancel();
            } catch (Throwable ignored) {
            }
            try {
                mRecognizer.destroy();
            } catch (Throwable ignored) {
            }
            mRecognizer = null;
        }
    }

    private static String extractLivePartialText(Bundle partialResults) {
        if (partialResults == null) {
            return "";
        }
        ArrayList<String> list = partialResults.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION);
        String stable = (list != null && !list.isEmpty() && list.get(0) != null)
                ? list.get(0).trim()
                : "";
        ArrayList<String> unstableList = partialResults.getStringArrayList(EXTRA_UNSTABLE_TEXT);
        String unstable = (unstableList != null && !unstableList.isEmpty() && unstableList.get(0) != null)
                ? unstableList.get(0).trim()
                : "";

        if (stable.isEmpty()) {
            return unstable;
        }
        if (unstable.isEmpty() || stable.endsWith(unstable) || stable.equals(unstable)) {
            return stable;
        }
        return stable + " " + unstable;
    }

    private final class Listener implements RecognitionListener {
        private final int mListenerSessionId;

        Listener(int sessionId) {
            mListenerSessionId = sessionId;
        }

        private boolean isActiveSession() {
            return mListenerSessionId == mSessionId && mUserWantsListening;
        }

        @Override public void onReadyForSpeech(Bundle params) {
            if (!isActiveSession()) return;
            mStatus = "In ascolto...";
        }

        @Override public void onBeginningOfSpeech() {
            if (!isActiveSession()) return;
            mStatus = "Parla ora...";
        }

        @Override public void onRmsChanged(float rmsdB) {
            if (!isActiveSession()) return;
            float norm = (rmsdB + 2.0f) / 10.0f;
            if (norm < 0f) norm = 0f;
            if (norm > 1f) norm = 1f;
            mVoiceLevel01 = norm;
        }

        @Override public void onBufferReceived(byte[] buffer) {}

        @Override public void onEndOfSpeech() {
            if (!isActiveSession()) return;
            mVoiceLevel01 = 0.2f;
        }

        @Override public void onError(int error) {
            if (!isActiveSession()) return;
            switch (error) {
                case SpeechRecognizer.ERROR_INSUFFICIENT_PERMISSIONS:
                    synchronized (VoiceDictationBridge.this) {
                        if (!isActiveSession()) return;
                        mUserWantsListening = false;
                        mListening = false;
                        mVoiceLevel01 = 0f;
                        mStatus = "Concedi il permesso microfono";
                    }
                    break;
                case SpeechRecognizer.ERROR_AUDIO:
                    synchronized (VoiceDictationBridge.this) {
                        if (!isActiveSession()) return;
                        mUserWantsListening = false;
                        mListening = false;
                        mVoiceLevel01 = 0f;
                        mStatus = "Microfono occupato o non disponibile";
                    }
                    break;
                case SpeechRecognizer.ERROR_NETWORK:
                case SpeechRecognizer.ERROR_NETWORK_TIMEOUT:
                    synchronized (VoiceDictationBridge.this) {
                        if (!isActiveSession()) return;
                        mUserWantsListening = false;
                        mListening = false;
                        mVoiceLevel01 = 0f;
                        mStatus = "Rete assente per riconoscimento vocale";
                    }
                    break;
                case SpeechRecognizer.ERROR_RECOGNIZER_BUSY:
                    mVoiceLevel01 = 0.18f;
                    mStatus = "In ascolto...";
                    scheduleRestartLocked(mListenerSessionId, 250L);
                    break;
                case SpeechRecognizer.ERROR_NO_MATCH:
                case SpeechRecognizer.ERROR_SPEECH_TIMEOUT:
                case SpeechRecognizer.ERROR_CLIENT:
                default:
                    mVoiceLevel01 = 0.18f;
                    mStatus = "In ascolto...";
                    scheduleRestartLocked(mListenerSessionId, 120L);
                    break;
            }
        }

        @Override public void onResults(Bundle results) {
            if (!isActiveSession()) return;
            ArrayList<String> list = results != null
                    ? results.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION)
                    : null;
            String spoken = (list != null && !list.isEmpty() && list.get(0) != null)
                    ? list.get(0).trim()
                    : "";
            synchronized (VoiceDictationBridge.this) {
                if (!isActiveSession()) return;
                mPendingPartial = "";
                mHasNewPartial = false;
                if (!spoken.isEmpty()) {
                    mPendingFinal = mPendingFinal.isEmpty() ? spoken : (mPendingFinal + " " + spoken);
                    mHasNewFinal = true;
                }
            }
            mListening = true;
            mVoiceLevel01 = 0.2f;
            mStatus = "In ascolto...";
            scheduleRestartLocked(mListenerSessionId, 80L);
        }

        @Override public void onPartialResults(Bundle partialResults) {
            if (!isActiveSession()) return;
            String partial = extractLivePartialText(partialResults);
            if (partial.isEmpty()) {
                return;
            }
            synchronized (VoiceDictationBridge.this) {
                if (!isActiveSession()) return;
                mPendingPartial = partial;
                mHasNewPartial = true;
            }
        }

        @Override public void onEvent(int eventType, Bundle params) {}
    }
}
