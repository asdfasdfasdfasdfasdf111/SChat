# Windows Phone 端差距清单

> 由 `tools/gen-wp.py` 生成，别手改。改 Android 后重跑 `./tools/sync-all.sh`。

- Android 路由 **10** 个，WP 已实现 **10** 个
- Android 接口 **37** 个，WP 已接 **30** 个

## 还没做的页面

（无）

## 还没接的接口

`chunk_done`、`chunk_get`、`chunk_put`、`poll`、`remarks`、`seed`、`seeds`

## 明确不打算做的

- 视频消息（两端都没有）
- 表情/贴纸（两端都没有）
- 引用回复（安卓有 quote_id，WP 未接）
- 转发 / 上翻历史分页 / @提醒 / 清空聊天（安卓有，WP 未接，见 docs/AUDIT-2026-11-29.md）
- 二维码加好友、应用锁（两端都没有）
- 分块传输 / 做种（Android infra/transfer/*）——已冻结，不再往 WP 搬
