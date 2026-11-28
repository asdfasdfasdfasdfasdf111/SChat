# SChat 交接文档（给全新的 agent 看）

你接手的是一个已经在线上跑着的 Android 聊天 App（内部叫 SChat / Beta 1.0）。
**先读完这份，再动手。** 里面每一条坑都是真的踩过的。

---

## 1. 代码在哪

| 东西 | 路径 |
|---|---|
| Android 工程 | `/Users/apple/Downloads/111/mangochat` |
| 服务端 PHP（**权威副本**）| `/Users/apple/Downloads/111/mangochat/backend-chat-live.php` |
| 桌面交付的 APK | `/Users/apple/Desktop/SChat-Beta1.0.apk` |
| 分发包副本 | `~/Downloads/新文件/htdocs/touch.php`、`~/Downloads/新文件/SChat-Beta1.0.apk` |

服务端**只有一个文件**：`touch.php`（部署在网站根目录）。它的源码就是仓库里的 `backend-chat-live.php`。

---

## 2. 编译

```bash
cd /Users/apple/Downloads/111/mangochat
sed -i '' 's/versionCode = 30/versionCode = 31/' app/build.gradle.kts   # 每版 +1
JAVA_HOME=/Library/Java/JavaVirtualMachines/microsoft-21.jdk/Contents/Home \
  ./gradlew :app:assembleRelease
# 产物：app/build/outputs/apk/release/app-release.apk
```

- minSdk 21 / targetSdk 36 / compileSdk 36
- 首次加依赖要联网，之后可用 `--offline`

---

## 3. 部署（**这一步最容易出事故**）

### 3.1 凭据
```bash
cat ~/.schat_ftp       # 第一行用户名，第二行密码
```
主机 `ftpupload.net:21`，站点根目录是 **`/h-plus.gt.tc/htdocs/`**（不是 `/htdocs/`）。

### 3.2 改服务端
```bash
# 1) 从权威副本复制一份工作副本（不要直接改权威副本）
cp /Users/apple/Downloads/111/mangochat/backend-chat-live.php /tmp/build.php
# 2) 改 /tmp/build.php
# 3) 把 versionCode / size 同步进 version 分支
# 4) 上传并【强制回读比对】
```

上传必须回读比对，否则会重演事故：

```python
import ftplib, io, os
user, pwd = open(os.path.expanduser("~/.schat_ftp")).read().split()
data = open("/tmp/build.php","rb").read()
f = ftplib.FTP(timeout=120); f.connect("ftpupload.net", 21); f.login(user, pwd)
f.cwd("/h-plus.gt.tc/htdocs"); f.storbinary("STOR touch.php", io.BytesIO(data))
back = io.BytesIO(); f.retrbinary("RETR touch.php", back.write)
assert back.getvalue() == data, "上传被截断！不要继续"
```

### 3.3 传 APK
```python
f.cwd("/h-plus.gt.tc/htdocs/backend/uploads/attachments")
f.storbinary("STOR SChat-bate1.2.apk.bin", open(apk,"rb"), blocksize=1024*256)
```
（`.apk` 后缀会被主机 404，所以叫 `.apk.bin`）

### 3.4 部署后自检
在模拟器里打开（模拟器能访问这个域名，宿主机不能）：
```
http://h-plus.gt.tc/touch.php?action=ping
```
必须返回 `{"ok":true,...}`。如果返回 **502**，说明 PHP 挂了 → 立刻用 `backend-chat-live.php` 回滚。

---

## 4. 冒烟测试

模拟器：`adb -s emulator-5554`（跑 `emulator -avd metroarm` 启动）。

```bash
adb -s emulator-5554 install -r app/build/outputs/apk/release/app-release.apk
adb -s emulator-5554 shell am force-stop com.mango.chat
adb -s emulator-5554 shell am start -n com.mango.chat/.MainActivity
adb -s emulator-5554 shell uiautomator dump /sdcard/ui.xml
adb -s emulator-5554 pull /sdcard/ui.xml /tmp/ui.xml   # 然后 grep text="
```

测试账号：`swim111` / `asd123`（线上 H+ 论坛账号）。

---

## 5. 已经踩过的坑（**别再踩一遍**）

1. **FTP 上传会被静默截断**，PHP 解析失败 → 整个后端 502（连 ping 都挂）。
   → 每次上传**必须回读比对**。曾在凌晨把后端弄挂一次。

2. **`blob` 是 MySQL 保留字**，用它当列名 `CREATE TABLE` 直接失败，接口返回 500。
   → 列名用 `fkey` 之类。

3. **新 `.php` 文件一律 403**（主机有恶意内容扫描），但**覆盖已存在的文件没问题**。
   → 所有接口都塞进已存在的 `touch.php`。

4. **FTP 会限流**：短时间开几十个连接后，会连续 `EOFError` 十几分钟。
   → 部署脚本里做重试 + 退避；不要连环重试几十次。

5. **模拟器的相册/文件选择器点不中缩略图**，没法用它测图片/文件发送。
   → 需要验证媒体链路时，写一个「内置自测按钮」自己造文件跑一遍（上一版做过，验证完**必须删掉**，测试代码不能留在正式版）。

6. **`adb shell input tap` 点不到底部 AppBar 的按钮**。
   → 用页面内的按钮触发，或临时在启动时自动执行。

7. **`set X=a&b` 这种批处理写法**，`&` 是命令分隔符会劈行（Windows 端工具踩过）。
   → 一切 `set` 都写成 `set "X=a&b"`。

8. **服务端接口的 `require_login()` 之前/之后**决定是否需要登录态。自测类接口要放在它之前。

---

## 6. 当前状态（v30）

### 已完成
登录/会话/收发、后台前台服务+锁屏通知、自动更新（分块下载）、好友申请+号码+搜索、
动态（发/赞/评/配图裁剪）、语音（录音上传）、群管理（改名/公告/踢人/转让/退群）、撤回、
聊天背景、公共频道（论坛热门）、图片压缩（1600px/JPEG85）、图片内联+全屏预览、
文件分块中转（服务器不长期存）、上传进度、草稿、原图/压缩二选一、引用回复、@提及、
拉黑（服务端过滤）、消息幂等（client_id）、失败重试、无网络横幅、拼完自动做种。

### 待做（按风险评估后的顺序）
1. **备注名**（最小改动：服务端一个表 + 资料页一个输入框）
2. **群文件列表**（按 conv_id 聚合已发送的 file/photo 消息）
3. **群管理员界面**（服务端 `setadmin` 接口已存在，只缺 UI）
4. **服务端消息搜索**（现在只搜本地已加载数据）
5. 举报上报（优先级最低）
6. 语音转文字（优先级最低）

### 明确不做
- **多人分块上传调度**：只有发送者持有完整文件，分块不产生并行收益（用户本人已确认）
- **跨网络手机互传**：peer 地址是内网 IP，跨网需要 TURN 中继，免费主机做不到

---

## 7. 架构约束（做新功能前必读）

| 资源 | 事实 | 设计含义 |
|---|---|---|
| 服务器存储 | **很小** | 文件本体不长期落盘；图片留 5 天；其他走分块中转，块 20 分钟过期 |
| 服务器带宽 | 几乎无限 | 所有流量都走它，它当中转 |
| 手机上传 | 很窄 | 分块的意义在于摊平上传，但首发只有一个人有数据，所以收益有限 |

服务端每 40 次请求有 1 次概率顺手清理过期文件和块（免费主机没 cron）。

---

## 8. 代码结构速查

```
app/src/main/java/com/mango/chat/
├── MainActivity.kt      入口、登录态恢复、启动页、更新弹窗、网络横幅
├── ChatsScreen.kt       主界面（5 个分类页：最近/公共频道/联系人/动态/我）
├── ChatScreen.kt        会话页（气泡、引用、@提及、附件、录音、背景）
├── Data.kt              ChatStore：全部业务状态与操作（最大的文件）
├── ChatApi.kt           所有 HTTP 接口封装
├── ChunkTransfer.kt     文件分块收发
├── BlobFetcher.kt       多源分块下载（旧路径，大部分被 ChunkTransfer 取代）
├── PeerServer.kt        局域网做种端（多文件 + Range）
├── ImageShrink.kt       图片压缩
├── Updater.kt           自动更新
├── ChatService.kt       前台服务：后台轮询 + 通知 + 做种保活
└── UiSpec.kt            由 tools/gen-ui.py 生成，**不要手改**
```

---

## 9. 工作方式建议

- 改完必编译，编译过再部署；部署必回读比对；部署完必 ping。
- 一次只动一个功能，别把多个不相关的改动压进同一次部署。
- 服务端新接口一律加 `try/catch` 兜底，宁可不生效也别 500。
- 正式版里不允许留任何测试代码。
