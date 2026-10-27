package com.mango.chat.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.rememberTextMeasurer
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.metrocompose.MetroLight
import com.metrocompose.MetroSemilight
import com.metrocompose.MetroTheme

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
