package com.mango.chat.infra.store

import android.content.ContentValues
import android.database.sqlite.SQLiteDatabase
import com.mango.chat.core.Delivery
import com.mango.chat.core.Message
import com.mango.chat.core.MsgKind
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.io.File

/**
 * 消息本地库：`filesDir/messages.db`，一张表 + 一张游标表。
 *
 * 为什么不用 Room：这个工程现在没有任何注解处理器依赖，引 Room 要改 gradle + 加 kapt/ksp，
 * 对「线上跑着的 App」是不必要的风险。手写 SQLite 足够，表结构就一个，查询只有四条。
 *
 * 也用不到 SQLiteOpenHelper：它的构造器必须要一个 Context，而 store 层唯一能拿到 Context 的
 * 地方是 `App.rememberStore`（那行 `ChatStore(scope, File(context.filesDir, "media"))` 不在
 * 本次改动范围内）。所以这里直接 `SQLiteDatabase.openOrCreateDatabase(file)`，版本靠自己写的
 * `db.version`（PRAGMA user_version）+ `CREATE TABLE IF NOT EXISTS` 管理，语义跟 SQLiteOpenHelper
 * 的 onCreate 一致，只是不需要 Context。哪天要换成 SQLiteOpenHelper，把这个类换成
 * `MessageDB(context) : SQLiteOpenHelper` 即可，对外方法一个都不用改。
 *
 * 只存**服务端确认过的消息**（id > 0）：正在发 / 发送失败的临时消息 id 是负数，它们属于内存态，
 * 重启后应该由用户重新发，而不是冷启动时冒出来一条永远发不出去的红色气泡。
 * 同理，本地演示会话（convId = 0）不落库 —— 它们没有全局唯一的 id 空间，混进同一张表会把
 * 别的会话串起来。
 */
class MessageStore private constructor(val dbFile: File) {

    private var db: SQLiteDatabase? = null

    // ---- 建表 ------------------------------------------------------------------------------
    private fun open(): SQLiteDatabase {
        synchronized(lock) {
            db?.let { if (it.isOpen) return it }
            val opened = SQLiteDatabase.openOrCreateDatabase(dbFile, null)
            // WAL：轮询每 3 秒写一次，读写不用互相等；老版本 SQLite 也认，只是退化。
            runCatching { opened.execSQL("PRAGMA journal_mode=WAL") }
            opened.execSQL(SQL_TABLE)
            opened.execSQL(SQL_META)
            opened.execSQL(SQL_INDEX)
            if (opened.version != VERSION) opened.version = VERSION
            db = opened
            return opened
        }
    }

    // ---- 写 ---------------------------------------------------------------------------------
    /**
     * 批量 upsert（`INSERT OR REPLACE`，主键 id 天然去重）。
     * convId <= 0 或整批都是本地临时消息时什么都不做。
     */
    suspend fun save(convId: Int, list: List<Message>) = withContext(Dispatchers.IO) {
        if (convId <= 0 || list.isEmpty()) return@withContext
        val rows = list.filter { it.id > 0 }
        if (rows.isEmpty()) return@withContext
        val database = open()
        try {
            database.beginTransaction()
            for (message in rows) {
                database.insertWithOnConflict(
                    TABLE, null, values(convId, message), SQLiteDatabase.CONFLICT_REPLACE
                )
            }
            database.setTransactionSuccessful()
        } finally {
            database.endTransaction()
        }
    }

    /** 全局游标（最后一次见到的最大消息 id），只增不减。 */
    suspend fun setLastMsgId(id: Long) = withContext(Dispatchers.IO) { writeCursor(open(), id) }

    // ---- 读 ---------------------------------------------------------------------------------
    /** 某个会话最近 [limit] 条，按 id 升序（即时间正序），正好是聊天界面要的顺序。 */
    suspend fun load(convId: Int, limit: Int = 200): List<Message> = withContext(Dispatchers.IO) {
        if (convId <= 0) return@withContext emptyList()
        query(
            "SELECT $COLUMNS FROM $TABLE WHERE conv_id = ? ORDER BY id DESC LIMIT ?",
            arrayOf(convId.toString(), limit.toString()),
        )
    }

    /** 比 [beforeId] 更早的 [limit] 条（同样升序返回，方便直接插到列表头部）。 */
    suspend fun loadBefore(convId: Int, beforeId: Long, limit: Int = 50): List<Message> =
        withContext(Dispatchers.IO) {
            if (convId <= 0 || beforeId <= 0) return@withContext emptyList()
            query(
                "SELECT $COLUMNS FROM $TABLE WHERE conv_id = ? AND id < ? ORDER BY id DESC LIMIT ?",
                arrayOf(convId.toString(), beforeId.toString(), limit.toString()),
            )
        }

    /** 库里最老的这一条 id：上翻分页的 `before` 游标。没有就是 0。 */
    suspend fun firstId(convId: Int): Long = withContext(Dispatchers.IO) {
        if (convId <= 0) return@withContext 0L
        var out = 0L
        runCatching {
            open().rawQuery("SELECT MIN(id) FROM $TABLE WHERE conv_id = ?", arrayOf(convId.toString()))
                .use { c -> if (c.moveToFirst()) out = c.getLong(0) }
        }
        out
    }

    /** 库里有消息的会话 id：冷启动时用它决定要往哪些 thread 里灌历史。 */
    suspend fun convIds(limit: Int = 300): List<Int> = withContext(Dispatchers.IO) {
        val out = mutableListOf<Int>()
        runCatching {
            open().rawQuery(
                "SELECT conv_id FROM $TABLE WHERE conv_id > 0 GROUP BY conv_id ORDER BY MAX(id) DESC LIMIT ?",
                arrayOf(limit.toString()),
            ).use { c -> while (c.moveToNext()) out.add(c.getInt(0)) }
        }
        out
    }

    /** 持久化游标；库里没有记录时退回「表里最大的 id」。 */
    suspend fun lastMsgId(): Long = withContext(Dispatchers.IO) {
        val database = open()
        var out = 0L
        runCatching {
            database.rawQuery("SELECT v FROM $META WHERE k = ?", arrayOf(KEY_CURSOR)).use { c ->
                if (c.moveToFirst()) out = c.getString(0)?.toLongOrNull() ?: 0L
            }
            if (out <= 0L) {
                database.rawQuery("SELECT MAX(id) FROM $TABLE", null).use { c ->
                    if (c.moveToFirst()) out = c.getLong(0)
                }
            }
        }
        out
    }

    // ---- 清 ---------------------------------------------------------------------------------
    /**
     * 登出：把消息和游标都删掉（换账号绝对不能看到上一个人的历史）。
     * 不删库文件本身 —— 打开着的数据库被 unlink 之后，同一个进程后续的写入会掉进一个
     * 已经看不见的 inode，登出再登录就再也存不进去了。
     */
    suspend fun clear() = withContext(Dispatchers.IO) { clearNow() }

    /** 给 [com.mango.chat.app.clearAccountFootprint] 那种同步清理路径用。 */
    fun clearNow() {
        synchronized(lock) {
            runCatching {
                val database = open()
                database.beginTransaction()
                try {
                    database.delete(TABLE, null, null)
                    database.delete(META, null, null)
                    database.setTransactionSuccessful()
                } finally {
                    database.endTransaction()
                }
            }
        }
    }

    // ---- 内部 -------------------------------------------------------------------------------
    private fun query(sql: String, args: Array<String>): List<Message> {
        val out = mutableListOf<Message>()
        runCatching {
            open().rawQuery(sql, args).use { c ->
                while (c.moveToNext()) out.add(read(c))
            }
        }
        return out.reversed()   // DESC 取最近 N 条，翻回升序才是界面顺序
    }

    private fun writeCursor(database: SQLiteDatabase, id: Long) {
        if (id <= 0L) return
        var current = 0L
        runCatching {
            database.rawQuery("SELECT v FROM $META WHERE k = ?", arrayOf(KEY_CURSOR)).use { c ->
                if (c.moveToFirst()) current = c.getString(0)?.toLongOrNull() ?: 0L
            }
        }
        if (id <= current) return   // 游标只增不减：两个并发的写不能把它往回拨
        runCatching {
            database.insertWithOnConflict(
                META, null,
                ContentValues().apply {
                    put("k", KEY_CURSOR)
                    put("v", id.toString())
                },
                SQLiteDatabase.CONFLICT_REPLACE,
            )
        }
    }

    private fun values(convId: Int, m: Message) = ContentValues().apply {
        put("id", m.id)
        put("conv_id", convId)
        put("sender_id", m.senderId)
        put("kind", m.kind.name)
        put("text", m.text)
        put("day", m.day)
        put("time", m.time)
        put("delivery", m.delivery.name)
        put("path", m.path)
        put("file_name", m.fileName)
        put("file_size", m.fileSize)
        put("client_id", m.clientId)
        put("quote_id", m.quoteId)
        put("quote_text", m.quoteText)
        put("quote_who", m.quoteWho)
        put("voice_seconds", m.voiceSeconds)
        put("recalled", if (m.recalled) 1 else 0)
        put("failed", if (m.failed) 1 else 0)
        put("p2p", m.p2p)
        put("ts", System.currentTimeMillis())
    }

    private fun read(c: android.database.Cursor): Message {
        val kind = enumOr(c.getString(c.getColumnIndexOrThrow("kind")), MsgKind.Text)
        return Message(
            id = c.getLong(c.getColumnIndexOrThrow("id")),
            senderId = c.getString(c.getColumnIndexOrThrow("sender_id")) ?: "system",
            text = c.getString(c.getColumnIndexOrThrow("text")) ?: "",
            time = c.getString(c.getColumnIndexOrThrow("time")) ?: "",
            day = c.getString(c.getColumnIndexOrThrow("day")) ?: "today",
            delivery = enumOr(c.getString(c.getColumnIndexOrThrow("delivery")), Delivery.Read),
            kind = kind,
            // tint 不落库：它是画法不是数据，图片气泡的底色由 UI 在 tint == Unspecified 时自己兜底
            // （见 ChatScreen 里 `.background(if (message.tint == Color.Unspecified) 0xFF2A2A2A ...)`）。
            // 这样 infra 也不用 import 任何 Compose 类型。
            voiceSeconds = c.getInt(c.getColumnIndexOrThrow("voice_seconds")),
            path = c.getString(c.getColumnIndexOrThrow("path")) ?: "",
            p2p = c.getString(c.getColumnIndexOrThrow("p2p")) ?: "",
            clientId = c.getString(c.getColumnIndexOrThrow("client_id")) ?: "",
            quoteId = c.getLong(c.getColumnIndexOrThrow("quote_id")),
            quoteText = c.getString(c.getColumnIndexOrThrow("quote_text")) ?: "",
            quoteWho = c.getString(c.getColumnIndexOrThrow("quote_who")) ?: "",
            fileName = c.getString(c.getColumnIndexOrThrow("file_name")) ?: "",
            fileSize = c.getLong(c.getColumnIndexOrThrow("file_size")),
            recalled = c.getInt(c.getColumnIndexOrThrow("recalled")) != 0,
            failed = c.getInt(c.getColumnIndexOrThrow("failed")) != 0,
        )
    }

    private inline fun <reified T : Enum<T>> enumOr(raw: String?, fallback: T): T =
        if (raw.isNullOrBlank()) fallback
        else runCatching { enumValueOf<T>(raw) }.getOrDefault(fallback)

    companion object {
        private const val VERSION = 1
        private const val TABLE = "messages"
        private const val META = "meta"
        private const val KEY_CURSOR = "last_msg_id"

        private const val COLUMNS =
            "id, conv_id, sender_id, kind, text, day, time, delivery, path, file_name, " +
                "file_size, client_id, quote_id, quote_text, quote_who, voice_seconds, " +
                "recalled, failed, p2p, ts"

        private const val SQL_TABLE = """
            CREATE TABLE IF NOT EXISTS messages (
                id            INTEGER PRIMARY KEY NOT NULL,
                conv_id       INTEGER NOT NULL,
                sender_id     TEXT    NOT NULL,
                kind          TEXT    NOT NULL,
                text          TEXT,
                day           TEXT,
                time          TEXT,
                delivery      TEXT,
                path          TEXT,
                file_name     TEXT,
                file_size     INTEGER NOT NULL DEFAULT 0,
                client_id     TEXT,
                quote_id      INTEGER NOT NULL DEFAULT 0,
                quote_text    TEXT,
                quote_who     TEXT,
                voice_seconds INTEGER NOT NULL DEFAULT 0,
                recalled      INTEGER NOT NULL DEFAULT 0,
                failed        INTEGER NOT NULL DEFAULT 0,
                p2p           TEXT,
                ts            INTEGER NOT NULL DEFAULT 0
            )
        """

        private const val SQL_META = """
            CREATE TABLE IF NOT EXISTS meta (
                k TEXT PRIMARY KEY NOT NULL,
                v TEXT NOT NULL
            )
        """

        // 会话内按 id 取最近 N 条 / 更早 N 条都用它
        private const val SQL_INDEX =
            "CREATE INDEX IF NOT EXISTS idx_messages_conv_id ON messages (conv_id, id)"

        private val lock = Any()

        @Volatile
        private var shared: MessageStore? = null

        /**
         * 同一个库文件全进程只有一份打开的连接：登出清理（[clearNow]）和轮询写库必须是同一个
         * SQLiteDatabase，否则先打开的那份会继续往旧 inode 里写。
         */
        fun forFile(dbFile: File): MessageStore {
            synchronized(lock) {
                shared?.let { if (it.dbFile == dbFile) return it }
                return MessageStore(dbFile).also { shared = it }
            }
        }

        /** `context.filesDir/messages.db` */
        fun forFilesDir(filesDir: File): MessageStore = forFile(File(filesDir, "messages.db"))

        fun forContext(context: android.content.Context): MessageStore =
            forFilesDir(context.filesDir)
    }
}
