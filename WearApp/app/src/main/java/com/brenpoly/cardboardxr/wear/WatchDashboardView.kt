package com.brenpoly.cardboardxr.wear

import android.animation.ValueAnimator
import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.Shader
import android.graphics.Typeface
import android.view.MotionEvent
import android.view.View
import android.view.animation.DecelerateInterpolator
import kotlin.math.min

/**
 * Clean minimal Wear OS UI for CardboardXR:
 *  - Compact Pause/Resume pill at the top.
 *  - Full central touch pad below: tap for single pinch/click, or hold & drag to interact
 *    continuously with apps, scroll views, or move floating bars/windows.
 */
class WatchDashboardView(
    context: Context,
    private val onCenterDown: () -> Unit,
    private val onCenterUp: () -> Unit,
    private val onPauseClick: () -> Unit
) : View(context) {

    var isRunning: Boolean = true
    var isHolding: Boolean = false
    var isGrabbing: Boolean = false
    var rotaryAngleOffset: Float = 0f

    init {
        isFocusable = true
        isFocusableInTouchMode = true
    }

    private var pulseProgress: Float = 1f
    private var pressedZone: Int = ZONE_NONE

    private val bgPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
        color = Color.BLACK
    }

    private val ringTrackPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        color = Color.parseColor("#111827")
    }

    private val ringActivePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
    }

    private val pulsePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
    }

    private val cardFillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
    }

    private val cardStrokePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
    }

    private val iconFillPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.FILL
    }

    private val titlePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textAlign = Paint.Align.CENTER
        typeface = Typeface.create("sans-serif-medium", Typeface.BOLD)
    }

    private val badgeTextPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        textAlign = Paint.Align.CENTER
        typeface = Typeface.create("sans-serif-medium", Typeface.BOLD)
    }

    private val pillRectTop = RectF()
    private val pillHitRectTop = RectF()
    private val arcRect = RectF()

    private var centerX = 0f
    private var centerY = 0f
    private var heroCenterY = 0f
    private var heroRadius = 0f

    private val pulseAnimator = ValueAnimator.ofFloat(0f, 1f).apply {
        duration = 460L
        interpolator = DecelerateInterpolator(1.8f)
        addUpdateListener {
            pulseProgress = it.animatedValue as Float
            postInvalidateOnAnimation()
        }
    }

    fun triggerPulse() {
        if (pulseAnimator.isRunning) {
            pulseAnimator.cancel()
        }
        pulseProgress = 0f
        pulseAnimator.start()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val w = width.toFloat()
        val h = height.toFloat()
        val size = min(w, h)
        if (size <= 0f) return

        centerX = w * 0.5f
        centerY = h * 0.5f
        val radius = size * 0.5f

        // Pure OLED black background
        canvas.drawRect(0f, 0f, w, h, bgPaint)

        // Subtle outer bezel ring
        val bezelInset = size * 0.030f
        val bezelStroke = size * 0.020f
        arcRect.set(
            centerX - radius + bezelInset,
            centerY - radius + bezelInset,
            centerX + radius - bezelInset,
            centerY + radius - bezelInset
        )
        ringTrackPaint.strokeWidth = bezelStroke
        canvas.drawOval(arcRect, ringTrackPaint)

        val activeHold = isHolding || pressedZone == ZONE_CENTER
        val accentColor = when {
            !isRunning -> Color.parseColor("#475569")
            isGrabbing || activeHold -> Color.parseColor("#38BDF8")
            else -> Color.parseColor("#34D399")
        }

        if (isRunning) {
            ringActivePaint.strokeWidth = bezelStroke
            ringActivePaint.color = accentColor
            ringActivePaint.alpha = if (activeHold) 245 else 150
            canvas.drawArc(arcRect, -130f + rotaryAngleOffset, 80f, false, ringActivePaint)
            canvas.drawArc(arcRect, 50f + rotaryAngleOffset, 80f, false, ringActivePaint)
        }

        // Top compact Pause / Resume pill
        val topPillW = size * 0.42f
        val topPillH = size * 0.135f
        val topPillY = centerY - radius * 0.69f
        pillRectTop.set(
            centerX - topPillW * 0.5f,
            topPillY - topPillH * 0.5f,
            centerX + topPillW * 0.5f,
            topPillY + topPillH * 0.5f
        )
        val hitPad = size * 0.045f
        pillHitRectTop.set(
            pillRectTop.left - hitPad,
            0f,
            pillRectTop.right + hitPad,
            pillRectTop.bottom + hitPad * 0.6f
        )

        cardFillPaint.shader = null
        cardFillPaint.color = if (pressedZone == ZONE_TOP) Color.parseColor("#1E293B") else Color.parseColor("#0F172A")
        canvas.drawRoundRect(pillRectTop, topPillH * 0.5f, topPillH * 0.5f, cardFillPaint)

        cardStrokePaint.strokeWidth = size * 0.006f
        cardStrokePaint.color = if (isRunning) Color.parseColor("#334155") else Color.parseColor("#64748B")
        canvas.drawRoundRect(pillRectTop, topPillH * 0.5f, topPillH * 0.5f, cardStrokePaint)

        // Pause bars or Play triangle inside top pill
        val iconCx = pillRectTop.left + topPillH * 0.62f
        val iconHalfH = topPillH * 0.22f
        iconFillPaint.color = if (isRunning) Color.parseColor("#E2E8F0") else Color.parseColor("#34D399")
        if (isRunning) {
            val barW = topPillH * 0.11f
            val gap = topPillH * 0.08f
            canvas.drawRoundRect(
                iconCx - gap - barW, topPillY - iconHalfH,
                iconCx - gap, topPillY + iconHalfH, 2f, 2f, iconFillPaint
            )
            canvas.drawRoundRect(
                iconCx + gap, topPillY - iconHalfH,
                iconCx + gap + barW, topPillY + iconHalfH, 2f, 2f, iconFillPaint
            )
        } else {
            val tri = android.graphics.Path().apply {
                moveTo(iconCx - iconHalfH * 0.55f, topPillY - iconHalfH)
                lineTo(iconCx + iconHalfH * 0.85f, topPillY)
                lineTo(iconCx - iconHalfH * 0.55f, topPillY + iconHalfH)
                close()
            }
            canvas.drawPath(tri, iconFillPaint)
        }

        badgeTextPaint.textSize = size * 0.048f
        badgeTextPaint.color = Color.parseColor("#F1F5F9")
        val topTextOffset = (badgeTextPaint.descent() + badgeTextPaint.ascent()) * 0.5f
        canvas.drawText(
            if (isRunning) "Pausa" else "Riprendi",
            centerX + topPillH * 0.28f,
            topPillY - topTextOffset,
            badgeTextPaint
        )

        // Large central touch pad for Pinch / Press-and-Hold Drag
        heroCenterY = centerY + size * 0.095f
        heroRadius = size * 0.365f

        if (pulseProgress < 1f) {
            val expandRadius = heroRadius + (size * 0.09f) * pulseProgress
            pulsePaint.color = accentColor
            pulsePaint.strokeWidth = size * 0.020f * (1f - pulseProgress)
            pulsePaint.alpha = ((1f - pulseProgress) * 220f).toInt().coerceIn(0, 255)
            canvas.drawCircle(centerX, heroCenterY, expandRadius, pulsePaint)
        }

        val heroLit = activeHold || pulseProgress < 0.25f
        cardFillPaint.shader = LinearGradient(
            centerX,
            heroCenterY - heroRadius,
            centerX,
            heroCenterY + heroRadius,
            if (heroLit) Color.parseColor("#0F3B5E") else Color.parseColor("#111827"),
            if (heroLit) Color.parseColor("#0B253C") else Color.parseColor("#090D16"),
            Shader.TileMode.CLAMP
        )
        canvas.drawCircle(centerX, heroCenterY, heroRadius, cardFillPaint)
        cardFillPaint.shader = null

        cardStrokePaint.strokeWidth = size * (if (heroLit) 0.015f else 0.009f)
        cardStrokePaint.color = accentColor
        cardStrokePaint.alpha = if (isRunning) (if (heroLit) 255 else 190) else 85
        canvas.drawCircle(centerX, heroCenterY, heroRadius, cardStrokePaint)

        titlePaint.textSize = size * 0.068f
        titlePaint.color = if (isRunning) Color.WHITE else Color.parseColor("#94A3B8")
        val centerOffset = (titlePaint.descent() + titlePaint.ascent()) * 0.5f
        val label = if (isRunning) "Tocca per interagire" else "In pausa"
        canvas.drawText(label, centerX, heroCenterY - centerOffset, titlePaint)
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        val x = event.x
        val y = event.y
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                parent?.requestDisallowInterceptTouchEvent(true)
                pressedZone = hitZone(x, y)
                if (pressedZone == ZONE_CENTER) {
                    isHolding = true
                    onCenterDown()
                }
                invalidate()
                return true
            }
            MotionEvent.ACTION_UP -> {
                val upZone = hitZone(x, y)
                val triggered = pressedZone
                pressedZone = ZONE_NONE
                if (triggered == ZONE_CENTER) {
                    isHolding = false
                    performClick()
                    onCenterUp()
                } else if (triggered == ZONE_TOP && upZone == ZONE_TOP) {
                    performClick()
                    onPauseClick()
                }
                invalidate()
                return true
            }
            MotionEvent.ACTION_CANCEL -> {
                val triggered = pressedZone
                pressedZone = ZONE_NONE
                if (triggered == ZONE_CENTER) {
                    isHolding = false
                    onCenterUp()
                }
                invalidate()
                return true
            }
        }
        return super.onTouchEvent(event)
    }

    override fun performClick(): Boolean {
        super.performClick()
        return true
    }

    private fun hitZone(x: Float, y: Float): Int {
        if (pillHitRectTop.contains(x, y)) return ZONE_TOP
        return ZONE_CENTER
    }

    companion object {
        private const val ZONE_NONE = 0
        private const val ZONE_CENTER = 1
        private const val ZONE_TOP = 2
    }
}
