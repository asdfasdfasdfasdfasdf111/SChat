# Windows Phone 端差距清单

> 由 `tools/gen-wp.py` 生成，别手改。改 Android 后重跑 `./tools/sync-all.sh`。

- Android 路由 **10** 个，WP 已实现 **10** 个
- Android 接口 **37** 个，WP 已接 **30** 个

## 还没做的页面

（无）

## 还没接的接口

`chunk_done`、`chunk_get`、`chunk_put`、`poll`、`remarks`、`seed`、`seeds`

## 明确不打算做的

- 图片裁切（Android ui/CropDialog.kt）—— Windows 端发图不裁剪
- 本地消息持久化（Android infra/store/MessageStore.kt 手写 SQLite）—— Windows 端只有 Storage 里的游标
- 系统通知（Android infra/service/ChatService.kt 前台服务）
- 自动更新（Android infra/service/Updater.kt）—— Windows 端只做到「查版本」，不下载安装
- 诊断日志（Android infra/Diag.kt）
- 分块传输 / 做种（Android infra/transfer/*）
