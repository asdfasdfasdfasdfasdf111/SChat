# 文件隧道：把那台 Windows 机器当文件服务器

目标机（`DESKTOP-R7I27H4`）上跑一个常驻进程，把本机的一个目录暴露成"文件服务器"，
读写都走已有的 HTTP 收发通道（`action=agent`）——不开端口、不要公网 IP、不用管理员权限。

## 语义（就是需求的原话）

| 情况 | 行为 |
| --- | --- |
| 隧道进程在跑 | 隧道可用，`put` / `get` / `ls` / `rm` 立刻生效 |
| 隧道进程不在（机器关机、休眠、被结束） | 隧道**暂时关闭**，客户端直接报「隧道没响应」，不会假装成功 |
| 隧道重新起来 | **自动恢复可用**，`keepalive.ps1` 60 秒内拉起，开机登录时也会自启 |
| 期间文件 | **一直在**（存在磁盘上），重新上线后照样能读 |
| 文件保留期 | **15 天**：启动时 + 每小时扫一次，超过 15 天自动删；也能手动 `purge` |

## 组成

| 文件 | 位置 | 作用 |
| --- | --- | --- |
| `tunnel.ps1` | 目标机 `%USERPROFILE%\Desktop` | 文件服务器本体（注册成 `DESKTOP-R7I27H4-fs`） |
| `keepalive.ps1` | 同上 | 看门狗：60 秒查一次，agent / tunnel 谁不在了就拉起来 |
| `tools/tunnel.py` | 本仓库 | 操控方命令行 |
| `HKCU\...\Run` 三个键 | 目标机注册表 | 登录即启动 agent + tunnel + keepalive（不需要管理员） |

存储目录：`%USERPROFILE%\SChatTunnel`，日志 `%TEMP%\schat-tunnel.log`。

> 为什么用注册表 Run 键而不是启动文件夹：实测 `%APPDATA%\...\Startup` **写入被拒绝**
> （安全软件保护该目录），`schtasks` 在非管理员下也报"拒绝访问"。Run 键可用。

## 协议

一条作业就是一串 JSON，塞进现有的命令队列（第一行是回执标记）：

```json
{"op":"put","name":"a.zip","b64":"<base64>","first":true}
{"op":"get","name":"a.zip","off":0,"len":1500}
{"op":"list"}
{"op":"del","name":"a.zip"}
{"op":"purge"}
{"op":"ping"}
```

- `put` 每片 2250 字节（base64 后 3000 字符，命令总长压在 4000 字节以内）；
  `first=true` 建/截断文件，其余追加。
- `get` 每次 1500 字节，返回 base64；到末尾返回 `EOF <总大小>`。
- 文件名只允许 `[A-Za-z0-9._-]{1,120}`，先 `GetFileName` 再校验，挡 `../` 穿越。

## 用法

```bash
python3 tools/tunnel.py --name DESKTOP-R7I27H4-fs ping
python3 tools/tunnel.py --name DESKTOP-R7I27H4-fs ls
python3 tools/tunnel.py --name DESKTOP-R7I27H4-fs put  ./build.zip  build.zip
python3 tools/tunnel.py --name DESKTOP-R7I27H4-fs get  build.zip ./build.zip
python3 tools/tunnel.py --name DESKTOP-R7I27H4-fs rm   build.zip
python3 tools/tunnel.py --name DESKTOP-R7I27H4-fs purge
```

隧道名可用环境变量 `SCHAT_TUNNEL` 固定下来，省得每次都打 `--name`。

## 实测（2026-10-31）

```
$ tunnel.py ping
OK host=DESKTOP-R7I27H4 files=0 bytes=0 keepdays=15 dir=C:\Users\win72\SChatTunnel

$ tunnel.py put /tmp/t6k.bin test6k.bin        # 6000 字节 / 3 片 / 16 秒
$ tunnel.py get test6k.bin /tmp/t6k.back       # 4 包 / 32 秒
$ sha256sum /tmp/t6k.bin /tmp/t6k.back
   2 × 57d4aa5f4badc51d1a1f93609a5754a86600f489e0e3c55623fd0c7a25062fdf   ← 一致

# 关掉隧道 → 客户端报「隧道没响应」；2 秒后看门狗把它拉起来
2026-10-31 16:38:27 拉起 tunnel.ps1
新进程 16:38:28 起来，test6k.bin 仍在（6000 字节）

# 保留期：造一个 20 天前的文件，purge 之后只剩新的
purge 前: test6k.bin, zz-old.bin
purged=1
purge 后: test6k.bin 6000
```

## 限制（物理限制，不是没做完）

- **吞吐**：这台主机每个请求固定 1~3 秒，所以上行约 1.4 KB/s、下行约 1.0 KB/s。
  1 MB 大概 20~30 分钟。传源码包、配置文件没问题，传视频不行。
- 文件存在**那台机器**上，不是云端。机器盘没了文件就没了。
- 没有任何鉴权：知道隧道名的人都能读能写（按需求"不需要安全的东西"）。
- 目标机必须开机且没退登录（Run 键是登录时触发）。
