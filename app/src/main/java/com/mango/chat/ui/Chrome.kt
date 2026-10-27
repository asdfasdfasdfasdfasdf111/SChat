package com.mango.chat.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import com.metrocompose.metroTilt

/** A quiet explanatory line, used where a control needs one sentence of context. */
@Composable
fun Hint(text: String, modifier: Modifier = Modifier) {
    Text(
        text,
        color = MetroTheme.colors.dim,
        fontFamily = MetroRegular,
        fontSize = 13.sp,
        lineHeight = 18.sp,
        modifier = modifier
    )
}

/** The WP8 switch with a caption, used by the settings pages. */
@Composable
fun SectionLabel(text: String) {
    Text(
        text,
        color = MetroTheme.colors.subtle,
        fontFamily = MetroSemilight,
        fontSize = 23.sp,
        modifier = Modifier.padding(start = 24.dp, top = 20.dp, bottom = 10.dp)
    )
}

/** Horizontal rule for the app bar strip and the composer. */
@Composable
fun Hairline(color: Color = MetroTheme.colors.fg.copy(alpha = 0.12f)) {
    Box(Modifier.fillMaxWidth().height(1.dp).background(color))
}

/** A row of three square action tiles, the contact-card shape. */
@Composable
fun ActionTile(
    label: String,
    color: Color,
    modifier: Modifier = Modifier,
    onClick: () -> Unit,
) {
    val press = remember { MutableInteractionSource() }
    Box(
        modifier
            .height(84.dp)
            .metroTilt(press)
            .background(color)
            .clickable(interactionSource = press, indication = null, onClick = onClick),
        contentAlignment = Alignment.Center
    ) {
        Text(label, color = Color.White, fontFamily = MetroRegular, fontSize = 15.sp)
    }
}

/** Theme choice tile: a flat swatch of the page colour with a caption. */
@Composable
fun ThemeTile(
    label: String,
    pageColor: Color,
    ink: Color,
    selected: Boolean,
    modifier: Modifier = Modifier,
    onClick: () -> Unit,
) {
    val colors = MetroTheme.colors
    Box(
        modifier
            .height(76.dp)
            .background(pageColor)
            .then(if (selected) Modifier.border(2.dp, colors.accent) else Modifier.border(1.dp, colors.fg.copy(alpha = 0.18f)))
            .clickable(onClick = onClick)
    ) {
        Text(
            label,
            color = ink,
            fontFamily = MetroRegular,
            fontSize = 16.sp,
            modifier = Modifier.align(Alignment.BottomStart).padding(10.dp)
        )
        if (selected) {
            Text(
                "✓",
                color = ink,
                fontFamily = MetroRegular,
                fontSize = 15.sp,
                modifier = Modifier.align(Alignment.TopEnd).padding(8.dp)
            )
        }
    }
}

/** The in-app back: a bare arrow in the top-left, drawn in the same 2dp stroke as the kit. */
@Composable
fun BackArrow(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    tint: Color = MetroTheme.colors.fg,
) {
    Box(
        modifier.size(44.dp).clickable(onClick = onBack),
        contentAlignment = Alignment.Center
    ) {
        Canvas(Modifier.size(20.dp)) {
            val s = size.minDimension
            val stroke = s * 0.11f
            drawLine(tint, Offset(s * 0.84f, s * 0.5f), Offset(s * 0.18f, s * 0.5f), stroke, StrokeCap.Square)
            drawLine(tint, Offset(s * 0.18f, s * 0.5f), Offset(s * 0.5f, s * 0.16f), stroke, StrokeCap.Square)
            drawLine(tint, Offset(s * 0.18f, s * 0.5f), Offset(s * 0.5f, s * 0.84f), stroke, StrokeCap.Square)
        }
    }
}
