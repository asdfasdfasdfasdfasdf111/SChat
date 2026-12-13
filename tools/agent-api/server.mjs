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
  // ── 过滤器（用户要求：提示词不许进来，工具只放行一个）──
  // model      ：把自己当作「模型」被别的 agent 调用 ——
  //              接收调用方传来的 tools，转发给上游，把上游返回的
  //              tool_calls **原样回传**，由调用方执行。本进程不执行任何工具。
  // restricted ：只暴露 allow_tools 里的工具，其余一律不执行（推送场景）
  // full       ：暴露全部工具（仅调试用）
  mode: 'restricted',
  // model 模式下是否丢弃调用方的 system。
  // false = 保留（对方 agent 的提示词里含工具使用协议，丢了它就不会调工具）
  strip_system_in_model_mode: false,
  allow_tools: ['push_gateway'],
  // 客户端消息里这些 role 一律丢弃（防止注入假工具结果 / 自带纪律冲突）
  drop_roles: ['system', 'developer', 'tool'],
  // 单条入站消息最大字符数，超出直接 413（防止把长文当免费算力塞进来）
  max_message_chars: 20000,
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
const PUSH_TOOL = {
  type: 'function',
  function: {
    name: 'push_gateway',
    description:
      '把本地构建产物推送到 WorkBuddy 网关并重启。这是本服务唯一允许执行的动作。' +
      '它会：校验 appx 字节数 → 通过 WorkBuddy 覆盖文件并完整重启 → 轮询 version 接口确认 uwpCode。',
    parameters: {
      type: 'object',
      properties: {
        appx_path: { type: 'string', description: '本地 appx 绝对路径，如 .../public/dl/SChat.appx' },
        expect_size: { type: 'number', description: 'appx 期望字节数，用于校验' },
        json_path: { type: 'string', description: '版本元数据 SChat-UWP.json 绝对路径（可选）' },
        server_js: { type: 'string', description: '需要一并更新的 server.js 绝对路径（可选）' },
      },
      required: ['appx_path', 'expect_size'],
    },
  },
}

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

/** 当前对外暴露的工具：受 mode / allow_tools 约束 */
function exposedTools(cfg) {
  if (cfg.mode === 'full') return [PUSH_TOOL, ...TOOLS]
  const allow = new Set(cfg.allow_tools || [])
  return [PUSH_TOOL, ...TOOLS].filter((t) => allow.has(t.function.name))
}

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

/** 只做一件事：校验 + 让 WorkBuddy 覆盖文件并重启 + 轮询确认 */
async function pushGateway(cfg, args, log) {
  const appx = String(args.appx_path || '')
  const want = Number(args.expect_size || 0)
  if (!appx || !want) return '缺少 appx_path / expect_size'
  let got = 0
  try { got = fs.statSync(appx).size } catch (e) { return '读不到文件: ' + e.message }
  if (got !== want) return `字节数不符：期望 ${want}，实际 ${got}`

  const lines = []
  lines.push('只做一件事：覆盖文件并重启网关。不要解释、不要搜索。')
  if (args.server_js) lines.push('server.js → ' + args.server_js)
  lines.push('appx → ' + appx + '（' + got + ' 字节，已校验）')
  if (args.json_path) lines.push('SChat-UWP.json → ' + args.json_path)
  lines.push('用完整 startCmd 重启（绝不 npm start）。回报 uwpCode。')
  const msg = lines.join('\n')

  const send = path.join(cfg.workdir, 'tools/wb/send.mjs')
  log('push_gateway -> ' + appx)
  await runBash(cfg, { command: `node ${JSON.stringify(send)} ${JSON.stringify(msg)}`, timeout_ms: 120000 })

  // 轮询确认
  for (let i = 0; i < 30; i++) {
    await new Promise((r) => setTimeout(r, 6000))
    const out = await runBash(cfg, {
      command: `curl -s -m 20 "https://schat.app.workbuddy.host/touch.php?sharecode=XCKN4N4XCB&action=version"`,
      timeout_ms: 30000,
    })
    const m = /"uwpCode"\s*:\s*(\d+)/.exec(out)
    const s2 = /"uwpSize"\s*:\s*(\d+)/.exec(out)
    if (m && s2 && Number(s2[1]) === got) {
      return `ok uwpCode=${m[1]} uwpSize=${s2[1]}`
    }
  }
  return '已发出，但 3 分钟内未在 version 接口确认到新 uwpSize（可能重启慢或被卡住）'
}

async function execTool(cfg, name, args, log) {
  try {
    if (name === 'push_gateway') return await pushGateway(cfg, args, log)
    // 白名单校验：非 full 模式只允许 allow_tools 里的工具，其余一律拒绝
    if (cfg.mode !== 'full' && !(cfg.allow_tools || []).includes(name)) {
      return `工具 ${name} 未获授权（当前 mode=${cfg.mode}），已拒绝执行`
    }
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
    const resp = await callUpstream(cfg, messages, exposedTools(cfg))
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

/**
 * model 模式：把本服务当成"一个模型"来用。
 * 调用方（例如 WorkBuddy）把自己的 prompt + 工具清单发过来，
 * 我们转给上游模型，然后把上游的响应**原样**返回 —— 包括 tool_calls。
 * 工具由调用方执行，本进程不碰。
 */
async function serveAsModel(cfg, payload, send, log) {
  const msgs = Array.isArray(payload.messages) ? payload.messages : []
  const tools = Array.isArray(payload.tools) ? payload.tools : []
  const body = {
    model: cfg.model,
    messages: cfg.strip_system_in_model_mode ? msgs.filter((m) => m.role !== 'system') : msgs,
    temperature: payload.temperature ?? 0.2,
  }
  if (tools.length) {
    // 关键：用**调用方的**工具清单，不是我们自己的
    body.tools = tools
    body.tool_choice = payload.tool_choice || 'auto'
  }
  log(`model-mode tools=${tools.length} msgs=${body.messages.length}`)
  const r = await fetch(cfg.upstream_base.replace(/\/$/, '') + '/chat/completions', {
    method: 'POST',
    headers: {
      'content-type': 'application/json',
      ...(cfg.upstream_key ? { authorization: 'Bearer ' + cfg.upstream_key } : {}),
    },
    body: JSON.stringify(body),
  })
  const text = await r.text()
  if (!r.ok) return send(502, { error: { message: `上游 ${r.status}: ${text.slice(0, 300)}` } })
  // 原样回传：tool_calls 一个字段都不改，调用方照着执行即可。
  // 注意要解析后返回对象 —— 直接把字符串交给 send 会被二次 JSON.stringify，
  // 客户端收到的是一个字符串而不是对象，工具协议直接失效。
  let obj
  try { obj = JSON.parse(text) } catch {
    return send(502, { error: { message: '上游返回非 JSON: ' + text.slice(0, 200) } })
  }
  return send(200, obj)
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
    return send(200, { ok: true, model: cfg.model, upstream: cfg.upstream_base, workdir: cfg.workdir,
      mode: cfg.mode, allow_tools: cfg.allow_tools, exposed: exposedTools(cfg).map((t) => t.function.name),
      note: cfg.mode === 'model' ? '作为模型被调用：转发调用方 tools，原样回 tool_calls，本机不执行' : '作为 agent 被调用：本机执行工具' })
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
  // ── 方向一：被当成「模型」调用（WorkBuddy 把自己的工具发过来，我们回 tool_calls）──
  if (cfg.mode === 'model') {
    try { return await serveAsModel(cfg, payload, send, log) }
    catch (e) { log('model-mode FAIL ' + e.message); return send(502, { error: { message: String(e.message || e) } }) }
  }

  // ── 方向二：被当成「agent」调用（本机执行工具）──
  // ── 入站过滤（用户要求：提示词不许进来）──
  // system / developer：客户端自带的纪律，一律丢弃，用本服务的；
  // tool：**绝对不能让客户端伪造工具结果**；
  // 其余保留 user/assistant 的纯对话内容。
  const drop = new Set(cfg.drop_roles || [])
  const userMsgs = []
  for (const m of msgs) {
    if (!m || drop.has(m.role)) continue
    if (m.role !== 'user' && m.role !== 'assistant') continue
    const c = typeof m.content === 'string' ? m.content : JSON.stringify(m.content ?? '')
    if (c.length > cfg.max_message_chars) {
      return send(413, { error: { message: `单条消息超过 ${cfg.max_message_chars} 字符，已拒绝` } })
    }
    userMsgs.push({ role: m.role, content: c })
  }
  if (!userMsgs.length) {
    return send(400, { error: { message: '没有可处理的对话内容（system/tool 已被过滤）' } })
  }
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
