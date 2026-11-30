package com.brenpoly.cardboardxr.wear

import android.Manifest
import android.app.Activity
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.WindowManager
import kotlin.math.abs

/**
 * Pixel Watch companion activity for CardboardXR.
 *
 * Minimalist layout:
 *  - Pause/Resume button at the top
 *  - Large central button ("Tocca per interagire") that clicks on tap and drags smoothly while held
 *  - Always uses Single Pinch on the wrist IMU + rotating crown scrolling
 */
class MainActivity : Activity() {
    companion object {
        private const val TICK_MS = 120L
    }

    private val handler = Handler(Looper.getMainLooper())
    private lateinit var dashboard: WatchDashboardView
    private var lastObservedPinchMs = 0L
    private var rotaryAccumulator = 0f

    private val vibrator: Vibrator by lazy {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S)
            getSystemService(VibratorManager::class.java).defaultVibrator
        else
            @Suppress("DEPRECATION") getSystemService(Vibrator::class.java)
    }

    private val tick = object : Runnable {
        override fun run() {
            refresh()
            handler.postDelayed(this, TICK_MS)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        Session.singlePinchMode = true

        dashboard = WatchDashboardView(
            context = this,
            onCenterDown = {
                if (!Session.running) {
                    PinchService.start(this)
                    updateKeepScreenOn(true)
                    dashboard.triggerPulse()
                    vibrator.vibrate(VibrationEffect.createPredefined(VibrationEffect.EFFECT_TICK))
                } else {
                    Session.setVirtualHold(true)
                    vibrator.vibrate(VibrationEffect.createPredefined(VibrationEffect.EFFECT_TICK))
                    dashboard.triggerPulse()
                }
                refresh()
            },
            onCenterUp = {
                if (Session.virtualHeld) {
                    Session.setVirtualHold(false)
                }
                refresh()
            },
            onPauseClick = {
                if (Session.virtualHeld) {
                    Session.setVirtualHold(false)
                }
                Session.blankPinchesFor(450L)
                vibrator.vibrate(VibrationEffect.createPredefined(VibrationEffect.EFFECT_TICK))
                if (Session.running) {
                    PinchService.stop(this)
                    updateKeepScreenOn(false)
                } else {
                    PinchService.start(this)
                    updateKeepScreenOn(true)
                }
                refresh()
            }
        )
        setContentView(dashboard)

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        }

        if (!Session.running) {
            PinchService.start(this)
        }
        updateKeepScreenOn(true)
    }

    override fun onResume() {
        super.onResume()
        dashboard.requestFocus()
        updateKeepScreenOn(Session.running)
        handler.post(tick)
    }

    override fun dispatchGenericMotionEvent(event: MotionEvent): Boolean {
        if (Session.running &&
            event.action == MotionEvent.ACTION_SCROLL &&
            event.isFromSource(InputDevice.SOURCE_ROTARY_ENCODER)) {
            val delta = -event.getAxisValue(MotionEvent.AXIS_SCROLL)
            rotaryAccumulator += delta * 100f
            dashboard.rotaryAngleOffset = (dashboard.rotaryAngleOffset + delta * 18f) % 360f
            dashboard.invalidate()
            if (abs(rotaryAccumulator) >= 12f) {
                val steps = rotaryAccumulator.toInt()
                rotaryAccumulator -= steps
                Session.link?.sendRotary(steps)
            }
            return true
        }
        return super.dispatchGenericMotionEvent(event)
    }

    override fun onPause() {
        if (Session.virtualHeld) {
            Session.setVirtualHold(false)
        }
        handler.removeCallbacks(tick)
        super.onPause()
    }

    override fun onKeyDown(keyCode: Int, event: KeyEvent?): Boolean {
        if (Session.running && (keyCode == KeyEvent.KEYCODE_STEM_1 ||
                keyCode == KeyEvent.KEYCODE_STEM_2 ||
                keyCode == KeyEvent.KEYCODE_ENTER ||
                keyCode == KeyEvent.KEYCODE_DPAD_CENTER)) {
            if (Session.sendPinch()) {
                Session.blankPinchesFor(420L)
                lastObservedPinchMs = Session.lastPinchRealtimeMs
                vibrator.vibrate(VibrationEffect.createPredefined(VibrationEffect.EFFECT_TICK))
                dashboard.triggerPulse()
            }
            return true
        }
        return super.onKeyDown(keyCode, event)
    }

    private fun updateKeepScreenOn(keepOn: Boolean) {
        if (keepOn) {
            window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        } else {
            window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        }
    }

    private fun refresh() {
        val running = Session.running
        updateKeepScreenOn(running)
        if (Session.lastPinchRealtimeMs != lastObservedPinchMs && Session.lastPinchRealtimeMs > 0L) {
            lastObservedPinchMs = Session.lastPinchRealtimeMs
            dashboard.triggerPulse()
        }
        dashboard.isRunning = running
        dashboard.isHolding = Session.virtualHeld
        dashboard.isGrabbing = Session.grabbing
        dashboard.invalidate()
    }
}
