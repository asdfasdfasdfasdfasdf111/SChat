package com.mango.chat.feature.auth

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedContent
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.Metro
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import com.metrocompose.metroTurnstile
import kotlinx.coroutines.launch
import com.mango.chat.infra.net.HPlus
import com.mango.chat.infra.net.HUser
import com.mango.chat.ui.BackArrow
import com.mango.chat.ui.MetroField
import com.mango.chat.ui.metroPress
import com.mango.chat.ui.onAccent

/**
 * Cold start is signed out: the app opens on the sign-in page, not inside a conversation.
 * Both pages talk to the H+ forum's own auth.php; the two pages turn with the WP turnstile.
 */
/** 0 登录 / 1 注册 / 2 找回密码 */
private const val AUTH_LOGIN = 0
private const val AUTH_REGISTER = 1
private const val AUTH_FORGOT = 2

@Composable
fun AuthFlow(onLoggedIn: (HUser) -> Unit) {
    var page by rememberSaveable { mutableStateOf(AUTH_LOGIN) }
    var useDev by rememberSaveable { mutableStateOf(false) }

    LaunchedEffect(useDev) {
        HPlus.base = if (useDev) HPlus.DEV else HPlus.PROD
    }

    BackHandler(enabled = page != AUTH_LOGIN) { page = AUTH_LOGIN }

    AnimatedContent(
        targetState = page,
        transitionSpec = { metroTurnstile(reverse = targetState == AUTH_LOGIN) },
        label = "auth"
    ) { current ->
        when (current) {
            AUTH_REGISTER -> RegisterScreen(
                useDev = useDev,
                onToggleServer = { useDev = !useDev },
                onBack = { page = AUTH_LOGIN },
                onLoggedIn = onLoggedIn
            )

            AUTH_FORGOT -> ForgotScreen(
                useDev = useDev,
                onToggleServer = { useDev = !useDev },
                onBack = { page = AUTH_LOGIN }
            )

            else -> LoginScreen(
                useDev = useDev,
                onToggleServer = { useDev = !useDev },
                onRegister = { page = AUTH_REGISTER },
                onForgot = { page = AUTH_FORGOT },
                onLoggedIn = onLoggedIn
            )
        }
    }
}

@Composable
private fun LoginScreen(
    useDev: Boolean,
    onToggleServer: () -> Unit,
    onRegister: () -> Unit,
    onForgot: () -> Unit,
    onLoggedIn: (HUser) -> Unit,
) {
    val colors = MetroTheme.colors
    var account by rememberSaveable { mutableStateOf("") }
    var password by rememberSaveable { mutableStateOf("") }
    var error by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()

    Column(
        Modifier
            .fillMaxSize()
            .background(colors.bg)
            .navigationBarsPadding()
            .imePadding()
            .verticalScroll(rememberScrollState())
            .padding(top = 52.dp, start = 24.dp, end = 24.dp)
    ) {
        Text("SChat", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text(
            "登录",
            color = colors.fg,
            fontFamily = MetroLight,
            fontSize = 52.sp,
            modifier = Modifier.padding(top = 2.dp, bottom = 6.dp)
        )
        Text(
            "用 H+ 论坛的账号登录。",
            color = colors.subtle,
            fontFamily = MetroRegular,
            fontSize = 15.sp,
            modifier = Modifier.padding(bottom = 30.dp)
        )

        MetroField(
            value = account,
            onValueChange = { account = it; error = "" },
            placeholder = "用户名或邮箱"
        )
        Spacer(Modifier.height(12.dp))
        MetroField(
            value = password,
            onValueChange = { password = it; error = "" },
            placeholder = "密码",
            password = true,
            imeAction = ImeAction.Done
        )

        if (error.isNotEmpty()) {
            Text(
                error,
                color = Metro.Red,
                fontFamily = MetroRegular,
                fontSize = 13.sp,
                modifier = Modifier.padding(top = 10.dp)
            )
        }

        Spacer(Modifier.height(24.dp))
        AuthButton(
            text = if (busy) "登录中…" else "登录",
            enabled = !busy,
            onClick = {
                if (account.isBlank() || password.isBlank()) {
                    error = "账号和密码不能为空"
                    return@AuthButton
                }
                busy = true
                scope.launch {
                    val (user, message) = HPlus.login(account.trim(), password)
                    busy = false
                    if (user != null) onLoggedIn(user) else error = message ?: "登录失败"
                }
            }
        )

        Spacer(Modifier.height(18.dp))
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("还没有账号？", color = colors.subtle, fontFamily = MetroRegular, fontSize = 14.sp)
            Text(
                "注册",
                color = colors.accent,
                fontFamily = MetroRegular,
                fontSize = 14.sp,
                modifier = Modifier
                    .clickable { if (!busy) onRegister() }
                    .padding(horizontal = 4.dp, vertical = 6.dp)
            )
            Text("·", color = colors.dim, fontFamily = MetroRegular, fontSize = 14.sp)
            Text(
                "忘记密码",
                color = colors.accent,
                fontFamily = MetroRegular,
                fontSize = 14.sp,
                modifier = Modifier
                    .clickable { if (!busy) onForgot() }
                    .padding(horizontal = 4.dp, vertical = 6.dp)
            )
        }

        Spacer(Modifier.height(36.dp))
        ServerLine(useDev, onToggleServer)
        Spacer(Modifier.height(20.dp))
    }
}

@Composable
private fun RegisterScreen(
    useDev: Boolean,
    onToggleServer: () -> Unit,
    onBack: () -> Unit,
    onLoggedIn: (HUser) -> Unit,
) {
    val colors = MetroTheme.colors
    var username by rememberSaveable { mutableStateOf("") }
    var email by rememberSaveable { mutableStateOf("") }
    var code by rememberSaveable { mutableStateOf("") }
    var password by rememberSaveable { mutableStateOf("") }
    var confirm by rememberSaveable { mutableStateOf("") }
    var error by remember { mutableStateOf("") }
    var hint by remember { mutableStateOf("") }
    var busy by remember { mutableStateOf(false) }
    var sending by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()

    Column(
        Modifier
            .fillMaxSize()
            .background(colors.bg)
            .navigationBarsPadding()
            .imePadding()
            .verticalScroll(rememberScrollState())
            .padding(top = 14.dp)
    ) {
        Row(Modifier.padding(start = 4.dp)) {
            BackArrow(onBack)
        }
        Column(Modifier.padding(horizontal = 24.dp)) {
            Text("SChat", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
            Text(
                "注册",
                color = colors.fg,
                fontFamily = MetroLight,
                fontSize = 52.sp,
                modifier = Modifier.padding(top = 2.dp, bottom = 6.dp)
            )
            Text(
                "注册一个 H+ 论坛账号。",
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 15.sp,
                modifier = Modifier.padding(bottom = 22.dp)
            )

            MetroField(
                value = username,
                onValueChange = { username = it; error = "" },
                placeholder = "用户名"
            )
            Spacer(Modifier.height(12.dp))
            MetroField(
                value = email,
                onValueChange = { email = it; error = "" },
                placeholder = "邮箱",
                imeAction = ImeAction.Next
            )
            Spacer(Modifier.height(12.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                MetroField(
                    value = code,
                    onValueChange = { code = it; error = "" },
                    placeholder = "6 位验证码",
                    modifier = Modifier.weight(1f)
                )
                Spacer(Modifier.width(12.dp))
                Text(
                    if (sending) "发送中…" else "发送验证码",
                    color = if (sending) colors.dim else colors.accent,
                    fontFamily = MetroRegular,
                    fontSize = 14.sp,
                    modifier = Modifier
                        .clickable(enabled = !sending) {
                            if (!email.contains("@")) {
                                error = "请先填写有效邮箱"
                                return@clickable
                            }
                            sending = true
                            scope.launch {
                                val (devCode, message) = HPlus.sendCode(email.trim())
                                sending = false
                                if (message != null) {
                                    error = message
                                } else {
                                    hint = if (devCode != null) {
                                        code = devCode
                                        "开发服务器验证码：$devCode（已自动填入）"
                                    } else {
                                        "验证码已发送到邮箱，10 分钟内有效。"
                                    }
                                }
                            }
                        }
                        .padding(vertical = 6.dp)
                )
            }
            Spacer(Modifier.height(12.dp))
            MetroField(
                value = password,
                onValueChange = { password = it; error = "" },
                placeholder = "密码（至少 6 位）",
                password = true
            )
            Spacer(Modifier.height(12.dp))
            MetroField(
                value = confirm,
                onValueChange = { confirm = it; error = "" },
                placeholder = "确认密码",
                password = true,
                imeAction = ImeAction.Done
            )

            if (hint.isNotEmpty()) {
                Text(
                    hint,
                    color = colors.accent,
                    fontFamily = MetroRegular,
                    fontSize = 12.sp,
                    modifier = Modifier.padding(top = 10.dp)
                )
            }
            if (error.isNotEmpty()) {
                Text(
                    error,
                    color = Metro.Red,
                    fontFamily = MetroRegular,
                    fontSize = 13.sp,
                    modifier = Modifier.padding(top = 10.dp)
                )
            }

            Spacer(Modifier.height(24.dp))
            AuthButton(
                text = if (busy) "创建中…" else "注册并登录",
                enabled = !busy,
                onClick = {
                    when {
                        username.isBlank() -> error = "请填写用户名"
                        !email.contains("@") -> error = "请填写有效邮箱"
                        code.length != 6 -> error = "请填写 6 位验证码"
                        password.length < 6 -> error = "密码至少 6 位"
                        password != confirm -> error = "两次输入的密码不一致"
                        else -> {
                            busy = true
                            scope.launch {
                                val (user, message) = HPlus.register(
                                    username.trim(), email.trim(), password, code.trim()
                                )
                                busy = false
                                if (user != null) onLoggedIn(user) else error = message ?: "注册失败"
                            }
                        }
                    }
                }
            )

            Spacer(Modifier.height(18.dp))
            Text(
                "已有账号？登录",
                color = colors.accent,
                fontFamily = MetroRegular,
                fontSize = 14.sp,
                modifier = Modifier
                    .clickable { if (!busy) onBack() }
                    .padding(vertical = 6.dp)
            )

            Spacer(Modifier.height(28.dp))
            ServerLine(useDev, onToggleServer)
            Spacer(Modifier.height(20.dp))
        }
    }
}

@Composable
private fun ServerLine(useDev: Boolean, onToggle: () -> Unit) {
    val colors = MetroTheme.colors
    Text(
        if (useDev) "服务器：本地 10.0.2.2:8080（开发）" else "服务器：线上 h-plus.gt.tc",
        color = colors.dim,
        fontFamily = MetroRegular,
        fontSize = 12.sp,
        modifier = Modifier
            .clickable(onClick = onToggle)
            .padding(vertical = 6.dp)
    )
}

/** A full-width WP button: flat accent, inverts under the finger, no ripple. */
@Composable
private fun AuthButton(
    text: String,
    enabled: Boolean,
    onClick: () -> Unit,
) {
    val colors = MetroTheme.colors
    val press = remember { androidx.compose.foundation.interaction.MutableInteractionSource() }
    Box(
        Modifier
            .fillMaxWidth()
            .height(54.dp)
            .metroPress(press)
            .background(if (enabled) colors.accent else colors.fg.copy(alpha = 0.08f))
            .clickable(
                enabled = enabled,
                interactionSource = press,
                indication = null,
                onClick = onClick
            ),
        contentAlignment = Alignment.Center
    ) {
        Text(
            text,
            color = if (enabled) onAccent() else colors.dim,
            fontFamily = MetroRegular,
            fontSize = 18.sp
        )
    }
}

/** 找回密码：邮箱 → 发 6 位验证码 → 验证码 + 新密码 → 重置。后端是 auth.php 的 forgot / reset。 */
@Composable
private fun ForgotScreen(
    useDev: Boolean,
    onToggleServer: () -> Unit,
    onBack: () -> Unit,
) {
    val colors = MetroTheme.colors
    var email by rememberSaveable { mutableStateOf("") }
    var code by rememberSaveable { mutableStateOf("") }
    var password by rememberSaveable { mutableStateOf("") }
    var confirm by rememberSaveable { mutableStateOf("") }
    var error by remember { mutableStateOf("") }
    var hint by remember { mutableStateOf("") }
    var sending by remember { mutableStateOf(false) }
    var busy by remember { mutableStateOf(false) }
    var done by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()

    Column(
        Modifier
            .fillMaxSize()
            .background(colors.bg)
            .navigationBarsPadding()
            .imePadding()
            .verticalScroll(rememberScrollState())
            .padding(top = 14.dp)
    ) {
        Row(Modifier.padding(start = 4.dp)) {
            BackArrow(onBack)
        }
        Column(Modifier.padding(horizontal = 24.dp)) {
            Text("SChat", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
            Text(
                "找回密码",
                color = colors.fg,
                fontFamily = MetroLight,
                fontSize = 52.sp,
                modifier = Modifier.padding(top = 2.dp, bottom = 6.dp)
            )

            if (done) {
                Text(
                    "密码已重置，用新密码登录就行。",
                    color = colors.subtle,
                    fontFamily = MetroRegular,
                    fontSize = 15.sp,
                    modifier = Modifier.padding(bottom = 22.dp)
                )
                AuthButton(text = "回登录页", enabled = true, onClick = onBack)
                Spacer(Modifier.height(20.dp))
                return@Column
            }

            Text(
                "填注册时用的邮箱，我们会发一个 6 位验证码过去。",
                color = colors.subtle,
                fontFamily = MetroRegular,
                fontSize = 15.sp,
                modifier = Modifier.padding(bottom = 22.dp)
            )

            MetroField(
                value = email,
                onValueChange = { email = it; error = "" },
                placeholder = "邮箱",
                autoFocus = true,
                imeAction = ImeAction.Next
            )
            Spacer(Modifier.height(12.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                MetroField(
                    value = code,
                    onValueChange = { code = it; error = "" },
                    placeholder = "6 位验证码",
                    modifier = Modifier.weight(1f)
                )
                Spacer(Modifier.width(12.dp))
                Text(
                    if (sending) "发送中…" else "发送验证码",
                    color = if (sending) colors.dim else colors.accent,
                    fontFamily = MetroRegular,
                    fontSize = 14.sp,
                    modifier = Modifier
                        .clickable(enabled = !sending) {
                            if (!email.contains("@")) {
                                error = "请先填写有效邮箱"
                                return@clickable
                            }
                            sending = true
                            scope.launch {
                                val (devCode, message) = HPlus.forgotPassword(email.trim())
                                sending = false
                                if (message != null) {
                                    error = message
                                } else {
                                    hint = if (devCode != null) {
                                        code = devCode
                                        "开发服务器验证码：$devCode（已自动填入）"
                                    } else {
                                        "验证码已发送，10 分钟内有效"
                                    }
                                }
                            }
                        }
                        .padding(horizontal = 4.dp, vertical = 10.dp)
                )
            }
            Spacer(Modifier.height(12.dp))
            MetroField(
                value = password,
                onValueChange = { password = it; error = "" },
                placeholder = "新密码（至少 6 位）",
                password = true,
                imeAction = ImeAction.Next
            )
            Spacer(Modifier.height(12.dp))
            MetroField(
                value = confirm,
                onValueChange = { confirm = it; error = "" },
                placeholder = "再输一次新密码",
                password = true,
                imeAction = ImeAction.Done
            )

            if (hint.isNotEmpty()) {
                Text(
                    hint,
                    color = colors.accent,
                    fontFamily = MetroRegular,
                    fontSize = 13.sp,
                    modifier = Modifier.padding(top = 10.dp)
                )
            }
            if (error.isNotEmpty()) {
                Text(
                    error,
                    color = Metro.Red,
                    fontFamily = MetroRegular,
                    fontSize = 13.sp,
                    modifier = Modifier.padding(top = 10.dp)
                )
            }

            Spacer(Modifier.height(24.dp))
            AuthButton(
                text = if (busy) "提交中…" else "重置密码",
                enabled = !busy,
                onClick = {
                    when {
                        !email.contains("@") -> error = "请填写有效邮箱"
                        code.length != 6 -> error = "验证码是 6 位数字"
                        password.length < 6 -> error = "新密码至少 6 位"
                        password != confirm -> error = "两次输入的新密码不一致"
                        else -> {
                            busy = true
                            scope.launch {
                                val (ok, message) = HPlus.resetPassword(email.trim(), code.trim(), password)
                                busy = false
                                if (ok) {
                                    error = ""
                                    hint = ""
                                    done = true
                                } else {
                                    error = message ?: "重置失败"
                                }
                            }
                        }
                    }
                }
            )

            Spacer(Modifier.height(36.dp))
            ServerLine(useDev, onToggleServer)
            Spacer(Modifier.height(20.dp))
        }
    }
}
