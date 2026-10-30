# R8 / ProGuard 规则
#
# 为什么需要这个文件：之前 release 构建是 `isMinifyEnabled = false`，
# 8 MB 的包里 dex 占 19.2 MB（未压缩）—— 全是没被清掉的库代码。
# 打开 R8 后 dex 会掉一大截，更新包也就能在这台慢主机上少下几 MB。
#
# 这里只写「R8 猜不到」的几条；androidx / Compose 自带 consumer rules，不用重复声明。

# ---- 入口 ----
# MainActivity 由 Manifest 声明，ChatService 由代码 import 并 startService，
# 两条路径都是直接引用，R8 会自动保留。这里显式再保一份，防止将来改成反射调用时静默失效。
-keep class com.mango.chat.MainActivity { *; }
-keep class com.mango.chat.infra.service.ChatService { *; }

# ---- metro-compose（本地 AAR，没有 consumer rules，必须自己保）----
# 它是 Jetpack Compose 库：@Composable 函数名在 Kotlin 里会做名字修饰，
# 但调用点都是直接引用，理论上能过；保整个包名是为了避免 AAR 内部
# 有被 Compose 运行时按名字查找的东西时整块被裁掉（这个 AAR 不带规则文件）。
-keep class com.metrocompose.** { *; }

# ---- 系统/库交互点 ----
# FileProvider 由 Manifest 里的 meta-data 指向 XML，不需要额外规则。
# SQLite / SharedPreferences / org.json 都是直接调用，无需规则。

# 保留行号，崩溃栈才有用（release 里也想要）
-keepattributes SourceFile,LineNumberTable
-renamesourcefileattribute SourceFile

# 不打印 R8 的「已删除」噪音
-dontnote **
