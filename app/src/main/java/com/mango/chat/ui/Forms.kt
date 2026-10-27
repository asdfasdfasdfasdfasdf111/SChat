package com.mango.chat.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import com.metrocompose.MetroButton
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import com.metrocompose.MetroToggle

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
