package com.mango.chat.feature.profile

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.material3.Text
import com.metrocompose.MetroRegular
import com.mango.chat.ui.ActionTile
import com.mango.chat.ui.Hairline
import kotlinx.coroutines.launch
import com.metrocompose.ListRow
import com.metrocompose.MetroAccents
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroPage
import com.metrocompose.MetroButton
import com.metrocompose.MetroPivot
import com.metrocompose.MetroTheme
import com.mango.chat.ui.AccentSwatch
import com.mango.chat.ui.Hint
import com.mango.chat.ui.SectionLabel
import com.mango.chat.ui.SubPage
import com.mango.chat.ui.ThemeTile
import com.mango.chat.ui.ToggleRow
import com.mango.chat.ui.onAccent

/** The twenty WP8 accents, named in Chinese for the picker. Same order as MetroAccents. */
private val accentNamesZh = listOf(
    "青柠", "绿色", "翠绿", "青碧", "青色", "钴蓝", "靛蓝", "紫罗兰", "粉色", "品红",
    "绯红", "红色", "橙色", "琥珀", "黄色", "棕色", "橄榄", "钢灰", "藕紫", "赭石"
)

/** Demo preferences. Local only — nothing here leaves the device. */
@Stable
class Prefs {
    var typing by mutableStateOf(true)
    var receipts by mutableStateOf(true)
    var sounds by mutableStateOf(true)
    var previews by mutableStateOf(true)
}

@Composable
fun SettingsScreen(
    prefs: Prefs,
    onBack: () -> Unit,
    accentIndex: Int,
    dark: Boolean,
    userName: String,
    onAccent: (Int) -> Unit,
    onDark: (Boolean) -> Unit,
    onReset: () -> Unit,
    onLogout: () -> Unit,
    store: com.mango.chat.store.ChatStore,
) {
    SubPage("设置", "设置", onBack) {
        MetroPivot(
            titles = listOf("个性化", "通知", "黑名单", "关于"),
            modifier = Modifier.weight(1f)
        ) { page ->
            when (page) {
                0 -> PersonalisePage(accentIndex, dark, onAccent, onDark)
                1 -> NotificationsPage(prefs)
                2 -> BlockedPage(store)
                else -> AboutPage(userName, onReset, onLogout)
            }
        }
    }
}

/** 黑名单：列出被我拉黑的人，逐个解除。以前 blockList 是死代码，拉黑后就永久失联。 */
@Composable
private fun BlockedPage(store: com.mango.chat.store.ChatStore) {
    val colors = MetroTheme.colors
    val scope = rememberCoroutineScope()
    LaunchedEffect(Unit) { store.loadBlocks() }
    val ids = store.blocked
    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
    ) {
        SectionLabel("黑名单")
        if (ids.isEmpty()) {
            Hint("还没有拉黑任何人", Modifier.padding(horizontal = 24.dp, vertical = 6.dp))
        } else {
            ids.forEach { uid ->
                Row(
                    Modifier.fillMaxWidth().padding(horizontal = 24.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Text(
                        "用户 #$uid",
                        color = colors.fg,
                        fontFamily = MetroRegular,
                        fontSize = 19.sp,
                        modifier = Modifier.weight(1f)
                    )
                    ActionTile("解除", colors.fg.copy(alpha = 0.14f)) {
                        scope.launch { store.unblock(uid) }
                    }
                }
                Hairline()
            }
        }
        Hint(
            "解除后对方可以重新给你发消息。",
            Modifier.padding(horizontal = 24.dp, vertical = 8.dp)
        )
    }
}

@Composable
private fun PersonalisePage(
    accentIndex: Int,
    dark: Boolean,
    onAccent: (Int) -> Unit,
    onDark: (Boolean) -> Unit,
) {
    val colors = MetroTheme.colors
    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
    ) {
        SectionLabel("背景")
        Row(
            Modifier.fillMaxWidth().padding(horizontal = 24.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp)
        ) {
            ThemeTile(
                label = "深色",
                pageColor = Color.Black,
                ink = Color.White,
                selected = dark,
                modifier = Modifier.weight(1f)
            ) { onDark(true) }
            ThemeTile(
                label = "浅色",
                pageColor = Color.White,
                ink = Color.Black,
                selected = !dark,
                modifier = Modifier.weight(1f)
            ) { onDark(false) }
        }

        SectionLabel("主题色")
        AccentGrid(accentIndex, onAccent)
        androidx.compose.material3.Text(
            accentNamesZh.getOrElse(accentIndex) { MetroAccents[accentIndex].first },
            color = colors.accent,
            fontFamily = com.metrocompose.MetroSemilight,
            fontSize = 15.sp,
            modifier = Modifier.padding(start = 24.dp, top = 4.dp)
        )

        Spacer(Modifier.height(22.dp))
        Hint(
            "主题色会染到磁贴、气泡、未读数和发送键上，并且是渐变过去，不是硬切。",
            Modifier.padding(horizontal = 24.dp)
        )
        Spacer(Modifier.height(20.dp))
        MetroBottomInset(16.dp)
    }
}

@Composable
private fun AccentGrid(selected: Int, onSelect: (Int) -> Unit) {
    Column(Modifier.padding(horizontal = 24.dp)) {
        MetroAccents.chunked(6).forEachIndexed { rowIndex, row ->
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                row.forEachIndexed { columnIndex, entry ->
                    AccentSwatch(
                        color = entry.second,
                        selected = rowIndex * 6 + columnIndex == selected,
                        size = 44.dp
                    ) { onSelect(rowIndex * 6 + columnIndex) }
                }
                repeat(6 - row.size) { Spacer(Modifier.size(44.dp)) }
            }
            Spacer(Modifier.height(10.dp))
        }
    }
}

@Composable
private fun NotificationsPage(prefs: Prefs) {
    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
    ) {
        ToggleRow("输入状态提示", prefs.typing) { prefs.typing = it }
        ToggleRow("已读回执", prefs.receipts) { prefs.receipts = it }
        ToggleRow("消息提示音", prefs.sounds) { prefs.sounds = it }
        ToggleRow("消息预览", prefs.previews) { prefs.previews = it }
        Spacer(Modifier.height(14.dp))
        Hint(
            "只影响这个演示。所有会话都在本机：没有账号、没有服务器、不用登录。",
            Modifier.padding(horizontal = 24.dp)
        )
        Spacer(Modifier.height(20.dp))
        MetroBottomInset(16.dp)
    }
}

@Composable
private fun AboutPage(userName: String, onReset: () -> Unit, onLogout: () -> Unit) {
    Column(
        Modifier
            .fillMaxSize()
            .verticalScroll(rememberScrollState())
    ) {
        Spacer(Modifier.height(6.dp))
        // 诊断日志：出现「看不到会话 / 名字不对」这类问题时，用户点这里把本地现场传上来
    val diagScope = rememberCoroutineScope()
    var diagMsg by remember { mutableStateOf("") }
    ListRow("诊断日志", if (diagMsg.isBlank()) "点这里上传，帮我们定位问题" else diagMsg) {
        diagScope.launch {
            diagMsg = "上传中…"
            val ok = com.mango.chat.infra.net.ChatApi.uploadLog(
                com.mango.chat.infra.Diag.dump(),
                "用户在设置页手动上传"
            )
            diagMsg = if (ok) "已上传，感谢反馈" else "上传失败，检查网络后重试"
        }
    }
    ListRow("账号", userName.ifBlank { "演示账号" })
        ListRow("版本", "1.0 · 2026")
        ListRow("设计语言", "metro — windows phone 8")
        ListRow("技术栈", "MangoTile for Jetpack Compose")
        ListRow("字体", "selawik")
        Spacer(Modifier.height(22.dp))
        MetroButton(
            "重置演示",
            modifier = Modifier.padding(horizontal = 24.dp),
            onClick = onReset
        )
        Spacer(Modifier.height(10.dp))
        MetroButton(
            "退出登录",
            modifier = Modifier.padding(horizontal = 24.dp),
            onClick = onLogout
        )
        Spacer(Modifier.height(16.dp))
        Hint(
            "一个纯前端练习：十二个会话、模拟回复、不联网。长按会话可置顶，长按消息可复制或删除，向下拖联系人卡片可收起。",
            Modifier.padding(horizontal = 24.dp)
        )
        Spacer(Modifier.height(20.dp))
        MetroBottomInset(16.dp)
    }
}
