package com.mango.chat.ui

import android.graphics.BitmapFactory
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
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.TextUnit
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroLight
import com.mango.chat.infra.net.HPlus

private val avatarCache = mutableMapOf<String, ImageBitmap>()

/**
 * A square avatar: the forum picture when there is one, otherwise the colour + initials.
 * Pictures come through the H+ challenge/cookie path, so they are fetched rather than delegated
 * to an image loader.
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
    var image by remember(path) { mutableStateOf(avatarCache[path]) }

    LaunchedEffect(path) {
        if (path.isNotBlank() && avatarCache[path] == null) {
            val bytes = HPlus.fetchBytes(path)
            if (bytes != null) {
                val bitmap = BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
                if (bitmap != null) {
                    val loaded = bitmap.asImageBitmap()
                    avatarCache[path] = loaded
                    image = loaded
                }
            }
        }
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
