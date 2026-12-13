// 只读验证：无头 Chrome 打开发版控制台，对线上网关执行「读取线上当前版本」。
// 不上传任何文件。发版口令通过环境变量 SCHAT_ADMIN_KEY 传入，不落盘。
import { spawn } from 'node:child_process'
import fs from 'node:fs'

const CHROME = '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'
const PAGE = 'file:///Users/apple/Downloads/111/mangochat/tools/release-console/index.html'
const PORT = 9334
const key = process.env.SCHAT_ADMIN_KEY || ''
if (!key) { console.error('缺少环境变量 SCHAT_ADMIN_KEY'); process.exit(2) }

const profile = fs.mkdtempSync('/tmp/release-console-chrome-')
const chrome = spawn(CHROME, [
  '--headless=new', '--no-first-run', '--no-default-browser-check',
  `--remote-debugging-port=${PORT}`, `--user-data-dir=${profile}`, 'about:blank',
], { stdio: 'ignore' })
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))
let failed = 0
const check = (name, ok, detail = '') => { if (!ok) failed++; console.log((ok ? 'PASS' : 'FAIL') + '  ' + name + (detail ? '  -> ' + detail : '')) }

try {
  let wsUrl = ''
  for (let i = 0; i < 40 && !wsUrl; i++) {
    try { wsUrl = (await (await fetch(`http://127.0.0.1:${PORT}/json`)).json()).find((t) => t.type === 'page').webSocketDebuggerUrl } catch { /* 等待 */ }
    if (!wsUrl) await sleep(250)
  }
  const ws = new WebSocket(wsUrl)
  await new Promise((r, j) => { ws.onopen = r; ws.onerror = j })
  let id = 0
  const pending = new Map()
  const errors = []
  ws.onmessage = (ev) => {
    const m = JSON.parse(ev.data)
    if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id) }
    if (m.method === 'Runtime.exceptionThrown') errors.push(m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text)
  }
  const send = (method, params = {}) => new Promise((r) => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method, params })) })
  const evaluate = async (expr) => {
    const r = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true })
    if (r.result.exceptionDetails) throw new Error(r.result.exceptionDetails.exception?.description || r.result.exceptionDetails.text)
    return r.result.result.value
  }
  await send('Runtime.enable')
  await send('Page.navigate', { url: PAGE })
  await sleep(1200)

  // 页面默认设置就是线上地址与分享口令；只填发版口令并点「读取」
  const r = await evaluate(`(async () => {
    const input = document.getElementById('adminKey')
    input.value = ${JSON.stringify(key)}
    document.getElementById('btnStatus').click()
    let msg = ''
    for (let i = 0; i < 80; i++) {
      msg = document.getElementById('statusMsg').textContent
      if (/已读取线上当前版本|读取失败/.test(msg)) break
      await new Promise(r => setTimeout(r, 250))
    }
    return { msg, table: document.getElementById('statusTable').textContent, origin: location.origin, subtle: !!(window.crypto && window.crypto.subtle) }
  })()`)
  check('页面经线上代理读取版本成功', /已读取线上当前版本/.test(r.msg), r.msg)
  check('页面显示 90608 / 7687187 / 可写', /90608/.test(r.table) && /7687187/.test(r.table) && /网关可写是/.test(r.table), r.table.slice(0, 110))
  check('file:// 页面里能计算 sha256', r.subtle, 'origin=' + r.origin)
  check('无 JS 报错', errors.length === 0, errors.join(' | '))
  ws.close()
} finally {
  chrome.kill('SIGTERM')
  await sleep(500)
  try { fs.rmSync(profile, { recursive: true, force: true }) } catch { /* 临时目录 */ }
}
console.log(failed ? `\n有 ${failed} 项未通过` : '\n全部通过（只读，未上传）')
process.exit(failed ? 1 : 0)
