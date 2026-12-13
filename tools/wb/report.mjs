// 反馈群 bot：读群消息 → 分流（进度总结 / 回复群友闲聊）→ 生成 → 发送
// 用法：
//   node report.mjs <阶段内容>        # 播报进度（短，3行内）
//   node report.mjs --chat            # 读群最近消息，回复没被回应的群友
import { execFileSync } from 'node:child_process'

const KEY = 'test_key'
const HOST = 'https://schat.app.workbuddy.host'
const SC = 'XCKN4N4XCB'
const GROUP = 37
const MODEL = 'cn:glm-5.3-flash'   // 当前用的模型； hy4-preview-f 上游无健康账号(11102)   // 用户指定 Hy4 预览版；上游无健康账号，用 hy4std 顶上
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
      { role: 'assistant', content: '喵酱收到喵～(｡•̀ᴗ-)✧' },
      { role: 'user', content: '很好！继续保持这个猫娘语气，回下一句话。' },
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
  const FORCE = process.argv.includes('--force')
  const others = msgs.filter(m => Number(m.from_id) !== ME_ID).slice(-5)
  if (!others.length && !FORCE) { console.log(JSON.stringify({ ok: true, note: '没有需要回复的新消息' })); process.exit(0) }
  // --force：包含自己发的消息（测试 bug 分流用）
  const pool = (FORCE ? msgs : others).slice(-8)
  // 优先取最近一条**含 bug/反馈关键词**的消息；没有关键词就取最新一条
  const kw = /(bug|Bug|BUG|反馈|报错|坏了|用不了|闪退|白屏|修复|崩溃|卡)/
  const hit = [...pool].reverse().find(m => kw.test(String(m.text || '')))
  const last = hit || (FORCE ? pool : others)[(FORCE ? pool : others).length - 1]
  // bug 类消息走固定应答（不进模型，语气稳定且不跑偏）
  if (hit) {
    out = '收到喵～问题已记下，会转告主人排查的喵♪'
    const r2 = await send(out)
    console.log(JSON.stringify({ ok: !!r2.ok, id: r2.id, sent: out, routed: 'bug' }))
    process.exit(0)
  }
  const transcript = `${last.from_name || last.from_id} 说：${last.text}`
  let text = await llm(
    '你是 SChat 反馈群里的猫娘助手「喵酱」（SChat 是 WP8.1/UWP 聊天应用，作者 swim111）。' +
    '上面的 user 消息是一段群聊记录。你的任务：以猫娘身份接一句话（不超过 40 字）。' +
    '语气：二次元可爱风，句尾带「喵～」「喵♪」「～」这类语气词，偶尔用 (｡•̀ᴗ-)✧ 之类的颜文字。' +
    '分流规则：只有消息里明确出现 bug / 反馈 / 报错 / 坏了 / 用不了 / 闪退 / 白屏 / 修复 等，' +
    '才当 bug 处理（回「收到喵～已记录，会转告主人排查」）；其余一律当闲聊，轻松接一句。' +
    '禁止分析/总结/解读记录；禁止"看起来/这段消息"旁白；' +
    '问你是不是 AI→答「喵酱是群里的看板猫娘喵～♪」；没话可接就回「喵♪」。只输出这一句。',
    '最近群消息：\n' + transcript
  )
  // 硬截断兜底：hy4std 不守提示词，只留第一句、砍掉任何"分析/解读"旁白
  if (text.length > 60) {
    const first = text.split(/[。\n]/)[0].trim()
    text = first.length > 0 && first.length <= 60 ? first : text.slice(0, 60)
  }
  // 去掉模型常见的"分析腔"开头与自称前缀
  text = text.replace(/^(这段|看起来|分析|解读|简单说|说明)[:：]*/g, '').trim()
  text = text.replace(/^(SChat助手|喵酱|助手|bot|Bot)\s*[:：]\s*/g, '').trim()
  out = text
} else {
  // ── 进度播报：严格短 ──
  const stage = process.argv.slice(2).join(' ') || '阶段更新'
  out = await llm(
    '你是猫娘助手「喵酱」。把阶段内容写成群进度播报：' +
    '第一行「【进度】」+一句话概括（句尾可加「喵～」）；' +
    '后面最多 2 行要点（每行「·」开头，不超过 20 字）。总长 3 行以内。直接输出正文。',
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
