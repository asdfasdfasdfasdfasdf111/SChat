package com.mango.chat.feature.profile

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.net.Uri
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroAccents
import com.metrocompose.MetroBottomInset
import com.metrocompose.MetroButton
import com.metrocompose.MetroLight
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme
import kotlinx.coroutines.launch
import java.io.ByteArrayOutputStream
import kotlin.math.max
import com.mango.chat.infra.net.HPlus
import com.mango.chat.ui.AccentSwatch
import com.mango.chat.ui.AvatarCropDialog
import com.mango.chat.ui.AvatarImage
import com.mango.chat.ui.MetroField
import com.mango.chat.ui.SubPage

/** The personal page: the account you signed in with, and the name, signature and avatar colour. */
@Composable
fun MeScreen(
    account: String,
    name: String,
    bio: String,
    avatarIndex: Int,
    avatarPath: String,
    onAvatarChanged: (String) -> Unit,
    onBack: () -> Unit,
    onSave: (String, String, Int) -> Unit,
) {
    val colors = MetroTheme.colors
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var source by remember { mutableStateOf<Bitmap?>(null) }
    var uploading by remember { mutableStateOf(false) }
    var avatarError by remember { mutableStateOf("") }
    val picker = rememberLauncherForActivityResult(ActivityResultContracts.PickVisualMedia()) { uri: Uri? ->
        if (uri != null) {
            val bitmap = loadBitmap(context, uri)
            if (bitmap != null) source = bitmap else avatarError = "图片读取失败"
        }
    }

    LaunchedEffect(Unit) {
        HPlus.me()?.let { user ->
            if (user.avatar.isNotBlank() && user.avatar != avatarPath) onAvatarChanged(user.avatar)
        }
    }

    var editName by rememberSaveable { mutableStateOf(name) }
    var editBio by rememberSaveable { mutableStateOf(bio) }
    var editAvatar by rememberSaveable { mutableIntStateOf(avatarIndex) }

    SubPage("个人资料", "我", onBack) {
        Column(
            Modifier
                .verticalScroll(rememberScrollState())
                .padding(horizontal = 24.dp)
        ) {
            Box(
                Modifier.clickable {
                    picker.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
                }
            ) {
                AvatarImage(
                    path = avatarPath,
                    initials = initialsOf(editName),
                    color = MetroAccents[editAvatar].second,
                    size = 112.dp
                )
            }
            Spacer(Modifier.height(10.dp))
            Text(
                when {
                    uploading -> "上传中…"
                    avatarPath.isNotBlank() -> "点击头像更换图片"
                    else -> "点击头像选择图片"
                },
                color = if (uploading) colors.accent else colors.dim,
                fontFamily = MetroRegular,
                fontSize = 12.sp
            )
            if (avatarError.isNotEmpty()) {
                Text(
                    avatarError,
                    color = com.metrocompose.Metro.Red,
                    fontFamily = MetroRegular,
                    fontSize = 12.sp,
                    modifier = Modifier.padding(top = 6.dp)
                )
            }
            Spacer(Modifier.height(18.dp))
            Text(
                "账号：$account",
                color = colors.dim,
                fontFamily = MetroRegular,
                fontSize = 12.sp
            )
            Spacer(Modifier.height(20.dp))

            MetroField(
                value = editName,
                onValueChange = { editName = it },
                placeholder = "昵称"
            )
            Spacer(Modifier.height(12.dp))
            MetroField(
                value = editBio,
                onValueChange = { editBio = it },
                placeholder = "签名"
            )

            Spacer(Modifier.height(24.dp))
            Text(
                "头像颜色",
                color = colors.subtle,
                fontFamily = MetroSemilight,
                fontSize = 20.sp
            )
            Spacer(Modifier.height(10.dp))
            Column {
                MetroAccents.chunked(6).forEachIndexed { rowIndex, row ->
                    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                        row.forEachIndexed { columnIndex, entry ->
                            AccentSwatch(
                                color = entry.second,
                                selected = rowIndex * 6 + columnIndex == editAvatar,
                                size = 40.dp
                            ) { editAvatar = rowIndex * 6 + columnIndex }
                        }
                        repeat(6 - row.size) { Spacer(Modifier.size(40.dp)) }
                    }
                    Spacer(Modifier.height(10.dp))
                }
            }

            Spacer(Modifier.height(18.dp))
            MetroButton(
                "保存",
                filled = true,
                onClick = {
                    onSave(editName.trim(), editBio.trim(), editAvatar)
                    onBack()
                }
            )
            Spacer(Modifier.height(20.dp))
            MetroBottomInset(24.dp)
        }
    }

    source?.let { bitmap ->
        AvatarCropDialog(
            source = bitmap,
            onCancel = { source = null },
            onReady = { cropped ->
                source = null
                uploading = true
                avatarError = ""
                scope.launch {
                    val out = ByteArrayOutputStream()
                    cropped.compress(Bitmap.CompressFormat.JPEG, 90, out)
                    val (path, message) = HPlus.uploadAvatar(out.toByteArray())
                    uploading = false
                    if (path != null) onAvatarChanged(path) else avatarError = message ?: "上传失败"
                }
            }
        )
    }
}

private fun loadBitmap(context: Context, uri: Uri): Bitmap? {
    val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
    context.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it, null, bounds) }
    var sample = 1
    while (max(bounds.outWidth, bounds.outHeight) / sample > 1600) sample *= 2
    val opts = BitmapFactory.Options().apply { inSampleSize = sample }
    return context.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it, null, opts) }
}

private fun initialsOf(name: String): String {
    val t = name.trim()
    if (t.isEmpty()) return "我"
    return if (t.first().code > 127) {
        t.take(1)
    } else {
        t.split(Regex("\\s+")).take(2).joinToString("") { it.first().uppercase() }
    }
}
