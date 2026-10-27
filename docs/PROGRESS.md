# 进度看板（自动推进中）

## 已完成并提交

| 提交 | 内容 |
|---|---|
| `c2980d8` | P1 infra 9 文件进子包，删 183 行死代码 `RangeDownloader` |
| `05d6cdb` | P2 12 个模型 → `core/Model.kt` |
| `7257945` | P3 `Ui.kt` 663 行 → `ui/` 六个文件 |
| `0b70a6f` | P4 12 个页面 → `feature/` |
| `8927d0a` | P5 `Data.kt` 1562 行 → `store/` 十个文件（StoreState+StoreBase+六域+门面） |
| `635f8a5` | S0 发送失败/进度/撤回不重绘（`derivedStateOf`）+ 媒体补 `client_id` |
| `29c9a13` `c10febf` | P6 `MainActivity` 732→40 + `app/{Nav,App,Shell}` + 登出清本地 |
| `370d183` | 后端群管理闭环（admin 标记/管理员放行/leave 拒群主/transfer 降级/dissolve） |
| `dc3f8ea` | 后端拉黑真拦发送 + chunk 块归属保护 |
| （已部署）| 后端 seeds 关系校验 + 全员禁言 mute_all + action 白名单修复 |

后端线上版本：`54226 B`，已验证（App 拉 6 会话、弹窗 25→31）。

## 已知权衡（决定不修，记录理由）

**`chunk_get` 无会话鉴权**：知道 32 位 blob 就能下载。但 blob 是随机 hex 不可枚举，
只能从消息 `filePath` 取到，而消息本身仅会话成员可见。要再加一层需要引入
blob→会话 映射表，收益不抵复杂度。**不修。**

## 待做

- 接线（进行中）：`ChatApi` 解析 `admin`、`setAdmin` 真调 API、`exportChats` 补五字段、
  去掉 `ownerId<=0 -> "me"` 兜底、解散改调 `dissolveGroup`、置顶排序
- 语音（进行中）：播放器 + 录制压缩 + 走 ChunkTransfer + 落 mediaDir
- 消息本地持久化 + 历史上翻分页（P0，最大缺口）
- 转发真发送、备注名/举报 UI 入口、免打扰抑制通知、消息预览开关接线
- 拉黑可撤销、媒体重试真重发、改昵称同步服务端、API21-23 通知崩溃
- 发版 Beta 1.3（versionCode 32）
