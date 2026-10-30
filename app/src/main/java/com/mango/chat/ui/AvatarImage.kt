package com.mango.chat.ui

import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroLight

/**
 * 方形头像：有图就用图，没有就用配色块 + 首字母。
 *
 * 图片走 [AvatarLoader]：IO 线程解码、按显示尺寸降采样、内存 LRU + 磁盘缓存。
 * 以前这里直接在 LaunchedEffect（主线程）里 `BitmapFactory.decodeByteArray` 整张图，
 * 列表八行就是八次主线程全尺寸解码 —— 掉帧和内存都从这儿来。
 */
@Composable
fun AvatarImage(
    path: String,
    initials: String,
    color: Color,
    size: Dp,
    modifier: Modifier = Modifier,
    fontSize: TextUnit = (size.value * 0.36f).sp,
) {
    val context = LocalContext.current
    val px = with(LocalDensity.current) { size.roundToPx() }
    var image by remember(path) { mutableStateOf<ImageBitmap?>(null) }

    LaunchedEffect(path, px) {
        image = if (path.isBlank()) null else AvatarLoader.load(context, path, px)
    }

    Box(
        modifier.size(size).background(color),
        contentAlignment = Alignment.Center
    ) {
        val shown = image
        if (shown != null) {
            Image(
                bitmap = shown,
                contentDescription = null,
                contentScale = ContentScale.Crop,
                modifier = Modifier.size(size)
            )
        } else {
            Text(
                initials,
                color = Color.White,
                fontFamily = MetroLight,
                fontSize = fontSize,
                maxLines = 1
            )
        }
    }
}
