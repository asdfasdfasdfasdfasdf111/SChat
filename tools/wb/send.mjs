// 给 WorkBuddy 发一条消息（CDP）。放在仓库里，不再依赖 /tmp。
// 用法：node tools/wb/send.mjs "消息内容"
const text = process.argv[2]
if (!text) { console.error('缺少消息'); process.exit(1) }

const list = await (await fetch('http://127.0.0.1:9222/json/list')).json()
const page = list.find(t => t.type === 'page' && t.webSocketDebuggerUrl)
if (!page) { console.error('没有可用的 page target'); process.exit(1) }

const ws = new WebSocket(page.webSocketDebuggerUrl)
let id = 0
const pending = new Map()
const call = (method, params = {}) => new Promise((res, rej) => {
  const n = ++id
  pending.set(n, { res, rej })
  ws.send(JSON.stringify({ id: n, method, params }))
})
ws.addEventListener('message', (e) => {
  const m = JSON.parse(e.data)
  if (m.id && pending.has(m.id)) { pending.get(m.id).res(m.result); pending.delete(m.id) }
})
const ev = async (expr) => (await call('Runtime.evaluate', { expression: expr, returnByValue: true })).result?.value

await new Promise(r => ws.addEventListener('open', r))
await call('Runtime.enable')
await call('Input.enable').catch(() => {})

// 关掉可能挡住的抽屉
for (const type of ['keyDown', 'keyUp'])
  await call('Input.dispatchKeyEvent', { type, key: 'Escape', code: 'Escape', windowsVirtualKeyCode: 27, nativeVirtualKeyCode: 53 })
await new Promise(r => setTimeout(r, 300))

await ev(`(()=>{const e=document.querySelector("[contenteditable='true']");if(e)e.focus();return 1})()`)
const pasted = await ev(`(t=>{
  const e=document.querySelector("[contenteditable='true']");
  if(!e) return 'NO_INPUT';
  const dt=new DataTransfer();
  dt.setData('text/plain',t);
  e.dispatchEvent(new ClipboardEvent('paste',{clipboardData:dt,bubbles:true,cancelable:true}));
  return 'PASTED';
})(${JSON.stringify(text)})`)
await new Promise(r => setTimeout(r, 600))
const shown = await ev(`(()=>document.querySelector("[contenteditable='true']")?.innerText.slice(0,40)||'EMPTY')()`)

await call('Input.dispatchKeyEvent', { type: 'rawKeyDown', key: 'Enter', code: 'Enter', windowsVirtualKeyCode: 13, nativeVirtualKeyCode: 13, unmodifiedText: '\r' })
await call('Input.dispatchKeyEvent', { type: 'char', text: '\r', key: 'Enter', code: 'Enter', windowsVirtualKeyCode: 13, nativeVirtualKeyCode: 13 })
await call('Input.dispatchKeyEvent', { type: 'keyUp', key: 'Enter', code: 'Enter', windowsVirtualKeyCode: 13, nativeVirtualKeyCode: 13 })
await new Promise(r => setTimeout(r, 2000))
const after = await ev(`(()=>document.querySelector("[contenteditable='true']")?.innerText.slice(0,20)||'EMPTY')()`)
console.log(JSON.stringify({ pasted, shown, afterInput: after }))
ws.close()
