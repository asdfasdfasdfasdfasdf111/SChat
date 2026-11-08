# 局域网直连通道（不走互联网）

原来那条通道是「目标机轮询互联网主机」，代价是每天 5 万次 hits 的上限（已经因此被封过一次）。
局域网通道把这条路彻底绕开：**不经过任何服务器，没有账号，没有密码，速度是局域网带宽**。

## 组成

| 文件 | 在哪跑 | 干什么 |
| --- | --- | --- |
| `SChat-Remote/lan_agent.ps1` | Windows 目标机 | 监听 TCP 8730，应答 UDP 8731 的发现广播 |
| `tools/lan.py` | 操控方（这台 Mac） | 广播找机器 → 连上去 → 执行命令 / 收发文件 |

## 用法

目标机（一次）：

```powershell
powershell -ExecutionPolicy Bypass -File lan_agent.ps1
```

操控方：

```bash
python3 tools/lan.py                          # 列出局域网里的机器，选一台进交互
python3 tools/lan.py find                     # 只看有哪些机器
python3 tools/lan.py "DESKTOP-R7I27H4" exec "ipconfig"
python3 tools/lan.py "DESKTOP-R7I27H4" ls
python3 tools/lan.py "DESKTOP-R7I27H4" put ./big.zip big.zip
python3 tools/lan.py "DESKTOP-R7I27H4" get big.zip ./big.zip
```

## 设计要点

- **发现**：客户端往 `255.255.255.255:8731` 发 `SChat-DISCOVER`，agent 回 `SChat-HERE <机器名> <端口>`。
  没有心跳、没有轮询，**空闲时零流量**。
- **只认私网**：`10.*` / `192.168.*` / `172.16-31.*` / `169.254.*` / `fe80::` / 回环；
  其它来源直接拒掉并记日志。公网 IP 连不进来。
- **无鉴权**：按需求，局域网里谁能连谁就能用。
- **命令**：`powershell -NonInteractive -EncodedCommand`，每条独立子进程 + 硬超时（默认 300 秒），
  所以引号、中文、换行都不会被转义搞坏。
- **文件**：`put/get` 按偏移分块，客户端开 8 条连接并行，进度和速度实时打印。
  默认落在 `%USERPROFILE%\SChatLAN`，文件名白名单挡 `../` 穿越。

## 实测（本机回环，用同协议的 Python 桩服务验证客户端）

```
$ python3 tools/lan.py find
MOCK-PC                  192.168.1.27:8730

$ python3 tools/lan.py MOCK-PC exec "echo hello-from-lan"
hello-from-lan

$ python3 tools/lan.py MOCK-PC put /tmp/lan2m.bin lan2m.bin
上传 lan2m.bin（2.0 MB，8 片，8 并发） … 20.0 MB/s
$ python3 tools/lan.py MOCK-PC get lan2m.bin /tmp/lan2m.back
下载 … 20.0 MB/s
$ sha256sum 两侧一致
```

对比一下：互联网通道 1 KB/s，这里 20 MB/s 起（回环上限），真机受局域网带宽和磁盘限制。

## 第一次跑要放行防火墙

Windows 默认挡入站。用管理员 PowerShell 执行一次：

```powershell
netsh advfirewall firewall add rule name="SChat LAN" dir=in action=allow protocol=TCP localport=8730
netsh advfirewall firewall add rule name="SChat LAN UDP" dir=in action=allow protocol=UDP localport=8731
```

## 什么时候用哪个

| 场景 | 用哪条 |
| --- | --- |
| 两台机器在同一个局域网 | **lan.py**（快、不烧 hits） |
| 人在外面，只能过互联网 | agent.ps1 + tools/remote.py（慢，注意 hits 预算） |
