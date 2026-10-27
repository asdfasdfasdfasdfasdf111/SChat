package com.mango.chat.infra.prefs

import android.content.Context

/** Everything that should survive a restart and does not belong to the server. */
class LocalPrefs(context: Context) {
    private val sp = context.getSharedPreferences("schat_local", Context.MODE_PRIVATE)

    fun int(key: String, fallback: Int): Int = sp.getInt(key, fallback)
    fun bool(key: String, fallback: Boolean): Boolean = sp.getBoolean(key, fallback)
    fun string(key: String, fallback: String): String = sp.getString(key, fallback) ?: fallback

    fun putInt(key: String, value: Int) = sp.edit().putInt(key, value).apply()
    fun putBool(key: String, value: Boolean) = sp.edit().putBoolean(key, value).apply()
    fun putString(key: String, value: String) = sp.edit().putString(key, value).apply()
}
