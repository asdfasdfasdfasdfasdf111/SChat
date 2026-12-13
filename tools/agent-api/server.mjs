/**
 * SChat Agent API —— 把「会动手的助手」做成 OpenAI 兼容接口。
 *
 * 对外：POST /v1/chat/completions（非流式）、GET /v1/models
 * 对内：把请求转给**你配置的第三方模型 API**，并把工具清单/调用协议一起发过去；
 *       模型要调工具时，由本进程在**本机**执行，再把结果回灌，循环到模型给最终答复。
 *
 * 关键点：提示词、工具定义、工具执行权限都在这一侧；
 * 第三方只负责"想"，不负责"做"，也不需要它有工具能力。
 *
 * 启动：node tools/agent-api/server.mjs
 * 配置：tools/agent-api/config.json（或环境变量 AGENT_*）
 */
import http from 'node:http'
import fs from 'node:fs'
import path from 'node:path'
import { execFile } from 'node:child_process'

const HERE = path.dirname(new URL(import.meta.url).pathname)
const CFG_PATH = process.env.AGENT_CONFIG || path.join(HERE, 'config.json')

const DEFAULTS = {
  port: 7870,
  // 第三方模型端点（OpenAI 兼容）
  upstream_base: 'http://127.0.0.1:7863/v1',
  upstream_key: '',
  model: 'cn:glm-5.3-flash',
  // 单次请求内最多几轮工具调用，防止死循环
  max_rounds: 12,
  // 工具执行超时
  tool_timeout_ms: 120000,
  // 工作目录（工具的相对路径基于此）
  workdir: process.env.HOME,
  // 单条工具结果最多回灌多少字符
  max_tool_output: 12000,
  // 对外鉴权：客户端要带的 key（留空不校验）
  api_key: '',
}

function loadCfg() {
  let file = {}
  try { file = JSON.parse(fs.readFileSync(CFG_PATH, 'utf8')) } catch { /* 没有配置文件就用默认 */ }
  const cfg = { ...DEFAULTS, ...file }
  for (const k of Object.keys(DEFAULTS)) {
    const env = process.env['AGENT_' + k.toUpperCase()]
    if (env !== undefined && env !== '') cfg[k] = typeof DEFAULTS[k] === 'number' ? Number(env) : env
  }
  return cfg
}

const SYSTEM_PROMPT = `你是一个会动手的工程助手，运行在用户的 Mac 上，可以通过工具真实执行命令和读写文件。

工作方式（必须遵守）：
1. 需要事实时先用工具取证，不要凭记忆猜。
2. 改代码前先读相关源码，能说清"为什么"再改；只调参数/掩盖症状属于打补丁，要避免。
3. 删除或覆盖任何文件前，先说明要删什么、为什么，等用户确认。
4. 每次回复要给出：做了什么、证据（命令输出/文件差异）、下一步。
5. 输出简洁，用中文。`

// ---------------- 工具定义（发给第三方模型的工具清单） ----------------
const TOOLS = [
  {
    type: 'function',
    function: {
      name: 'bash',
      description: '在本机执行 shell 命令并返回 stdout/stderr。用于查看文件、跑构建、部署、curl 等。',
      parameters: {
        type: 'object',
        properties: {
          command: { type: 'string', description: '要执行的命令（bash -c）' },
          workdir: { type: 'string', description: '工作目录，可选，默认用配置的 workdir' },
          timeout_ms: { type: 'number', description: '超时毫秒，可选' },
        },
        required: ['command'],
      },
    },
  },
  {
    type: 'function',
    function: {
      name: 'read_file',
      description: '读取文本文件，返回内容（可指定起始行与行数）。',
      parameters: {
        type: 'object',
        properties: {
          path: { type: 'string' },
          offset: { type: 'number', description: '起始行，1 起' },
          limit: { type: 'number', description: '最多读多少行，默认 400' },
        },
        required: ['path'],
      },
    },
  },
  {
    type: 'function',
    function: {
      name: 'write_file',
      description: '写入/覆盖文本文件（会自动创建父目录）。',
      parameters: {
        type: 'object',
        properties: { path: { type: 'string' }, content: { type: 'string' } },
        required: ['path', 'content'],
      },
    },
  },
  {
    type: 'function',
    function: {
      name: 'list_dir',
      description: '列目录内容（名称、类型、大小）。',
      parameters: {
        type: 'object',
        properties: { path: { type: 'string' } },
        required: ['path'],
      },
    },
  },
  {
    type: 'function',
    function: {
      name: 'grep',
      description: '在文件或目录里用正则搜索，返回命中的 文件:行号:内容。',
      parameters: {
        type: 'object',
        properties: {
          pattern: { type: 'string' },
          path: { type: 'string' },
          include: { type: 'string', description: '文件名通配，如 *.kt' },
        },
        required: ['pattern', 'path'],
      },
    },
  },
]

const clip = (s, n) => (s.length > n ? s.slice(0, n) + `\n…(截断，共 ${s.length} 字符)` : s)
const resolve = (cfg, p) => (path.isAbsolute(p) ? p : path.join(cfg.workdir, p))

function runBash(cfg, args) {
  return new Promise((ok) => {
    const t = Math.min(Number(args.timeout_ms) || cfg.tool_timeout_ms, 600000)
    const child = execFile('bash', ['-lc', String(args.command)], {
      cwd: args.workdir ? resolve(cfg, args.workdir) : cfg.workdir,
      timeout: t,
      maxBuffer: 8 * 1024 * 1024,
      env: process.env,
    }, (err, stdout, stderr) => {
      const code = err && typeof err.code === 'number' ? err.code : (err ? 1 : 0)
      const out = `exit=${code}\n--- stdout ---\n${stdout || ''}\n--- stderr ---\n${stderr || ''}`
      ok(clip(out, cfg.max_tool_output))
    })
    child.on('error', (e) => ok('exec error: ' + e.message))
  })
}

async function execTool(cfg, name, args, log) {
  try {
    if (name === 'bash') return await runBash(cfg, args)
    if (name === 'read_file') {
      const p = resolve(cfg, args.path)
      const lines = fs.readFileSync(p, 'utf8').split('\n')
      const off = Math.max(1, Number(args.offset) || 1)
      const lim = Math.max(1, Number(args.limit) || 400)
      return clip(lines.slice(off - 1, off - 1 + lim).join('\n'), cfg.max_tool_output)
    }
    if (name === 'write_file') {
      const p = resolve(cfg, args.path)
      fs.mkdirSync(path.dirname(p), { recursive: true })
      fs.writeFileSync(p, String(args.content ?? ''), 'utf8')
      return 'ok: wrote ' + p + ' (' + Buffer.byteLength(String(args.content ?? '')) + ' bytes)'
    }
    if (name === 'list_dir') {
      const p = resolve(cfg, args.path)
      const items = fs.readdirSync(p, { withFileTypes: true }).slice(0, 400).map((d) => {
        let size = ''
        try { size = d.isFile() ? fs.statSync(path.join(p, d.name)).size : '' } catch {}
        return `${d.isDirectory() ? 'd' : '-'} ${d.name} ${size}`
      })
      return clip(items.join('\n'), cfg.max_tool_output)
    }
    if (name === 'grep') {
      const inc = args.include ? `--include=${JSON.stringify(args.include)}` : ''
      return await runBash(cfg, { command: `grep -rnI ${inc} -- ${JSON.stringify(args.pattern)} ${JSON.stringify(resolve(cfg, args.path))} | head -200` })
    }
    return 'unknown tool: ' + name
  } catch (e) {
    return 'tool error: ' + e.message
  }
}

async function callUpstream(cfg, messages, tools) {
  const body = { model: cfg.model, messages, temperature: 0.2 }
  if (tools && tools.length) { body.tools = tools; body.tool_choice = 'auto' }
  const r = await fetch(cfg.upstream_base.replace(/\/$/, '') + '/chat/completions', {
    method: 'POST',
    headers: {
      'content-type': 'application/json',
      ...(cfg.upstream_key ? { authorization: 'Bearer ' + cfg.upstream_key } : {}),
    },
    body: JSON.stringify(body),
  })
  const text = await r.text()
  if (!r.ok) throw new Error(`上游 ${r.status}: ${text.slice(0, 300)}`)
  return JSON.parse(text)
}

/** 一轮完整 agent 循环：模型想调工具就一直执行，直到给出最终文本 */
async function runAgent(cfg, userMessages, log) {
  const messages = [{ role: 'system', content: SYSTEM_PROMPT }, ...userMessages]
  const trace = []
  for (let round = 0; round < cfg.max_rounds; round++) {
    const resp = await callUpstream(cfg, messages, TOOLS)
    const msg = resp.choices?.[0]?.message
    if (!msg) throw new Error('上游未返回 choices[0].message')
    const calls = msg.tool_calls || []
    if (!calls.length) {
      return { content: msg.content || '', trace, rounds: round + 1 }
    }
    messages.push({ role: 'assistant', content: msg.content || '', tool_calls: calls })
    for (const c of calls) {
      let args = {}
      try { args = JSON.parse(c.function?.arguments || '{}') } catch { args = {} }
      log(`tool ${c.function?.name} ${JSON.stringify(args).slice(0, 200)}`)
      const out = await execTool(cfg, c.function?.name, args, log)
      trace.push({ tool: c.function?.name, args, output: out.slice(0, 2000) })
      messages.push({ role: 'tool', tool_call_id: c.id, content: out })
    }
  }
  return { content: '（达到最大工具轮数上限，未得到最终答复）', trace, rounds: cfg.max_rounds }
}

const cfg = loadCfg()
const log = (m) => console.error('[agent] ' + m)

const server = http.createServer(async (req, res) => {
  const send = (code, obj) => {
    res.writeHead(code, { 'content-type': 'application/json; charset=utf-8' })
    res.end(JSON.stringify(obj))
  }
  if (req.method === 'GET' && req.url.startsWith('/v1/models')) {
    return send(200, { object: 'list', data: [{ id: 'schat-agent', object: 'model', owned_by: 'local' }] })
  }
  if (req.method === 'GET' && (req.url === '/' || req.url.startsWith('/health'))) {
    return send(200, { ok: true, model: cfg.model, upstream: cfg.upstream_base, workdir: cfg.workdir })
  }
  if (req.method !== 'POST' || !req.url.startsWith('/v1/chat/completions')) {
    return send(404, { error: { message: 'not found' } })
  }
  if (cfg.api_key) {
    const got = (req.headers.authorization || '').replace(/^Bearer\s+/i, '')
    if (got !== cfg.api_key) return send(401, { error: { message: 'invalid api key' } })
  }
  let raw = ''
  for await (const chunk of req) raw += chunk
  let payload
  try { payload = JSON.parse(raw) } catch { return send(400, { error: { message: 'bad json' } }) }

  const msgs = Array.isArray(payload.messages) ? payload.messages : []
  // 客户端自带的 system 提示词会与本服务的纪律冲突，这里丢弃，只保留对话消息
  const userMsgs = msgs.filter((m) => m.role !== 'system')
  try {
    const t0 = Date.now()
    const out = await runAgent(cfg, userMsgs, log)
    const usage = { prompt_tokens: 0, completion_tokens: 0, total_tokens: 0 }
    return send(200, {
      id: 'chatcmpl-' + Date.now(),
      object: 'chat.completion',
      created: Math.floor(Date.now() / 1000),
      model: 'schat-agent',
      choices: [{ index: 0, message: { role: 'assistant', content: out.content }, finish_reason: 'stop' }],
      usage,
      // 调试信息（非标准字段，客户端会忽略）
      agent: { rounds: out.rounds, elapsed_ms: Date.now() - t0, trace: out.trace },
    })
  } catch (e) {
    log('FAIL ' + e.message)
    return send(502, { error: { message: String(e.message || e) } })
  }
})

server.listen(cfg.port, '127.0.0.1', () => {
  log(`listening http://127.0.0.1:${cfg.port}  model=${cfg.model}  upstream=${cfg.upstream_base}`)
  log(`workdir=${cfg.workdir}  max_rounds=${cfg.max_rounds}`)
})
