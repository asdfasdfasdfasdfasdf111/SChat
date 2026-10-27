package com.mango.chat.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.mango.chat.core.Contact
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme

/** A WP8 contact picture: a flat square of colour with the initials set in light type. */
@Composable
fun Avatar(
    contact: Contact,
    size: Dp,
    modifier: Modifier = Modifier,
    fontSize: TextUnit = (size.value * 0.36f).sp,
) {
    // 论坛那头有头像就用它，没有才退回「色块 + 首字母」
    if (contact.avatar.isNotBlank()) {
        AvatarImage(contact.avatar, contact.initials, contact.color, size, modifier, fontSize)
        return
    }
    Box(
        modifier.size(size).background(contact.color),
        contentAlignment = Alignment.Center
    ) {
        Text(
            contact.initials,
            color = Color.White,
            fontFamily = MetroLight,
            fontSize = fontSize,
            letterSpacing = 0.5.sp,
            maxLines = 1
        )
    }
}

/** The small uppercase label that sits over a title, WP8's one concession to hierarchy. */
@Composable
fun Overline(text: String, modifier: Modifier = Modifier, color: Color? = null) {
    Text(
        text = text,
        color = color ?: MetroTheme.colors.fg,
        fontFamily = MetroSemilight,
        fontSize = 12.sp,
        letterSpacing = 2.sp,
        maxLines = 1,
        modifier = modifier
    )
}

@Composable
fun OnlineDot(online: Boolean, size: Dp = 7.dp, color: Color? = null) {
    val colors = MetroTheme.colors
    Box(
        Modifier
            .size(size)
            .background(
                color ?: if (online) colors.accent else colors.dim,
                CircleShape
            )
    )
}

/** Unread count, as a small square rather than a bubble: tiles are square on this phone. */
@Composable
fun UnreadBadge(count: Int, muted: Boolean, modifier: Modifier = Modifier) {
    val colors = MetroTheme.colors
    Box(
        modifier
            .size(21.dp)
            .background(if (muted) colors.dim else colors.accent),
        contentAlignment = Alignment.Center
    ) {
        Text(
            if (count > 9) "9+" else count.toString(),
            color = if (muted) colors.bg else onAccent(),
            fontFamily = MetroRegular,
            fontSize = 11.sp,
            maxLines = 1
        )
    }
}

/** White ink on a saturated accent, black on a pale one — the same rule WP8 used on its tiles. */
@Composable
fun onAccent(): Color =
    if (MetroTheme.colors.accent.luminance() > 0.58f) Color(0xFF111111) else Color.White

/** The send arrow, drawn rather than typed so its stroke matches the rings elsewhere. */
@Composable
fun SendArrow(color: Color, modifier: Modifier = Modifier) {
    Canvas(modifier) {
        val w = size.width
        val h = size.height
        val stroke = h * 0.105f
        drawLine(color, Offset(w * 0.10f, h * 0.5f), Offset(w * 0.86f, h * 0.5f), stroke, StrokeCap.Square)
        drawLine(color, Offset(w * 0.56f, h * 0.18f), Offset(w * 0.88f, h * 0.5f), stroke, StrokeCap.Square)
        drawLine(color, Offset(w * 0.56f, h * 0.82f), Offset(w * 0.88f, h * 0.5f), stroke, StrokeCap.Square)
    }
}
