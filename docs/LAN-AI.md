# 局域网通道 · 给 AI 的操作说明

目标机（Windows）已经把这些都做好了，**不需要再动它**：

- 脚本在 `%USERPROFILE%\lan_agent.ps1`
- 已注册开机自启：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `SChatLAN`
- 监听：TCP **8730**（命令 / 文件），UDP **8731**（发现）
- 无账号、无密码；只接受私网来源（10/8、172.16-31、192.168、169.254、fe80::、回环）
- 文件默认目录：`%USERPROFILE%\SChatLAN`

## 操作方（在 mangochat 仓库根目录）

```bash
python3 tools/lan.py find                        # 列出局域网里的机器
python3 tools/lan.py "<HOST>" exec "<命令>"       # 跑 PowerShell，返回输出
python3 tools/lan.py "<HOST>" ls [目录]           # 列目录（默认 SChatLAN）
python3 tools/lan.py "<HOST>" put <本地> [远端名]  # 上传，8 连接并行
python3 tools/lan.py "<HOST>" get <远端名> [本地]  # 下载，8 连接并行
python3 tools/lan.py "<HOST>" rm <远端名>
python3 tools/lan.py                             # 不带参数：列出来选一台，进交互
```

`<HOST>` 可以是机器名（`DESKTOP-RN8TIIP`）或 IP（`192.168.1.21`）。

## 要点

- `exec` 的命令走 `powershell -EncodedCommand`，引号/中文/多行都不会坏；单条超时 **300 秒**。
- `exec` 里可以写绝对路径（想操作 `C:\Users\w\Desktop` 就直接写），`put/get` 才受 `SChatLAN` 目录限制。
- 速度和局域网带宽同量级（实测 5 MB 约 1.3~1.6 秒，3~4 MB/s）。
- **完全不经过互联网**：不消耗主机 hits，主机被停用也照样能用。
- 如果目标机重启过，什么都不用做——开机就在。查不到机器就 `find` 一次。

## 排错

| 现象 | 原因 |
| --- | --- |
| `find` 什么都没找到 | 目标机没开机 / 不在同一局域网 / lan_agent 进程被结束（重启一次即可，自启会拉起） |
| 连不上但 find 能看到 | 目标机 Windows 防火墙服务（MpsSvc）被开启了，需要放行 TCP 8730 + UDP 8731 |
