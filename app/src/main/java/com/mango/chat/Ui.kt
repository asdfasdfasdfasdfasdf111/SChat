package com.mango.chat

import com.metrocompose.MetroButton
import androidx.compose.ui.window.Dialog
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.RectangleShape
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import com.mango.chat.core.Chat
import com.mango.chat.core.Contact
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroLight
import com.metrocompose.MetroSlideInEasing
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import com.metrocompose.MetroToggle
import com.metrocompose.metroTilt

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

private val SubPageTitleSizes = listOf(52.sp, 46.sp, 40.sp, 34.sp, 30.sp, 26.sp)

/**
 * [MetroPage]'s frame with an in-app back arrow above the overline. The title keeps its left
 * alignment; only the arrow sits above it, so the page still reads as a WP page.
 */
@Composable
fun SubPage(
    overline: String,
    title: String,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    content: @Composable ColumnScope.() -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        modifier
            .fillMaxSize()
            .background(colors.bg)
            .navigationBarsPadding()
            .padding(top = 52.dp)
    ) {
        Row(
            Modifier.height(44.dp).padding(start = 4.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            BackArrow(onBack)
            Text(
                overline,
                color = colors.fg,
                fontFamily = MetroSemilight,
                fontSize = 13.sp,
                letterSpacing = 2.sp
            )
        }
        SubPageTitle(title)
        content()
    }
}

@Composable
private fun SubPageTitle(title: String) {
    val colors = MetroTheme.colors
    val measurer = rememberTextMeasurer()
    BoxWithConstraints(Modifier.padding(start = 22.dp, end = 16.dp, bottom = 20.dp)) {
        val available = constraints.maxWidth
        val size = remember(title, available, measurer) {
            SubPageTitleSizes.firstOrNull { candidate ->
                measurer.measure(
                    text = AnnotatedString(title),
                    style = TextStyle(fontFamily = MetroLight, fontSize = candidate),
                    maxLines = 1,
                    softWrap = false
                ).size.width <= available
            }
        }
        Text(
            title,
            color = colors.fg,
            fontFamily = MetroLight,
            fontSize = size ?: SubPageTitleSizes.last(),
            maxLines = 1,
            softWrap = false,
            overflow = if (size == null) TextOverflow.Ellipsis else TextOverflow.Visible
        )
    }
}


/** A settings row with a Chinese state label; the kit's row hardcodes On/Off. */
@Composable
fun ToggleRow(
    title: String,
    checked: Boolean,
    modifier: Modifier = Modifier,
    onChange: (Boolean) -> Unit,
) {
    val colors = MetroTheme.colors
    Row(
        modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Column(Modifier.weight(1f)) {
            Text(title, color = colors.fg, fontFamily = MetroRegular, fontSize = 22.sp)
            Text(
                if (checked) "开" else "关",
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 14.sp
            )
        }
        MetroToggle(checked, onChange = onChange)
    }
}


/**
 * WP8's text field: the page's own background with a 2dp outline, accent on focus. It is not a
 * white box unless the page itself is light — the fill follows the theme.
 */
@Composable
fun MetroField(
    value: String,
    onValueChange: (String) -> Unit,
    placeholder: String,
    modifier: Modifier = Modifier,
    password: Boolean = false,
    imeAction: ImeAction = ImeAction.Next,
    autoFocus: Boolean = false,
) {
    val colors = MetroTheme.colors
    var focused by remember { mutableStateOf(false) }
    val focusRequester = remember { FocusRequester() }
    if (autoFocus) {
        LaunchedEffect(focusRequester) { focusRequester.requestFocus() }
    }
    BasicTextField(
        value = value,
        onValueChange = onValueChange,
        singleLine = true,
        textStyle = TextStyle(color = colors.fg, fontFamily = MetroRegular, fontSize = 19.sp),
        cursorBrush = SolidColor(colors.accent),
        visualTransformation = if (password) PasswordVisualTransformation() else VisualTransformation.None,
        keyboardOptions = KeyboardOptions(
            keyboardType = if (password) KeyboardType.Password else KeyboardType.Text,
            imeAction = imeAction
        ),
        modifier = modifier
            .fillMaxWidth()
            .focusRequester(focusRequester)
            .onFocusChanged { focused = it.isFocused }
            .border(2.dp, if (focused) colors.accent else colors.subtle)
            .background(colors.bg)
            .padding(horizontal = 14.dp, vertical = 12.dp),
        decorationBox = { inner ->
            Box {
                if (value.isEmpty()) {
                    Text(
                        placeholder,
                        color = colors.dim,
                        fontFamily = MetroRegular,
                        fontSize = 19.sp
                    )
                }
                inner()
            }
        }
    )
}

/** A modal that asks for one line of text, with the same outlined field as the pages. */
@Composable
fun InputDialog(
    visible: Boolean,
    title: String,
    initial: String = "",
    placeholder: String = "",
    confirm: String = "确定",
    onConfirm: (String) -> Unit,
    onDismiss: () -> Unit,
) {
    if (!visible) return
    var text by remember(visible, initial) { mutableStateOf(initial) }
    val colors = MetroTheme.colors
    Dialog(onDismissRequest = onDismiss) {
        Column(
            Modifier
                .fillMaxWidth()
                .background(colors.bg)
                .padding(24.dp)
        ) {
            Text(
                title,
                color = colors.fg,
                fontFamily = MetroSemilight,
                fontSize = 24.sp
            )
            Spacer(Modifier.height(16.dp))
            MetroField(
                value = text,
                onValueChange = { text = it },
                placeholder = placeholder,
                autoFocus = true
            )
            Spacer(Modifier.height(22.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                MetroButton(confirm, filled = true) {
                    if (text.isNotBlank()) onConfirm(text.trim())
                }
                MetroButton("取消", onClick = onDismiss)
            }
        }
    }
}
