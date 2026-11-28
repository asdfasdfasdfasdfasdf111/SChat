# 远控 agent（命令级）

被控机器上跑一个 PowerShell 脚本，它主动出站轮询 `touch.php` 取命令、把结果送回来。
没有配对码、不用开端口、不需要公网 IP。

## 为什么是"命令级"而不是看桌面

这台免费 PHP 主机：每个请求固定 1.1~2.7 秒（TLS + PHP + MySQL 连接），没有长连接。
传一帧 30 KB 画面就要一个请求，一秒一帧都做不到，做成 VNC 只会让人抓狂。
所以做**命令级**：你写命令，它跑，把输出带回来。

> 真正"看画面点鼠标"是另一条路 —— 用户机器上本来就有 ToDesk。这里不重复造。

## 协议

全部塞在 `action=agent` 一个分支里（这台主机新建 `.php` 一律 403）。

地址按**机器名**算：`key = strtoupper(substr(sha1(name), 0, 8))`。
两边用同一个公式，所以谁都不用记码。8 位刚好塞进已有的
`chat_agent_pair.pair CHAR(8)`，省掉一次改表。

| op | 谁调 | 参数 | 返回 |
| --- | --- | --- | --- |
| `register` | 目标机 | `name` | `key` / `name` / `token` |
| `list` | 操控方 | — | `targets[]`（name / key / last_seen / online） |
| `push` | 操控方 | `name` + `cmd` | `id` |
| `out` | 操控方 | `name` + [`after`] | `items[]`（id / body / created_at） |
| `next` | 目标机 | `name` + `after` + `token` | `id` / `cmd`（无命令时 id=0） |
| `result` | 目标机 | `name` + `token` + `out` | `ok` |

- `push` / `out` 只要机器名 —— 操控方不需要 token。
- `next` / `result` 必须带 `register` 拿到的 token，token 不对返回 403。
  这挡的是"别人冒充目标机来领命令"，不挡"别人给目标机下命令"（按需求没有鉴权）。
- `online` = 最后心跳在 20 秒内（目标机每次 `next` 都会刷新 `last_seen`）。

## 怎么定位到"这一条命令的结果"

命令不是一问一答的事务，只能靠标记：

1. `push` 的内容是两行：`echo #519164` + 换行 + 真正的命令；
2. 目标机把第一行当回执标记，`---` 之后才是要执行的东西；
3. 回传格式 `#519164` / `exit=0` / `host=机器名` / `---` / 输出；
4. 操控方轮询 `out`，找含自己那个标记的条目。

`tools/remote.py` 的 `run()` 就是干这个的，默认等 60 秒。

## 实测

```
$ python3 tools/remote.py list
● 我的电脑   key=F8B63223  最后在线 2026-10-30 13:15:13

$ python3 tools/remote.py            # 不带参数 → 列出来选一台
在线的机器：
  1. ● 我的电脑    最后在线 2026-10-30 13:15:13
选一个（输入序号，回车退出）: 1

我的电脑> uname -s
exit=0
host=我的电脑
---
Darwin
```

## 限制

- 单条命令输出 **16 KB** 截断（`chat_agent_box.body` 是 `TEXT`）。
- 命令和结果**只留 30 分钟**，离线目标留 1 天（`register` 时顺手清）。
- 目标机必须**保持 PowerShell 窗口开着**，关了就断，没有后台驻留。
- 一次只跑一条命令，串行。没有并发、没有流式输出。
- 谁都能给在线机器下命令。要收紧就在 `action=agent` 的 `push` 分支加口令。

## 涉及文件

- `SChat-Remote/agent.ps1` —— 目标机侧。自带慢速 AES 挑战求解，纯 PowerShell 5.1，Win7 可用。
- `tools/remote.py` —— 操控方侧。`list` / `push` / `out` / `run` / `shell`，不带参数就是选择器。
- `backend-chat-live.php` 的 `action=agent` —— 服务端。
- 表：`chat_agent_pair`（机器名、token、last_seen）、`chat_agent_box`（命令与结果队列）。

## 目标机侧的常驻化（v3）

最初那版是个前台脚本，窗口一关就断。现在改成：

- **单实例**：`Global\SChatAgent_v2` 互斥体，重复启动直接退出。
  没有它会出现两个 agent 抢 token，结果两边都发不出去（踩过）。
- **开机自启**：`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\schat-agent.cmd`
  （不需要管理员权限；`schtasks` 普通权限会 `拒绝访问`）。
- **命令用 `-EncodedCommand`**：把脚本文本转 UTF-16LE base64 再交给子 powershell，
  彻底绕开引号、中文、换行在多层转义里被吃掉的问题（踩过：`"` 被吞掉导致命令解析错位）。
- **每条命令独立子进程 + 硬超时**（默认 300 秒）：超时就 `Kill`，主循环永不退出。
- **结果正文上限 1500 字**：URL 太长会被主机边缘层（openresty）拒掉，result 请求静默失败
  —— 表现是"命令执行了但收不到结果"，这个坑踩过一次。
- **临时文件名带 GUID**：`dotnet build` 这种会派生子进程的命令，父进程被超时杀掉后
  孙子进程还持有重定向文件的句柄，固定文件名会让后续每条命令都在 `ReadAllText` 抛异常。

日志：`%TEMP%\schat-agent.log`，超过 500KB 自清。
