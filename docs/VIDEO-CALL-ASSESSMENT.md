# 视频通话 · 技术结论（2026-12-10）

**结论先说：在当前服务端上做不出真的实时视频通话。不是工作量问题，是基础设施不具备。**

这不是"没做"，是把不可能绕过的约束写清楚，并给出唯一可行的三条路。

---

## 一、三端现状（实测，不是猜）

| 端 | 有没有实时音视频 | 证据 |
|---|---|---|
| 安卓 | **0 处** | 全仓 `app/src` 搜 `webrtc\|Camera2\|AudioRecord\|peerconnection\|offer\|answer\|candidate`，命中项全部无关（UI 布局的 `candidate`、好友申请的 `answerRequest`、P2P 地址候选 `candidates`） |
| WP8.1 | **0 处** | 本次新建的客户端只有文字消息 + 占位标签 |
| 服务端 | **不具备** | 见下节 |

### 「视频」目前到底是什么

只是**文件消息**。链路：

```
ChatScreen.kt:393  filePicker = OpenDocument()        // 选任意文件，含 mp4
  → copyIntoApp → filesDir/media                       // 拷贝到私有目录
  → store.shareMedia(chatId, path, name, size, photo=false)
  → StoreMessages.kt:332  ChunkTransfer.send(File)     // 分块中转（chunk_put）
  → ChatApi.send(conv, "file", filePath=ref, ...)      // action=send, kind=file
渲染：ChatScreen.kt:1026 FileBody → 只画 📎 + 文件名 + 大小
点击：ChatScreen.kt:1084 openLocalFile → FileProvider + ACTION_VIEW 交给系统播放器
```

消息 kind 只有 `text / photo / file / voice / system` 五种，**没有 call / rtc 类型**。

---

## 二、为什么服务端做不了（它自己写在代码里）

`backend-chat-live.php` 的注释就是证据：

- **825 行**：「这台主机每请求固定 1~3 秒、**没有长连接**，传画面不可行」
- **1361 行**：「跨网络（4G、不同 WiFi）这里帮不上忙——那需要 **STUN/TURN** 打洞」

具体缺什么：

| 实时通话必需 | 这台主机 | 结论 |
|---|---|---|
| 长连接 / WebSocket（信令） | 无。纯短请求 PHP，每请求 1~3s | ❌ 做不了 SDP/ICE 交换 |
| TURN 中继 | 无 | ❌ 跨网必然失败 |
| 常驻进程 | 无 | ❌ 转不了流 |
| 带宽/流量 | 接近无限 | ✅ 唯一够用的 |
| 存储 | 很小 | ⚠️ 只能中转，不能存 |

现有的 `seed / want / wantPush / announceSeed` 打洞机制**不能复用**：
它只是「HTTP 轮询交换一次内网地址 + 客户端自建 TCP 直传」，仅限同一 WiFi 局域网，
延迟量级是秒，且只能传文件块（1 MB/块、20 分钟 TTL），不是流。

---

## 三、还试过的新站（WorkBuddy）也不行

`schat.app.workbuddy.host` 实测只实现了 4 个 action：
`version / boot / poll / recalls`。其余 18 个（chats/sync/messages/send/friends/requests/
find/hot/posts/me/blocks/remarks/search/upload/start/group/peer/seeds）全部返回
`{"error":"暂未实现：xxx","stage":1}`。它同样是短请求模型，没有 WebSocket。

---

## 四、三条真正可行的路（按代价排序）

### 路 A：第三方 RTC SDK（最快，代价最小）
用声网 Agora / 腾讯 TRTC / 网易云信 / 即构 ZEGO 之一。它们提供：
- 信令 + TURN 中继 + 混流，全部托管
- 安卓有现成 SDK；**WP8.1 没有**（这几家都不支持 WP8.1，因为 WP 平台已死）

成本：通常按分钟计费，有免费额度。工作量：安卓 3~5 天；WP8.1 **只能砍掉视频或自研**。

### 路 B：自建 TURN + 自建信令（可控，工作量大）
- 一台有公网 IP 的机器跑 `coturn`
- 信令可以继续用现有 PHP 轮询（1~3s 延迟对"呼叫振铃"可接受，对 ICE 交换太慢，
  所以信令也得换 WebSocket）
- 安卓端接 WebRTC（`org.webrtc`）
- **WP8.1 端没有任何 WebRTC 实现**，Silverlight 也不支持 → WP 端做不了

### 路 C：降级成"准实时"（能做，但不是视频通话）
复用现有 `chunk_put` 通道做**短视频消息**（按住录 3 秒 → 上传 → 对方点开播放）。
体验接近微信的"按住说话"升级为"按住录一段"。
这个**三端都能做**，工作量约 2 天，且不需要任何新基础设施。

---

## 五、给产品的实话

1. **"三端都加视频通话"这件事，在 WP8.1 上无解**——WP8.1 已于 2017 年停止支持，
   没有任何主流 RTC SDK 支持它，Silverlight 也没有 WebRTC 能力。
2. 如果一定要三端一致，只能选**路 C**（短视频消息）。
3. 如果要真视频通话，那是**安卓 + iOS/桌面**的产品决策，WP8.1 端应明确标注"不支持视频通话"。

## 六、建议决策

| 选项 | 结果 | 代价 |
|---|---|---|
| 接 Agora/TRTC，只做安卓 | 安卓有真视频通话，WP 端显示"该端不支持" | 中（需账号 + 计费） |
| 做路 C 短视频消息 | 三端一致可用，不是实时视频 | 小（2 天，无需新设施） |
| 自建 TURN + WebRTC | 安卓可用，WP 仍不可用 | 大（需服务器 + 运维） |

**在没有额外基础设施和服务端改造之前，本仓库不应宣称"支持视频通话"。**
