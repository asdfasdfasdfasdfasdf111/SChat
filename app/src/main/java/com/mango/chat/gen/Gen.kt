// 由 tools/gen-from-tokens.py 从 shared/ui/tokens.json 生成，不要手改。
// 定位：直译保一致（控件顺序/文案/尺寸同源），人工保编译（状态与回调由调用方传入）。
package com.mango.chat.gen

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.clickable
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.style.TextDecoration
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.mango.chat.ui.MetroField
import com.metrocompose.Metro
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme

/** tokens 里的颜色，供生成页直接用。 */
object GenTokens {
    val Bg = androidx.compose.ui.graphics.Color(0xFF000000)
    val Card = androidx.compose.ui.graphics.Color(0xFF1C1C1E)
    val Bubble = androidx.compose.ui.graphics.Color(0xFF262628)
    val Accent = androidx.compose.ui.graphics.Color(0xFF1BA1E2)
    val Text = androidx.compose.ui.graphics.Color(0xFFFFFFFF)
    val TextDim = androidx.compose.ui.graphics.Color(0xFF86868B)
    val Danger = androidx.compose.ui.graphics.Color(0xFFFF453A)
    val Success = androidx.compose.ui.graphics.Color(0xFF32D74B)
    val SurfaceSecondary = androidx.compose.ui.graphics.Color(0xFF141416)
    val BubbleOutgoing = androidx.compose.ui.graphics.Color(0xFF1BA1E2)
    val BubbleIncoming = androidx.compose.ui.graphics.Color(0xFF262628)
    val TextOnAccent = androidx.compose.ui.graphics.Color(0xFFFFFFFF)
    val Border = androidx.compose.ui.graphics.Color(0xFF2C2C2E)
    val Divider = androidx.compose.ui.graphics.Color(0xFF2C2C2E)
    val InputBg = androidx.compose.ui.graphics.Color(0xFF1C1C1E)
    val Disabled = androidx.compose.ui.graphics.Color(0xFF5A5A5E)
    val Unread = androidx.compose.ui.graphics.Color(0xFF1BA1E2)
}

/**
 * 生成页：login（登录）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenLoginScreen(
    account: String,
    onAccountChange: (String) -> Unit,
    password: String,
    onPasswordChange: (String) -> Unit,
    error: String,
    onSubmit: () -> Unit,
    onRegister: () -> Unit,
    onForgot: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("SChat", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("登录", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("用 H+ 论坛的账号登录。", color = colors.subtle, fontFamily = MetroRegular, fontSize = 15.sp, modifier = Modifier.padding(bottom = 30.dp))
        MetroField(
            value = account,
            onValueChange = onAccountChange,
            placeholder = "用户名或邮箱"
        )
        Spacer(Modifier.height(12.dp))
        MetroField(
            value = password,
            onValueChange = onPasswordChange,
            placeholder = "密码", password = true
        )
        Spacer(Modifier.height(12.dp))
        if (error.isNotEmpty()) {
            Text(error, color = Metro.Red, fontFamily = MetroRegular, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp))
        }
        Spacer(Modifier.height(24.dp))
        MetroButton("登录", filled = true) { onSubmit() }
        Spacer(Modifier.height(24.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("还没有账号？", color = colors.subtle, fontFamily = MetroRegular, fontSize = 14.sp)
            Text("注册", color = colors.accent, fontFamily = MetroRegular, fontSize = 14.sp, textDecoration = TextDecoration.Underline, modifier = Modifier.clickable { onRegister() })
            Text("忘记密码", color = colors.accent, fontFamily = MetroRegular, fontSize = 14.sp, textDecoration = TextDecoration.Underline, modifier = Modifier.clickable { onForgot() })
        }
    }
}

/**
 * 生成页：register（注册）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenRegisterScreen(
    account: String,
    onAccountChange: (String) -> Unit,
    email: String,
    onEmailChange: (String) -> Unit,
    code: String,
    onCodeChange: (String) -> Unit,
    onSendCode: () -> Unit,
    password: String,
    onPasswordChange: (String) -> Unit,
    error: String,
    onSubmit: () -> Unit,
    onLogin: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("SChat", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("注册", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("注册后就能用同一个账号登录论坛。", color = colors.subtle, fontFamily = MetroRegular, fontSize = 15.sp, modifier = Modifier.padding(bottom = 30.dp))
        MetroField(
            value = account,
            onValueChange = onAccountChange,
            placeholder = "用户名"
        )
        Spacer(Modifier.height(12.dp))
        MetroField(
            value = email,
            onValueChange = onEmailChange,
            placeholder = "邮箱"
        )
        Spacer(Modifier.height(12.dp))
        MetroField(
            value = code,
            onValueChange = onCodeChange,
            placeholder = "验证码"
        )
        Spacer(Modifier.height(12.dp))
        Spacer(Modifier.height(24.dp))
        MetroButton("发送验证码") { onSendCode() }
        MetroField(
            value = password,
            onValueChange = onPasswordChange,
            placeholder = "密码", password = true
        )
        Spacer(Modifier.height(12.dp))
        if (error.isNotEmpty()) {
            Text(error, color = Metro.Red, fontFamily = MetroRegular, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp))
        }
        Spacer(Modifier.height(24.dp))
        MetroButton("注册", filled = true) { onSubmit() }
        Spacer(Modifier.height(24.dp))
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Text("已有账号？", color = colors.subtle, fontFamily = MetroRegular, fontSize = 14.sp)
            Text("登录", color = colors.accent, fontFamily = MetroRegular, fontSize = 14.sp, textDecoration = TextDecoration.Underline, modifier = Modifier.clickable { onLogin() })
        }
    }
}

/**
 * 生成页：forgot（找回密码）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenForgotScreen(
    email: String,
    onEmailChange: (String) -> Unit,
    code: String,
    onCodeChange: (String) -> Unit,
    onSendCode: () -> Unit,
    password: String,
    onPasswordChange: (String) -> Unit,
    error: String,
    onSubmit: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("SChat", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("找回密码", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("用注册邮箱收验证码重设密码。", color = colors.subtle, fontFamily = MetroRegular, fontSize = 15.sp, modifier = Modifier.padding(bottom = 30.dp))
        MetroField(
            value = email,
            onValueChange = onEmailChange,
            placeholder = "邮箱"
        )
        Spacer(Modifier.height(12.dp))
        MetroField(
            value = code,
            onValueChange = onCodeChange,
            placeholder = "验证码"
        )
        Spacer(Modifier.height(12.dp))
        Spacer(Modifier.height(24.dp))
        MetroButton("发送验证码") { onSendCode() }
        MetroField(
            value = password,
            onValueChange = onPasswordChange,
            placeholder = "新密码", password = true
        )
        Spacer(Modifier.height(12.dp))
        if (error.isNotEmpty()) {
            Text(error, color = Metro.Red, fontFamily = MetroRegular, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp))
        }
        Spacer(Modifier.height(24.dp))
        MetroButton("重设密码", filled = true) { onSubmit() }
    }
}

/**
 * 生成页：chat_list（会话）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenChatListScreen(

) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("SChat", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("会话", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("全部已读", color = colors.subtle, fontFamily = MetroRegular, fontSize = 15.sp, modifier = Modifier.padding(bottom = 30.dp))
        Text("最近 / 公共频道 / 联系人", color = colors.fg, fontFamily = MetroLight, fontSize = 34.sp, modifier = Modifier.padding(bottom = 12.dp))
        Text("（列表：chat_list）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
    }
}

/**
 * 生成页：chat（聊天）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenChatScreen(

) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("聊天", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("（列表：chat）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
        Spacer(Modifier.height(12.dp))
        Text("输入消息", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
    }
}

/**
 * 生成页：contacts（通讯录）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenContactsScreen(

) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("联系人", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("通讯录", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("最近 / 公共频道 / 联系人", color = colors.fg, fontFamily = MetroLight, fontSize = 34.sp, modifier = Modifier.padding(bottom = 12.dp))
        Text("（列表：contacts）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
    }
}

/**
 * 生成页：new_chat（新的朋友）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenNewChatScreen(
    query: String,
    onQueryChange: (String) -> Unit,
    onSearch: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("联系人", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("新的朋友", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("按用户名或邮箱找人。", color = colors.subtle, fontFamily = MetroRegular, fontSize = 15.sp, modifier = Modifier.padding(bottom = 30.dp))
        MetroField(
            value = query,
            onValueChange = onQueryChange,
            placeholder = "用户名或邮箱"
        )
        Spacer(Modifier.height(12.dp))
        Spacer(Modifier.height(24.dp))
        MetroButton("搜索", filled = true) { onSearch() }
        Text("（列表：new_chat）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
    }
}

/**
 * 生成页：create_group（发起群聊）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenCreateGroupScreen(
    title: String,
    onTitleChange: (String) -> Unit,
    onCreate: () -> Unit,
    error: String,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("群聊", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("发起群聊", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("选人后建群。", color = colors.subtle, fontFamily = MetroRegular, fontSize = 15.sp, modifier = Modifier.padding(bottom = 30.dp))
        MetroField(
            value = title,
            onValueChange = onTitleChange,
            placeholder = "群名称"
        )
        Spacer(Modifier.height(12.dp))
        Text("（列表：members）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
        Spacer(Modifier.height(24.dp))
        MetroButton("创建", filled = true) { onCreate() }
        if (error.isNotEmpty()) {
            Text(error, color = Metro.Red, fontFamily = MetroRegular, fontSize = 13.sp, modifier = Modifier.padding(top = 10.dp))
        }
    }
}

/**
 * 生成页：requests（好友申请）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenRequestsScreen(

) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("联系人", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("好友申请", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("（列表：requests）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
    }
}

/**
 * 生成页：search（搜索）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenSearchScreen(
    query: String,
    onQueryChange: (String) -> Unit,
    onSearch: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("搜索", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("搜索", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        MetroField(
            value = query,
            onValueChange = onQueryChange,
            placeholder = "搜索消息或联系人"
        )
        Spacer(Modifier.height(12.dp))
        Spacer(Modifier.height(24.dp))
        MetroButton("搜索", filled = true) { onSearch() }
        Text("（列表：results）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
    }
}

/**
 * 生成页：forum（公共频道）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenForumScreen(
    onCompose: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("公共频道", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("公共频道", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Spacer(Modifier.height(24.dp))
        MetroButton("发动态", filled = true) { onCompose() }
        Text("（列表：posts）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
    }
}

/**
 * 生成页：post（动态详情）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenPostScreen(
    onComment: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("动态", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("动态详情", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("（列表：post）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
        Spacer(Modifier.height(12.dp))
        Text("写评论", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
        Spacer(Modifier.height(24.dp))
        MetroButton("发送", filled = true) { onComment() }
    }
}

/**
 * 生成页：me（我）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenMeScreen(
    username: String,
    onUsernameChange: (String) -> Unit,
    bio: String,
    onBioChange: (String) -> Unit,
    onSave: () -> Unit,
    onLogout: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("个人资料", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("我", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Spacer(Modifier.height(8.dp))
        Text("（头像）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
        MetroField(
            value = username,
            onValueChange = onUsernameChange,
            placeholder = "用户名"
        )
        Spacer(Modifier.height(12.dp))
        MetroField(
            value = bio,
            onValueChange = onBioChange,
            placeholder = "签名"
        )
        Spacer(Modifier.height(12.dp))
        Spacer(Modifier.height(18.dp))
        Text("头像颜色", color = colors.fg, fontFamily = MetroRegular, fontSize = 20.sp)
        Spacer(Modifier.height(8.dp))
        Text("（头像颜色）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
        Spacer(Modifier.height(24.dp))
        MetroButton("保存", filled = true) { onSave() }
        Spacer(Modifier.height(24.dp))
        MetroButton("退出登录") { onLogout() }
    }
}

/**
 * 生成页：group_info（群信息）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenGroupInfoScreen(
    title: String,
    onTitleChange: (String) -> Unit,
    announce: String,
    onAnnounceChange: (String) -> Unit,
    onSave: () -> Unit,
    onLeave: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("群聊", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("群信息", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        MetroField(
            value = title,
            onValueChange = onTitleChange,
            placeholder = "群名称"
        )
        Spacer(Modifier.height(12.dp))
        MetroField(
            value = announce,
            onValueChange = onAnnounceChange,
            placeholder = "群公告"
        )
        Spacer(Modifier.height(12.dp))
        Text("（列表：members）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
        Spacer(Modifier.height(24.dp))
        MetroButton("保存", filled = true) { onSave() }
        Spacer(Modifier.height(24.dp))
        MetroButton("退出群聊") { onLeave() }
    }
}

/**
 * 生成页：settings（设置）
 * 状态与回调全部由调用方传入 —— 生成物不持有状态，人工接入时只传参。
 */
@Composable
fun GenSettingsScreen(
    onCheckUpdate: () -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxWidth()
            .verticalScroll(rememberScrollState())
            .padding(top = 24.dp, start = 24.dp, end = 24.dp, bottom = 24.dp)
    ) {
        Text("设置", color = colors.fg, fontFamily = MetroSemilight, fontSize = 13.sp, letterSpacing = 2.sp)
        Text("设置", color = colors.fg, fontFamily = MetroLight, fontSize = 52.sp, modifier = Modifier.padding(top = 2.dp, bottom = 6.dp))
        Text("个性化 / 通知 / 黑名单 / 关于", color = colors.fg, fontFamily = MetroLight, fontSize = 34.sp, modifier = Modifier.padding(bottom = 12.dp))
        Spacer(Modifier.height(18.dp))
        Text("主题色", color = colors.fg, fontFamily = MetroRegular, fontSize = 20.sp)
        Spacer(Modifier.height(8.dp))
        Text("（头像颜色）", color = colors.subtle, fontFamily = MetroRegular, fontSize = 13.sp)
        Spacer(Modifier.height(18.dp))
        Text("通知", color = colors.fg, fontFamily = MetroRegular, fontSize = 20.sp)
        Text("新消息提醒", color = colors.fg, fontFamily = MetroRegular, fontSize = 15.sp)
        Spacer(Modifier.height(18.dp))
        Text("关于", color = colors.fg, fontFamily = MetroRegular, fontSize = 20.sp)
        Spacer(Modifier.height(24.dp))
        MetroButton("检查更新") { onCheckUpdate() }
    }
}

