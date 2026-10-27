package com.mango.chat.ui

import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.RectangleShape
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroSlideInEasing
import com.metrocompose.MetroTheme

/**
 * WP8's list press state: the row lights up instead of tilting. The tilt belongs to tiles; a list
 * row that tips in 3D reads as a toy, and the phone never did it.
 */
@Composable
fun Modifier.metroPress(
    interaction: MutableInteractionSource,
    shape: Shape = RectangleShape,
): Modifier {
    val pressed by interaction.collectIsPressedAsState()
    val tint by animateColorAsState(
        if (pressed) MetroTheme.colors.fg.copy(alpha = 0.07f) else Color.Transparent,
        tween(90),
        label = "metro-press"
    )
    return this.background(tint, shape)
}

/**
 * A message arriving: it settles up into place instead of blinking on. Only used for messages
 * composed after the screen opened, so the seeded conversation does not perform on entry.
 */
@Composable
fun Modifier.popIn(enabled: Boolean, travel: Dp = 10.dp): Modifier {
    if (!enabled) return this
    val progress = remember { Animatable(0f) }
    LaunchedEffect(Unit) {
        progress.animateTo(1f, tween(220, easing = MetroSlideInEasing))
    }
    return graphicsLayer {
        alpha = progress.value
        translationY = (1f - progress.value) * travel.toPx()
    }
}

/** "today" over a hairline, the way a conversation breaks between days. */
@Composable
fun DaySeparator(label: String) {
    val colors = MetroTheme.colors
    Row(
        Modifier
            .fillMaxWidth()
            .padding(start = 24.dp, end = 24.dp, top = 20.dp, bottom = 8.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(
            if (label == "today") "今天" else label,
            color = colors.subtle,
            fontFamily = MetroSemilight,
            fontSize = 12.sp,
            letterSpacing = 2.sp
        )
        Spacer(Modifier.width(12.dp))
        Box(Modifier.weight(1f).height(1.dp).background(colors.fg.copy(alpha = 0.14f)))
    }
}
