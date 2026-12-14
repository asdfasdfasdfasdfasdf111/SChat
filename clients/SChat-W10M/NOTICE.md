# NOTICE

`clients/SChat-W10M/` 的工程骨架与若干 XAML/平台代码来自
**Symnok/DeltaChatW10M**（<https://github.com/Symnok/DeltaChatW10M>，GPL-2.0）。

- 原仓库完整副本原样存档在 `base-DeltaChatW10M/`（含 `LICENSE`、`README.md`）。
- 派生规则：本目录同样以 GPL-2.0 发布（见 `LICENSE`）。
- 改动：把 DeltaChat 协议层（DeltaChat.Core）整体去掉，换成 SChat 的
  HTTP 后端（`src/SChat.W10M/Core/ScApi.cs`、`Models.cs`、`Json.cs` ...），
  页面重写为 SChat 的登录 / 五个 Pivot 首页 / 聊天页。

2026-12-14
