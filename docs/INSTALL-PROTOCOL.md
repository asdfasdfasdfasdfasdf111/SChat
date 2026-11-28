# 安装协议（Installer Protocol）

> 这份文件定义**安装程序 ↔ 服务器 ↔ 程序包**三方之间的契约。
> 谁改这里，就得同时改三处：`clients/SChat-WP/Installer/Setup.cs`（安装器）、
> `backend-chat-live.php` 的 `action=version` / `action=publish`（服务端）、
> `.github/workflows/build.yml`（打包自检）。改一处不改别处，安装就会坏。

## 0. 两个安装程序，同一份代码，同一个终点

| 产物 | 大小 | 包从哪来 | 装完住哪 | 自己留不留 |
|---|---|---|---|---|
| `SChat-Setup.exe`（离线） | ≈13 MB | **体内内嵌**（csc `/resource:…`） | `%LOCALAPPDATA%\SChat` | 不留，自删 |
| `SChat-Setup-Web.exe`（在线） | ≈22 KB | `action=version` 给的 `wpUrl` 下载 | `%LOCALAPPDATA%\SChat` | 不留，自删 |

**在线版不是"多装一个 APP"**：它只是"取包方式不同"的同一个安装程序。两个版本在装完之后
系统里都只剩下 `%LOCALAPPDATA%\SChat\SChat.exe` + 桌面快捷方式 `SChat.lnk`；
安装程序本身用 `cmd /c ping -n 3 & del` 把自己删掉。区别只有：离线版不联网也能装。

## 1. 取包接口（GET，需要过 slowAES 挑战）

```
GET https://h-plus.gt.tc/touch.php?action=version
```

挑战：第一阶段返回一段 JS（`var a=toNumbers(..)`、`b=..`、`c=..`），
用 AES-128-CBC（key=a，iv=b，数据=c，无 padding）解出 hex，写进 `__test` cookie，
再请求一次 `…&i=1` 才拿得到真 JSON。**静态文件（包本体）同样会被挑战**。

响应里安装器只认这几个字段（其余字段随便加，安装器忽略）：

| 字段 | 类型 | 含义 | 缺了怎么办 |
|---|---|---|---|
| `wpCode` | int | Windows 包版本号 | 0 视为"没有包"，报错 |
| `wpUrl` | string | 包地址（相对或绝对） | 空 → 报错"服务器没给安装包地址" |
| `wpSize` | long | 字节数，用于进度与校验 | 0 → 不校验大小（仍校验 sha） |
| `wpSha256` | string | 小写 hex，允许只要前 32 位 | 空 → 不校验 sha（**不建议**） |
| `wpMinSetup` | int | **低于这个版本号的安装程序必须拒绝安装** | 0/缺省 = 不限制 |

`wpMinSetup` 是版本协商闸门：以后包格式变了（比如改成 7z、改成多文件清单），
服务端把它抬到新安装器的版本号，老安装器就会明确报"请下载新版安装程序"，
而不是装出半个坏程序。

## 2. 包格式（发布方必须满足）

- **必须是 zip**。第一个字节必须是 `50 4B`（`PK`），否则安装器直接拒绝（防防护页把 HTML 当包）。
- 解压后，**`SChat.exe` 要么在根，要么在唯一的顶层目录里**（例如 `wp/SChat.exe`）。
  安装器会自动摊平这一层；其它布局一律视为坏包。
- 包里应包含：`SChat.exe`、`resources.pri`、`SChat.dll`、`*.xbf`、依赖 DLL、
  `runtimes/win-x64/…`。**不要**包含 `runtimes/linux-*`、`runtimes/osx-*`（纯浪费，CI 已剔除）。
- 大小与 sha256 由 `action=publish` 写进 `SChat-WP.json`，安装器按 §1 校验。

## 3. 安装语义

| 场景 | 行为 |
|---|---|
| 首次安装 | 建 `%LOCALAPPDATA%\SChat`，解包，建快捷方式，启动 |
| 重复运行 / 升级安装 | 覆盖程序文件；**不动** `%LOCALAPPDATA%\SChat\data`（用户消息库等） |
| 校验失败 | 立刻停止，**不覆盖**已有安装，界面显示原因，可点"重试" |
| 装运行时需要 UAC | 只有下载安装 .NET 8 桌面运行时 / Windows App Runtime 时会弹；用户拒绝则该步失败 |
| 装完 | 启动 `SChat.exe` → 删临时文件 → 删安装程序自身 |

安装器自身**不写注册表、不装服务、不留开机项**。卸载 = 删掉 `%LOCALAPPDATA%\SChat` 和桌面快捷方式。

## 4. 发布侧的自检（防止发坏包）

`action=publish` 在写盘前会做三件事，任一失败就 404/502 并保留旧包：

1. 从 GitHub Release 取到资产字节，非空；
2. **用 ZipArchive 打开，必须能读到根或唯一顶层目录下的 `SChat.exe`**；
3. 写盘后算 `filesize` + `sha256` 写进 `SChat-WP.json`。

CI 侧（`build.yml`）打包后也会断言 `SChat-WP.zip` 里含 `SChat.exe`，不含就红。

## 5. 升级（程序内自动更新）与安装协议的关系

程序内更新（`Updater.cs`）读的是**同一份** `action=version`，用 `wpCode` 比版本、
用 `wpUrl`+`wpSize`+`wpSha256` 下载整包校验，然后 apply.cmd 覆盖重启。
差别只有一点：**它不重新安装运行时**——运行时由安装程序保证存在。

所以三处必须同时遵守 §1 的字段语义：安装器、更新器、发布脚本。字段改名 = 三个客户端同时坏。
