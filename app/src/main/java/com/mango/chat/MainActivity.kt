package com.mango.chat

import android.content.Intent
import android.graphics.Color as AndroidColor
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.mutableStateOf
import com.mango.chat.app.MangoChat
import com.mango.chat.infra.service.ChatService

class MainActivity : ComponentActivity() {

    /** 点通知进来时要打开的那个会话；单例，onNewIntent 时刷新。 */
    private val deepLink = mutableStateOf<String?>(null)

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        deepLink.value = intent?.getStringExtra(ChatService.EXTRA_CHAT_ID)
        // Transparent bars, not the default scrim: on a black page the scrim reads as a pale strip
        // along the bottom edge, which is exactly what a full-bleed Metro page must not have.
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.auto(AndroidColor.TRANSPARENT, AndroidColor.TRANSPARENT),
            navigationBarStyle = SystemBarStyle.auto(AndroidColor.TRANSPARENT, AndroidColor.TRANSPARENT)
        )
        if (Build.VERSION.SDK_INT >= 29) {
            window.isNavigationBarContrastEnforced = false
        }
        setContent { MangoChat(deepLink) }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        intent.getStringExtra(ChatService.EXTRA_CHAT_ID)?.let { deepLink.value = it }
    }
}
