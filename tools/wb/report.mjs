// 子 agent 进度播报：用 hy4-preview-f 生成总结，发到 SChat反馈群(conv=37)
// 用法：node tools/wb/report.mjs "这一阶段做了什么，下一步是什么"
import { execFileSync } from 'node:child_process'

const stage = process.argv[2] || '阶段更新'
const KEY = 'test_key'

// 1) 用 Hy4 预览版生成群播报文案
const r = await fetch('http://127.0.0.1:7863/v1/chat/completions', {
  method: 'POST',
  headers: { 'content-type': 'application/json', authorization: 'Bearer ' + KEY },
  body: JSON.stringify({
    model: 'cn:hy4std',
    messages: [
      { role: 'system', content: '你是 SChat 项目的进度播报员。把给定的阶段内容改写成 3-6 行的群消息：第一行「【进度】」+ 一句概括；中间用「·」列要点；最后一行「下一步：」+ 一句话。直接输出消息正文，不要解释。' },
      { role: 'user', content: stage },
    ],
    temperature: 0.3,
  }),
})
const j = await r.json()
const text = j.choices?.[0]?.message?.content?.trim()
if (!text) { console.error('生成失败', JSON.stringify(j).slice(0, 200)); process.exit(1) }

// 2) 用我的账号发进反馈群
const login = await fetch('https://schat.app.workbuddy.host/backend/auth.php?sharecode=XCKN4N4XCB&action=login', {
  method: 'POST', headers: { 'content-type': 'application/json' },
  body: JSON.stringify({ login: 'swim111', password: 'asd123' }),
}).then(r => r.json())
const token = login.token

const send = await fetch('https://schat.app.workbuddy.host/touch.php?sharecode=XCKN4N4XCB&action=send', {
  method: 'POST',
  headers: { 'content-type': 'application/json', 'x-schat-token': token },
  body: JSON.stringify({ conv_id: 37, kind: 'text', text }),
}).then(r => r.json())

console.log(JSON.stringify({ ok: !!send.ok, id: send.id, preview: text.slice(0, 60) }))
