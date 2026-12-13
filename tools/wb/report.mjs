// 反馈群 bot：读群消息 → 分流（进度总结 / 回复群友闲聊）→ 生成 → 发送
// 用法：
//   node report.mjs <阶段内容>        # 播报进度（短，3行内）
//   node report.mjs --chat            # 读群最近消息，回复没被回应的群友
import { execFileSync } from 'node:child_process'

const KEY = 'test_key'
const HOST = 'https://schat.app.workbuddy.host'
const SC = 'XCKN4N4XCB'
const GROUP = 37
const MODEL = 'cn:glm-5.3-flash'   // 用户指定 Hy4 预览版；上游无健康账号，用 hy4std 顶上
const ME_ID = 20            // swim111

const login = await fetch(`${HOST}/backend/auth.php?sharecode=${SC}&action=login`, {
  method: 'POST', headers: { 'content-type': 'application/json' },
  body: JSON.stringify({ login: 'swim111', password: 'asd123' }),
}).then(r => r.json())
const token = login.token

const send = async (text) => fetch(`${HOST}/touch.php?sharecode=${SC}&action=send`, {
  method: 'POST',
  headers: { 'content-type': 'application/json', 'x-schat-token': token },
  body: JSON.stringify({ conv_id: GROUP, kind: 'text', text }),
}).then(r => r.json())

const llm = async (sys, user) => {
  // 用多轮消息把"群聊上下文"和"要接的话"分开，避免模型把群消息当求助文本分析
  const r = await fetch('http://127.0.0.1:7863/v1/chat/completions', {
    method: 'POST',
    headers: { 'content-type': 'application/json', authorization: 'Bearer ' + KEY },
    body: JSON.stringify({ model: MODEL, messages: [
      { role: 'system', content: sys },
      { role: 'user', content: user },
      { role: 'assistant', content: '（你要回复上面这位群友）' },
      { role: 'user', content: '现在以「SChat助手」身份在群里回他一句话。' },
    ], temperature: 0.5 }),
  }).then(x => x.json())
  return (r.choices?.[0]?.message?.content || '').trim()
}

const chatMode = process.argv[2] === '--chat'
let out

if (chatMode) {
  // ── 读群消息，回复别人（不是我发的、最近的）──
  const d = await fetch(`${HOST}/touch.php?sharecode=${SC}&action=sync&since=0&conv=${GROUP}`, {
    headers: { 'x-schat-token': token },
  }).then(r => r.json())
  const msgs = (d.messages || []).slice(-12)
  const others = msgs.filter(m => Number(m.from_id) !== ME_ID).slice(-5)
  if (!others.length) { console.log(JSON.stringify({ ok: true, note: '没有需要回复的新消息' })); process.exit(0) }
  const last = others[others.length - 1]
  const transcript = `${last.from_name || last.from_id} 说：${last.text}`
  let text = await llm(
    '你是 SChat 反馈群里的机器人「SChat助手」。上面的 user 消息是一段群聊记录。' +
    '你的任务：接着这段记录，以机器人身份回**一句话**（不超过 40 字）。' +
    '规则：直接说话，禁止分析/总结/解读记录；禁止出现"看起来/这段消息/分析"；' +
    'bug 反馈就说"收到，会排查"；闲聊就轻松接一句；问你是不是人→答"我是群里的 SChat 助手机器人"；' +
    '没话可接就回"👍"。只输出这一句话。',
    '最近群消息：\n' + transcript
  )
  // 硬截断兜底：hy4std 不守提示词，只留第一句、砍掉任何"分析/解读"旁白
  if (text.length > 60) {
    const first = text.split(/[。\n]/)[0].trim()
    text = first.length > 0 && first.length <= 60 ? first : text.slice(0, 60)
  }
  // 去掉模型常见的"分析腔"开头
  text = text.replace(/^(这段|看起来|分析|解读|简单说|说明)[:：]*/g, '').trim()
  out = text
} else {
  // ── 进度播报：严格短 ──
  const stage = process.argv.slice(2).join(' ') || '阶段更新'
  out = await llm(
    '把阶段内容写成群进度播报。格式固定：第一行「【进度】」+一句话概括；' +
    '后面最多 2 行要点（每行一个「·」开头，每行不超过 20 字）；不要结语，不要客套，' +
    '总长不超过 3 行 60 字。直接输出正文。',
    stage
  )
  // 硬截断兜底：模型不守格式时保证消息短
  if (out.length > 90) {
    const lines = out.split('\n').map(l => l.trim()).filter(l => l && !l.startsWith('**'))
    const head = lines.find(l => l.startsWith('【进度】')) || ('【进度】' + stage.split(/[。；]/)[0])
    const dots = lines.filter(l => l.startsWith('·')).slice(0, 2)
    out = [head, ...dots].join('\n').slice(0, 120)
  }
}

if (!out) { console.error('生成失败'); process.exit(1) }
const r2 = await send(out)
console.log(JSON.stringify({ ok: !!r2.ok, id: r2.id, sent: out }))
