// 用无头 Chrome 真实打开发版控制台页面，对本地测试网关走一遍完整流程。
// 用法：node release-console-e2e.mjs
import { spawn } from 'node:child_process'
import fs from 'node:fs'

const CHROME = '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome'
const PAGE = 'file:///Users/apple/Downloads/111/mangochat/tools/release-console/index.html'
const PORT = 9333
const GW = 'http://127.0.0.1:3999'

const profile = fs.mkdtempSync('/tmp/release-console-chrome-')
const chrome = spawn(CHROME, [
  '--headless=new', '--no-first-run', '--no-default-browser-check',
  `--remote-debugging-port=${PORT}`, `--user-data-dir=${profile}`,
  '--allow-file-access-from-files', 'about:blank',
], { stdio: 'ignore' })

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

async function wsUrl() {
  for (let i = 0; i < 40; i++) {
    try {
      const list = await (await fetch(`http://127.0.0.1:${PORT}/json`)).json()
      const page = list.find((t) => t.type === 'page')
      if (page) return page.webSocketDebuggerUrl
    } catch { /* 还没起来 */ }
    await sleep(250)
  }
  throw new Error('Chrome 没有启动')
}

const results = []
const check = (name, ok, detail = '') => { results.push(ok); console.log((ok ? 'PASS' : 'FAIL') + '  ' + name + (detail ? '  -> ' + detail : '')) }

try {
  const ws = new WebSocket(await wsUrl())
  await new Promise((r, j) => { ws.onopen = r; ws.onerror = j })
  let id = 0
  const pending = new Map()
  ws.onmessage = (ev) => { const m = JSON.parse(ev.data); if (m.id && pending.has(m.id)) { pending.get(m.id)(m); pending.delete(m.id) } }
  const send = (method, params = {}) => new Promise((r) => { const i = ++id; pending.set(i, r); ws.send(JSON.stringify({ id: i, method, params })) })
  const evaluate = async (expr) => {
    const r = await send('Runtime.evaluate', { expression: expr, awaitPromise: true, returnByValue: true })
    if (r.result.exceptionDetails) throw new Error('页面脚本异常: ' + JSON.stringify(r.result.exceptionDetails.exception && r.result.exceptionDetails.exception.description || r.result.exceptionDetails.text))
    return r.result.result.value
  }
  // 收集页面里的 JS 报错
  const errors = []
  ws.addEventListener('message', (ev) => { const m = JSON.parse(ev.data); if (m.method === 'Runtime.exceptionThrown') errors.push(m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text) })
  await send('Runtime.enable')
  await send('Page.enable')
  await send('Page.navigate', { url: PAGE })
  await sleep(1500)

  const waitMsg = async (sel, re, tries = 80) => {
    for (let i = 0; i < tries; i++) {
      const t = await evaluate(`document.querySelector('${sel}').textContent`)
      if (re.test(t)) return t
      await sleep(250)
    }
    return await evaluate(`document.querySelector('${sel}').textContent`)
  }
  const set = (id, v) => evaluate(`(() => { const el = document.getElementById('${id}'); el.value = ${JSON.stringify(v)}; el.dispatchEvent(new Event('input', { bubbles: true })); return el.value })()`)

  await set('base', GW)
  await set('sharecode', 'X')
  // 1) 未填口令时读取：应提示填写口令
  await evaluate(`document.getElementById('btnStatus').click()`)
  const m0 = await waitMsg('#statusMsg', /请填写发版口令/)
  check('未填口令时给出明确提示', /请填写发版口令/.test(m0), m0)

  // 2) 错误口令：应显示网关的 403 文案
  await set('adminKey', 'wrong-key')
  await evaluate(`document.getElementById('btnStatus').click()`)
  const m1 = await waitMsg('#statusMsg', /发版口令不对/)
  check('错误口令显示 403 文案', /发版口令不对/.test(m1), m1)

  // 3) 正确口令读版本
  await set('adminKey', 'testkey-123')
  await evaluate(`document.getElementById('btnStatus').click()`)
  const m2 = await waitMsg('#statusMsg', /已读取线上当前版本/)
  const st = await evaluate(`document.getElementById('statusTable').textContent`)
  check('读到线上版本 90608 / 7687187', /已读取线上当前版本/.test(m2) && /90608/.test(st) && /7687187/.test(st), st.replace(/\s+/g, ' ').slice(0, 120))

  // 4) 通过页面的 file input 选文件（从本地测试网关取同一个包，构造成 File）
  const picked = await evaluate(`(async () => {
    const buf = await (await fetch('${GW}/dl/SChat.appx')).arrayBuffer()
    const dt = new DataTransfer()
    dt.items.add(new File([buf], 'SChat90610.appx', { type: 'application/octet-stream' }))
    const input = document.getElementById('file')
    input.files = dt.files
    input.files = dt.files
    input.dispatchEvent(new Event('change', { bubbles: true }))
    for (let i = 0; i < 60; i++) {
      if (!document.getElementById('btnUpload').disabled) break
      await new Promise(r => setTimeout(r, 250))
    }
    return {
      disabled: document.getElementById('btnUpload').disabled,
      code: document.getElementById('code').value,
      name: document.getElementById('name').value,
      fileTable: document.getElementById('fileTable').textContent,
      hint: document.getElementById('uploadHint').textContent,
    }
  })()`)
  check('选择文件后自动填出版本号与版本名', picked.code === '90610' && picked.name === 'UWP 9.6.10', `code=${picked.code} name=${picked.name}`)
  check('浏览器算出了 sha256 并启用发布按钮', !picked.disabled && /48fabaad/.test(picked.fileTable), picked.hint + ' | ' + picked.fileTable.slice(0, 90))

  // 5) 版本号不大于线上时，取消确认框应不上传
  const cancelCase = await evaluate(`(async () => {
    const set = (id, v) => { const el = document.getElementById(id); el.value = v; el.dispatchEvent(new Event('input', { bubbles: true })) }
    set('code', '90600'); set('name', 'UWP 9.6.0')
    window.confirm = () => false
    document.getElementById('btnUpload').click()
    await new Promise(r => setTimeout(r, 800))
    return document.getElementById('uploadMsg').textContent
  })()`)
  check('版本号回退且用户取消确认时不发起上传', cancelCase === '', 'uploadMsg=' + JSON.stringify(cancelCase))

  // 6) 正式上传
  const up = await evaluate(`(async () => {
    const set = (id, v) => { const el = document.getElementById(id); el.value = v; el.dispatchEvent(new Event('input', { bubbles: true })) }
    set('code', '90610'); set('name', 'UWP 9.6.10')
    set('notes', '9.6.10 更新内容\\n· 页面端到端测试')
    window.confirm = () => true
    document.getElementById('btnUpload').click()
    return true
  })()`)
  const m6 = await waitMsg('#uploadMsg', /发布成功|没有发布|已回复写入成功/)
  check('上传后页面报告发布成功', /发布成功/.test(m6), m6)

  // 7) 页面重新读到的线上状态与服务器实际一致
  const st2 = await evaluate(`document.getElementById('statusTable').textContent`)
  const ver = await (await fetch(`${GW}/api?action=version`)).json()
  check('页面显示的线上版本 = 服务器 version 接口', /90610/.test(st2) && ver.uwpCode === 90610 && ver.uwpSize === 7687187, `uwpCode=${ver.uwpCode} uwpSize=${ver.uwpSize} uwpName=${ver.uwpName}`)
  check('更新内容（中文 + 换行）原样到达', ver.uwpNotes === '9.6.10 更新内容\n· 页面端到端测试', JSON.stringify(ver.uwpNotes))

  // 8) 供放回仓库的 JSON 下载链接
  const json = await evaluate(`(async () => { const a = document.getElementById('jsonLink'); if (!a.href || a.href === '#') return ''; return await (await fetch(a.href)).text() })()`)
  check('提供可放回仓库的 SChat-UWP.json', /"code": 90610/.test(json) && /"name": "UWP 9.6.10"/.test(json), JSON.stringify(json))

  check('页面运行期间没有 JS 报错', errors.length === 0, errors.join(' | '))
  ws.close()
} finally {
  chrome.kill('SIGTERM')
  await sleep(500)
  try { fs.rmSync(profile, { recursive: true, force: true }) } catch { /* 临时目录，删不掉也无妨 */ }
}
const failed = results.filter((r) => !r).length
console.log(`\n${results.length - failed}/${results.length} 项通过`)
process.exit(failed ? 1 : 0)
