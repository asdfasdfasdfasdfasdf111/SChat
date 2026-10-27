package com.mango.chat.ui

import android.graphics.Bitmap
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectTransformGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.window.Dialog
import com.metrocompose.MetroButton
import com.metrocompose.MetroRegular
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroSlider
import com.metrocompose.MetroTheme
import kotlin.math.max
import kotlin.math.min

/**
 * The forum's crop step, on the phone: drag and pinch the picture inside a square, then the square
 * is exported at 512×512 and uploaded. Tapping "使用" is what commits.
 */
@Composable
fun AvatarCropDialog(
    source: Bitmap,
    onCancel: () -> Unit,
    onReady: (Bitmap) -> Unit,
) {
    val colors = MetroTheme.colors
    val density = LocalDensity.current
    val stageDp = 320.dp
    val stagePx = with(density) { stageDp.toPx() }
    val cover = remember(source, stagePx) {
        max(stagePx / source.width, stagePx / source.height)
    }

    var zoom by remember { mutableFloatStateOf(1f) }
    var offset by remember { mutableStateOf(Offset.Zero) }

    fun clamp(candidate: Offset, z: Float): Offset {
        val total = cover * z
        val maxX = ((source.width * total - stagePx) / 2f).coerceAtLeast(0f)
        val maxY = ((source.height * total - stagePx) / 2f).coerceAtLeast(0f)
        return Offset(
            candidate.x.coerceIn(-maxX, maxX),
            candidate.y.coerceIn(-maxY, maxY)
        )
    }

    LaunchedEffect(zoom) { offset = clamp(offset, zoom) }

    Dialog(onDismissRequest = onCancel) {
        Column(
            Modifier
                .background(colors.bg)
                .padding(20.dp)
        ) {
            Text(
                "裁剪头像",
                color = colors.fg,
                fontFamily = MetroSemilight,
                fontSize = 22.sp
            )
            Spacer(Modifier.height(12.dp))

            Box(
                Modifier
                    .size(stageDp)
                    .clipToBounds()
                    .background(Color.Black)
                    .pointerInput(Unit) {
                        detectTransformGestures { _, pan, gestureZoom, _ ->
                            zoom = (zoom * gestureZoom).coerceIn(1f, 4f)
                            offset = clamp(offset + pan, zoom)
                        }
                    }
            ) {
                Canvas(Modifier.fillMaxSize()) {
                    val total = cover * zoom
                    translate(stagePx / 2f + offset.x, stagePx / 2f + offset.y) {
                        scale(total, total, pivot = Offset.Zero) {
                            drawImage(
                                source.asImageBitmap(),
                                topLeft = Offset(-source.width / 2f, -source.height / 2f)
                            )
                        }
                    }
                }
                Box(Modifier.fillMaxSize().border(1.dp, colors.fg.copy(alpha = 0.45f)))
            }

            Spacer(Modifier.height(10.dp))
            MetroSlider(
                value = (zoom - 1f) / 3f,
                onValueChange = { zoom = 1f + it * 3f },
                modifier = Modifier.fillMaxWidth()
            )
            Text(
                "拖动和缩放，方框里就是头像。",
                color = colors.dim,
                fontFamily = MetroRegular,
                fontSize = 12.sp,
                modifier = Modifier.padding(top = 4.dp)
            )

            Spacer(Modifier.height(16.dp))
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                MetroButton("使用", filled = true) {
                    onReady(cropAvatar(source, cover * zoom, offset, stagePx))
                }
                MetroButton("取消", onClick = onCancel)
            }
        }
    }
}

private fun cropAvatar(src: Bitmap, total: Float, offset: Offset, stagePx: Float): Bitmap {
    val side = (stagePx / total).toInt().coerceAtLeast(1)
    val left = (src.width / 2f - (stagePx / 2f + offset.x) / total).toInt()
        .coerceIn(0, (src.width - side).coerceAtLeast(0))
    val top = (src.height / 2f - (stagePx / 2f + offset.y) / total).toInt()
        .coerceIn(0, (src.height - side).coerceAtLeast(0))
    val s = min(side, min(src.width - left, src.height - top)).coerceAtLeast(1)
    val cropped = Bitmap.createBitmap(src, left, top, s, s)
    return Bitmap.createScaledBitmap(cropped, 512, 512, true)
}
