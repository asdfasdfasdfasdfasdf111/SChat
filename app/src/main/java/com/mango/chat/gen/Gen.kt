// 由 tools/transpile-both.py 从 shared/ui/tokens.json 生成，不要手改。
package com.mango.chat.gen

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp

object GenTokens {
    val Bg = Color(0xFF000000)
    val Card = Color(0xFF1C1C1E)
    val Bubble = Color(0xFF262628)
    val Accent = Color(0xFF1BA1E2)
    val Text = Color(0xFFFFFFFF)
    val TextDim = Color(0xFF86868B)
    val Danger = Color(0xFFFF453A)
    val Success = Color(0xFF32D74B)
    const val TitleXl = 64
    const val Title = 48
    const val Headline = 34
    const val Body = 20
    const val Caption = 13
    const val Micro = 12
    val RadiusCard: Dp = 14.dp
    val Avatar: Dp = 48.dp
}

@Composable
fun GenTitle(text: String) {
    Text(text, color = GenTokens.Text, fontSize = GenTokens.Headline.sp,
         modifier = Modifier.padding(start = 18.dp, end = 18.dp, top = 24.dp, bottom = 6.dp))
}

@Composable
fun GenDim(text: String) {
    Text(text, color = GenTokens.TextDim, fontSize = GenTokens.Micro.sp,
         modifier = Modifier.padding(horizontal = 18.dp, vertical = 2.dp))
}

@Composable
fun GenCard(content: @Composable () -> Unit) {
    androidx.compose.foundation.layout.Box(
        Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 4.dp)
            .background(GenTokens.Card, RoundedCornerShape(GenTokens.RadiusCard))
            .padding(horizontal = 14.dp, vertical = 12.dp)
    ) { content() }
}

@Composable
fun GenCircle(initial: String, size: Dp = GenTokens.Avatar) {
    androidx.compose.foundation.layout.Box(
        Modifier.size(size).background(GenTokens.Accent, CircleShape),
        contentAlignment = Alignment.Center
    ) { Text(if (initial.isEmpty()) "?" else initial, color = GenTokens.Text, fontSize = 17.sp) }
}

@Composable
fun GenListRow(initial: String, title: String, sub: String, onClick: (() -> Unit)? = null) {
    val row: @Composable () -> Unit = {
        Row(
            Modifier.fillMaxWidth().padding(14.dp, 12.dp),
            verticalAlignment = Alignment.CenterVertically
        ) {
            GenCircle(initial)
            Column(Modifier.padding(start = 10.dp)) {
                Text(title, color = GenTokens.Text, fontSize = GenTokens.Body.sp)
                if (sub.isNotEmpty()) Text(sub, color = GenTokens.TextDim, fontSize = GenTokens.Micro.sp)
            }
        }
    }
    if (onClick != null) {
        androidx.compose.foundation.layout.Box(Modifier.clickable { onClick() }) { row() }
    } else row()
}

/** 生成页：login（form） */
@Composable
fun GenLoginScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("登录")
        GenDim("账号")
        GenCard { BasicTextField(value = "", onValueChange = {}, textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }
        GenDim("密码")
        GenCard { BasicTextField(value = "", onValueChange = {}, textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }
        GenCard { Text("登录", color = GenTokens.Text, fontSize = GenTokens.Body.sp) }
    }
}

/** 生成页：register（form） */
@Composable
fun GenRegisterScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("注册")
        GenDim("账号")
        GenCard { BasicTextField(value = "", onValueChange = {}, textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }
        GenDim("密码")
        GenCard { BasicTextField(value = "", onValueChange = {}, textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }
        GenCard { Text("register", color = GenTokens.Text, fontSize = GenTokens.Body.sp) }
    }
}

/** 生成页：forgot（form） */
@Composable
fun GenForgotScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("找回密码")
        GenDim("账号")
        GenCard { BasicTextField(value = "", onValueChange = {}, textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }
        GenCard { Text("发送", color = GenTokens.Text, fontSize = GenTokens.Body.sp) }
    }
}

/** 生成页：chat_list（list） */
@Composable
fun GenChatListScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("会话")
        GenDim("（列表：chat_list）")
        GenListRow("A", "示例条目", "由生成器产出的行结构")
    }
}

/** 生成页：chat（list） */
@Composable
fun GenChatScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("聊天")
        GenDim("（列表：chat）")
        GenListRow("A", "示例条目", "由生成器产出的行结构")
    }
}

/** 生成页：contacts（list） */
@Composable
fun GenContactsScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("通讯录")
        GenDim("（列表：contacts）")
        GenListRow("A", "示例条目", "由生成器产出的行结构")
    }
}

/** 生成页：new_chat（form） */
@Composable
fun GenNewChatScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("新的朋友")
        GenDim("账号")
        GenCard { BasicTextField(value = "", onValueChange = {}, textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }
        GenCard { Text("search", color = GenTokens.Text, fontSize = GenTokens.Body.sp) }
    }
}

/** 生成页：create_group（form） */
@Composable
fun GenCreateGroupScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("发起群聊")
        GenDim("账号")
        GenCard { BasicTextField(value = "", onValueChange = {}, textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }
        GenCard { Text("create", color = GenTokens.Text, fontSize = GenTokens.Body.sp) }
    }
}

/** 生成页：requests（list） */
@Composable
fun GenRequestsScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("好友申请")
        GenDim("（列表：requests）")
        GenListRow("A", "示例条目", "由生成器产出的行结构")
    }
}

/** 生成页：search（form） */
@Composable
fun GenSearchScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("搜索")
        GenDim("账号")
        GenCard { BasicTextField(value = "", onValueChange = {}, textStyle = TextStyle(color = GenTokens.Text, fontSize = GenTokens.Body.sp)) }
        GenCard { Text("search", color = GenTokens.Text, fontSize = GenTokens.Body.sp) }
    }
}

/** 生成页：forum（list） */
@Composable
fun GenForumScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("公共频道")
        GenDim("（列表：forum）")
        GenListRow("A", "示例条目", "由生成器产出的行结构")
    }
}

/** 生成页：post（list） */
@Composable
fun GenPostScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("动态详情")
        GenDim("（列表：post）")
        GenListRow("A", "示例条目", "由生成器产出的行结构")
    }
}

/** 生成页：me（profile） */
@Composable
fun GenMeScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("我")
        GenListRow("·", "profile", "")
    }
}

/** 生成页：group_info（profile） */
@Composable
fun GenGroupInfoScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("群信息")
        GenListRow("·", "profile", "")
    }
}

/** 生成页：settings（profile） */
@Composable
fun GenSettingsScreen() {
    Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState())) {
        GenTitle("设置")
        GenListRow("·", "profile", "")
    }
}

