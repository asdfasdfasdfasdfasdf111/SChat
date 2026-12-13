# SChat Agent API

把「会动手的助手」做成 **OpenAI 兼容接口**。
第三方模型只负责“想”，**提示词 / 工具定义 / 工具执行**都在本机这一侧。

```
客户端(任意 OpenAI 兼容工具)  →  本服务(:7870)  →  第三方模型 API
                                    ↑ 执行工具（bash/读写文件/grep）
```

## 1. 启动

```bash
cd /Users/apple/Downloads/111/mangochat
node tools/agent-api/server.mjs
# 自检
curl -s http://127.0.0.1:7870/health
```

## 2. 配置（改 config.json，或全用环境变量）

| 字段 | 含义 |
|---|---|
| `port` | 本服务端口，默认 7870 |
| `upstream_base` | **第三方模型**的 OpenAI 兼容地址，要带 `/v1` |
| `upstream_key` | 第三方模型的 API Key |
| `model` | 第三方模型的模型名 |
| `workdir` | 工具相对路径的基准目录 |
| `max_rounds` | 单次请求最多几轮工具调用（防死循环） |
| `api_key` | 对外鉴权；留空则不校验 |

环境变量形式：`AGENT_PORT` / `AGENT_UPSTREAM_BASE` / `AGENT_UPSTREAM_KEY` /
`AGENT_MODEL` / `AGENT_WORKDIR` / `AGENT_MAX_ROUNDS` / `AGENT_API_KEY`。

**换成别家的模型**只需要改 `upstream_base` + `upstream_key` + `model`：

```json
// OpenAI
{ "upstream_base": "https://api.openai.com/v1", "upstream_key": "sk-...", "model": "gpt-4o" }

// DeepSeek
{ "upstream_base": "https://api.deepseek.com/v1", "upstream_key": "sk-...", "model": "deepseek-chat" }

// 本地 Ollama
{ "upstream_base": "http://127.0.0.1:11434/v1", "upstream_key": "ollama", "model": "qwen2.5:14b" }

// 本机 WorkBuddy 转发口（够用、便宜）
{ "upstream_base": "http://127.0.0.1:7863/v1", "upstream_key": "<wb2api 的 key>", "model": "cn:deepseek-v4-flash" }
```

**前提**：该模型必须支持 OpenAI 的 `tools` / `tool_calls` 协议。
不支持的话它会忽略工具清单，退化成普通问答（不会乱执行）。

## 3. 调用（和 OpenAI 一样）

```bash
curl -s http://127.0.0.1:7870/v1/chat/completions \
  -H 'content-type: application/json' \
  -d '{"messages":[{"role":"user","content":"看下 git log 最近 3 条"}]}'
```

Python（openai 官方 SDK）：

```python
from openai import OpenAI
c = OpenAI(base_url="http://127.0.0.1:7870/v1", api_key="任意")
print(c.chat.completions.create(
    model="schat-agent",
    messages=[{"role": "user", "content": "查一下线上 uwpCode 是多少"}],
).choices[0].message.content)
```

模型 id 固定为 `schat-agent`（`/v1/models` 会列出来）。

## 4. 工具清单

| 工具 | 作用 |
|---|---|
| `bash` | 执行 shell（可带 workdir / timeout） |
| `read_file` | 读文本（offset/limit） |
| `write_file` | 写文件（自动建目录） |
| `list_dir` | 列目录 |
| `grep` | 正则搜索 |

返回体里带一个**非标准** `agent` 字段（轮数、耗时、每步工具与输出前 2000 字），
方便排查；标准客户端会忽略它。

## 5. 安全边界（必须知道）

- 服务**只监听 127.0.0.1**，默认不对外。
- 工具在**当前用户权限**下执行，**不是沙箱**。
- 客户端自带的 `system` 提示词会被丢弃，改用本服务的纪律提示词
  （避免第三方客户端把“只聊天别动手”之类的指令带进来）。
- 需要对外暴露时，务必设置 `api_key`，并自行加反向代理与鉴权。
