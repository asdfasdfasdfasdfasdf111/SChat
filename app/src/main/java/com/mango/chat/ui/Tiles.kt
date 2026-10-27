package com.mango.chat.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.mango.chat.core.Chat
import com.mango.chat.core.Contact
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroTheme
import com.metrocompose.metroTilt

/** A chat's picture: a square of colour with its initials — group or person alike. */
@Composable
fun ChatAvatar(chat: Chat, size: Dp, fontSize: TextUnit = (size.value * 0.36f).sp) {
    if (chat.avatar.isNotBlank()) {
        AvatarImage(chat.avatar, chat.initials, chat.color, size, Modifier, fontSize)
        return
    }
    Box(
        Modifier.size(size).background(chat.color),
        contentAlignment = Alignment.Center
    ) {
        Text(
            chat.initials,
            color = Color.White,
            fontFamily = MetroLight,
            fontSize = fontSize,
            letterSpacing = 0.5.sp,
            maxLines = 1
        )
    }
}

/**
 * A pinned conversation as a live tile: initials top-left, unread count top-right, name and last
 * line along the bottom — the same arrangement as a home-screen tile.
 */
@Composable
fun ChatTile(
    chat: Chat,
    size: Dp,
    onClick: () -> Unit,
) {
    val press = remember { MutableInteractionSource() }
    Box(
        Modifier
            .size(size)
            .metroTilt(press)
            .background(chat.color)
            .clickable(interactionSource = press, indication = null, onClick = onClick)
    ) {
        Text(
            chat.initials,
            color = Color.White.copy(alpha = 0.92f),
            fontFamily = MetroLight,
            fontSize = (size.value * 0.17f).sp,
            modifier = Modifier.align(Alignment.TopStart).padding(size * 0.075f)
        )
        if (chat.unread > 0) {
            Text(
                if (chat.unread > 9) "9+" else chat.unread.toString(),
                color = Color.White,
                fontFamily = MetroLight,
                fontSize = (size.value * 0.26f).sp,
                modifier = Modifier.align(Alignment.TopEnd).padding(size * 0.055f)
            )
        }
        Column(Modifier.align(Alignment.BottomStart).padding(size * 0.075f)) {
            Text(
                chat.title,
                color = Color.White,
                fontFamily = MetroRegular,
                fontSize = (size.value * 0.10f).sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
            Text(
                chat.preview,
                color = Color.White.copy(alpha = 0.72f),
                fontFamily = MetroRegular,
                fontSize = (size.value * 0.072f).sp,
                maxLines = 1,
                overflow = TextOverflow.Ellipsis
            )
        }
    }
}

/** A person in the people grid. */
@Composable
fun PersonTile(contact: Contact, size: Dp, onClick: () -> Unit) {
    val press = remember { MutableInteractionSource() }
    Column(
        Modifier
            .width(size)
            .metroTilt(press)
            .clickable(interactionSource = press, indication = null, onClick = onClick)
    ) {
        Box(Modifier.size(size).background(contact.color), contentAlignment = Alignment.Center) {
            Text(
                contact.initials,
                color = Color.White,
                fontFamily = MetroLight,
                fontSize = (size.value * 0.34f).sp
            )
        }
        Spacer(Modifier.height(5.dp))
        Text(
            contact.name.substringBefore(' '),
            color = MetroTheme.colors.fg,
            fontFamily = MetroRegular,
            fontSize = 13.sp,
            maxLines = 1,
            overflow = TextOverflow.Ellipsis
        )
    }
}

/** One accent swatch in the settings grid. */
@Composable
fun AccentSwatch(
    color: Color,
    selected: Boolean,
    size: Dp,
    onClick: () -> Unit,
) {
    val colors = MetroTheme.colors
    Box(
        Modifier
            .size(size)
            .background(color)
            .then(if (selected) Modifier.border(2.dp, colors.fg) else Modifier)
            .clickable(onClick = onClick),
        contentAlignment = Alignment.Center
    ) {
        if (selected) {
            Text(
                "✓",
                color = if (color.luminance() > 0.58f) Color(0xFF111111) else Color.White,
                fontFamily = MetroRegular,
                fontSize = 16.sp
            )
        }
    }
}
