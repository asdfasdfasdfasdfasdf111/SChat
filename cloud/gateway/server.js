'use strict'

// SChat HTTP 路由层。
//
// 只做协议翻译：把客户端 `?action=boot&since=…` 翻成云数据面
// `/.cloud/database/rest/rpc/boot?since=…`。不碰数据库、不做业务判断。
//
// 唯一有状态的东西是「版本信息」：从 GitHub Release 取（缓存 5 分钟），
// 因为安装包与版本号的真源在 GitHub，不在这里。
//
// 三条硬约束（不要在这里改回去）：
//   1. 路由只挂 /api（外加 /dl/SChat.apk 一条下载直链），根路径不挂任何东西。
//   2. 静态页只允许 /dl 与 /reg 两处。
//   3. 访问密钥只从环境变量 SCHAT_CLOUD_KEY 读，源码里不留默认值，更不许进客户端。

const http = require('node:http')
const https = require('node:https')
const crypto = require('node:crypto')
const fs = require('node:fs')
const path = require('node:path')
const { pipeline } = require('node:stream')

const PORT = Number(process.env.PORT || 3000)
const UPSTREAM = process.env.SCHAT_UPSTREAM || 'https://schat.app.workbuddy.host'
const RPC_PREFIX = '/.cloud/database/rest/rpc/'
const KEY = process.env.SCHAT_CLOUD_KEY || ''
// 迁移口令：auth_migrate 会建用户、会往 users.pass_hash 里写值，绝不能裸奔在公网。
// 老站（PHP）调它时带这个头；APK 永远拿不到，也不需要。
const MIGRATE_KEY = process.env.SCHAT_MIGRATE_KEY || ''
// 发版口令：admin_release 能覆盖 public/dl/SChat.appx 与 public/SChat-UWP.json，
// 等于能决定所有 UWP 用户装到什么包，同样不能裸奔。只给网页发版工具
// （tools/release-console/index.html）用；没配这个变量时接口整体关闭。
const ADMIN_KEY = process.env.SCHAT_ADMIN_KEY || ''
const ADMIN_MAX_BYTES = 32 * 1024 * 1024

const GITHUB_REPO = process.env.SCHAT_GH_REPO || 'asdfasdfasdfasdfasdf111/SChat'
const GITHUB_TOKEN = process.env.SCHAT_GH_TOKEN || ''
const APK_ASSET = 'SChat.apk'
const APK_PATH = '/dl/SChat.apk'
const XAP_PATH = '/dl/SChat.xap'
// 优先从本地文件发安装包：GitHub Release 那条路在没有 token / 没有 release 时是 502，
// 而老客户端更新必须能下到包。把文件放到 gateway 同级的 public/ 下即可，无需 token。
const LOCAL_APK = process.env.SCHAT_APK_FILE || path.join(__dirname, 'public', 'SChat.apk')
const LOCAL_XAP = process.env.SCHAT_XAP_FILE || path.join(__dirname, 'public', 'SChat.xap')
// UWP（appx）端：与 XAP 完全对称，size/sha256 一律对真实文件现算，
// 避免 JSON 与文件漂移（这个项目历史上因此踩过三次）。
const APPX_PATH = '/dl/SChat.appx'
const LOCAL_APPX = process.env.SCHAT_APPX_FILE || path.join(__dirname, 'public', 'dl', 'SChat.appx')
const RELEASE_TTL = 5 * 60 * 1000
const UA = 'SChat-gateway/1.0'

if (!KEY) {
  console.error('[schat] 缺少环境变量 SCHAT_CLOUD_KEY，拒绝启动（密钥不写进源码）')
  process.exit(1)
}

// action -> 上游函数名 + 允许透传的参数（顺序无关，只做白名单）
// open=true 表示不要 session token（登录/迁移发生在拿到 token 之前）。
const ROUTES = {
  boot: { fn: 'boot', args: ['since', 'token'] },
  // before：安卓 ChatApi.sync(since, before) 会带 &before= 用于翻更早的历史；
  // 过去白名单里没有它，网关直接把参数丢了 → "加载更多"拿到的是同一批数据。
  poll: { fn: 'poll', args: ['since', 'before', 'conv', 'full', 'token'] },
  recalls: { fn: 'recalls', args: ['conv', 'token'] },
  // 登录：只比对哈希，不签发 token，所以不需要 token。
  auth_login: { fn: 'auth_login', args: ['username', 'pass_hash'], open: true, text: true },
  // 迁移：建用户 + 写 user_map，必须带 X-SChat-Migrate-Key（见 handleAuthMigrate）。
  auth_migrate: { fn: 'auth_migrate', args: ['username', 'old_uid', 'profile'], open: true, migrate: true },
}

// 写操作：接 009_write_functions.sql 里的函数。
// 走 POST RPC（body 是 JSON），因为 text/title/members[]/boolean 都过不了 buildArgs 的
// 「只收数字」白名单。args 里的类型只用于把 query 字符串转成上游要的类型。
const WRITE_ROUTES = {
  // file_path 之前漏了：客户端上传图片拿到的 /dl/blob/N 传进来会被过滤掉，
  // 导致 msgs.file_path 恒为空、所有端都渲染不出图片。
  send:     { fn: 'send',        args: { conv_id: 'int', kind: 'str', text: 'str', file_name: 'str', file_size: 'int', file_hash: 'str', client_id: 'str', file_path: 'str', quote_id: 'int' } },
  start:    { fn: 'conv_start',  args: { user_id: 'int' }, rename: { user_id: 'peer' } },
  group:    { fn: 'group_create', args: { title: 'str', members: 'arr' } },
  leave:    { fn: 'group_leave', args: { conv_id: 'int' } },
  dissolve: { fn: 'group_leave', args: { conv_id: 'int' } },
  recall:   { fn: 'msg_recall',  args: { msg_id: 'int' } },
  request:  { fn: 'friend_request', args: { to_id: 'int', note: 'str' } },
  accept:   { fn: 'friend_answer', args: { id: 'int' }, rename: { id: 'req_id' }, fixed: { accept: true } },
  decline:  { fn: 'friend_answer', args: { id: 'int' }, rename: { id: 'req_id' }, fixed: { accept: false } },

  // ── 011：会话行菜单 ───────────────────────────────────────────
  pin:       { fn: 'conv_pin',      args: { conv_id: 'int', on: 'bool' }, rename: { on: 'on_' } },
  read:      { fn: 'conv_read',     args: { conv_id: 'int' } },
  mute:      { fn: 'conv_mute',     args: { conv_id: 'int', on: 'bool' }, rename: { on: 'on_' } },
  deletechat:{ fn: 'conv_hide',     args: { conv_id: 'int' } },

  // ── 011：群管理 ───────────────────────────────────────────────
  rename:    { fn: 'conv_rename',   args: { conv_id: 'int', title: 'str' } },
  announce:  { fn: 'conv_announce', args: { conv_id: 'int', text: 'str' }, rename: { text: 'text_' } },
  setbg:     { fn: 'conv_setbg',    args: { conv_id: 'int', bg: 'str' } },
  setadmin:  { fn: 'conv_setadmin', args: { conv_id: 'int', user_id: 'int', on: 'bool' }, rename: { on: 'on_' } },

  // ── 011：联系人 ───────────────────────────────────────────────
  block:     { fn: 'block_set',     args: { user_id: 'int', on: 'bool' }, rename: { on: 'on_' } },
  unfriend:  { fn: 'friend_remove', args: { user_id: 'int' } },
  remark:    { fn: 'remark_set',    args: { target: 'int', text: 'str' }, rename: { target: 'target_id', text: 'name' } },
  report:    { fn: 'report_add',    args: { kind: 'str', target: 'str', reason: 'str' } },

  // ── 011：动态 / 公共频道 ──────────────────────────────────────
  post:      { fn: 'post_create',   args: { text: 'str', image: 'str' }, rename: { text: 'text_' } },
  like:      { fn: 'post_like',     args: { post_id: 'int' } },
  comment:   { fn: 'post_comment',  args: { post_id: 'int', text: 'str' }, rename: { text: 'text_' } },
  comments:  { fn: 'post_comments_list', args: { post_id: 'int' } },

  // ── 011：读（这些函数是 POST 也无妨，PostgREST RPC 统一 POST）──
  // ⚠️ 库里这三个参数名都是 limit_（LIMIT 是关键字，写 limit 会在 plpgsql 里打架），
  // 客户端传的是 limit。rename 漏一次就是整组 PGRST202：
  // 「Could not find the function public.user_find(limit, q, token)」。
  hot:       { fn: 'posts_list',    args: { board: 'str', limit: 'int' }, rename: { limit: 'limit_' } },
  posts:     { fn: 'posts_list',    args: { board: 'str', limit: 'int' }, rename: { limit: 'limit_' } },
  find:      { fn: 'user_find',     args: { q: 'str', limit: 'int' },    rename: { limit: 'limit_' } },
  users:     { fn: 'user_find',     args: { q: 'str', limit: 'int' },    rename: { limit: 'limit_' } },
  search:    { fn: 'search_messages', args: { q: 'str', conv: 'int', limit: 'int' },
               rename: { conv: 'conv_id', limit: 'limit_' } },
  recalls:   { fn: 'recalled_list', args: { conv: 'int' } },
  uploadlog: { fn: 'diag_log',      args: { note: 'str', payload: 'str' } },
  // ── P2P 快传通道（老站 action=seed|want|wants|seeds，新站一直缺）──
  seed:      { fn: 'seed_put',     args: { hash: 'str', addr: 'str' } },
  want:      { fn: 'want_put',     args: { hash: 'str', addr: 'str' } },
  wants:     { fn: 'wants_get',    args: { hash: 'str' } },
  seeds:     { fn: 'seeds_get',    args: { hash: 'str' } },
  // 对面接受了就删通道：接收方拉完调一次，这个 hash 的 seed/want 一起没
  seeddone:  { fn: 'seed_done',    args: { hash: 'str' } },
  // ── 附件 5 天保存 ──
  blobgc:    { fn: 'blob_gc',      args: {} },
  blobtouch: { fn: 'blob_touch',   args: { id: 'int' } },
  // ── 视频通话信令（只传 SDP/ICE，媒体走 WebRTC 点对点）──
  callpush:  { fn: 'call_push',    args: { conv_id: 'int', to_id: 'int', kind: 'str', payload: 'json' } },
  callpull:  { fn: 'call_pull',    args: { conv_id: 'int', after_id: 'int' } },
  callend:   { fn: 'call_end',     args: { conv_id: 'int' } },
}

// 读切片：这些 action 客户端在调，但库里没有对应函数 —— 它们本来就是 boot(/poll)
// 返回体的一部分。这里从上游切出对应键，避免为每个 action 再写一个 SQL 函数。
const SLICES = {
  chats:   { from: 'boot', key: 'chats' },
  friends: { from: 'boot', key: 'friends' },
  requests:{ from: 'boot', key: 'requests' },
  remarks: { from: 'boot', key: 'remarks' },
  blocks:  { from: 'boot', key: 'blocks' },
  me:      { from: 'boot', key: 'me' },
  sync:    { from: 'poll', key: 'messages' },
}

/** 写操作参数：按声明类型取 query/body，再做 rename/fixed。 */
function buildWriteArgs(route, query, body, token) {
  const out = {}
  for (const [name, kind] of Object.entries(route.args || {})) {
    let v = query.get(name)
    if (v === null && body[name] !== undefined && body[name] !== null) v = body[name]
    if (v === null || v === undefined || v === '') continue
    // 注意：false 是有效值，不会被上面这行过滤（'' 只匹配空串）
    if (kind === 'int') {
      if (!/^-?\d+$/.test(String(v))) continue
      v = Number(v)
    } else if (kind === 'str') {
      v = String(v).slice(0, 4000)
    } else if (kind === 'arr') {
      v = Array.isArray(v) ? v.map(String) : String(v).split(',').map((x) => x.trim()).filter(Boolean)
    } else if (kind === 'bool') {
      // 011 新增：客户端可能传 true/false、"1"/"0"、"true"/"false"
      v = v === true || v === 1 || v === '1' || String(v).toLowerCase() === 'true'
    } else if (kind === 'json') {
      // 013 新增：通话信令的 payload 是对象，原样透传；字符串则尝试解析
      if (typeof v === 'object') { /* 已是对象 */ }
      else { try { v = JSON.parse(String(v)) } catch { v = null } }
      if (v === null) continue
    }
    const target = (route.rename && route.rename[name]) || name
    out[target] = v
  }
  Object.assign(out, route.fixed || {})
  if (token) out.token = token
  return out
}

const STATIC_DIR = path.join(__dirname, 'public')
const STATIC = {
  '/dl': 'dl.html',
  '/reg': 'reg.html',
}

function send(res, code, body, type, extraHeaders) {
  const payload = typeof body === 'string' ? body : JSON.stringify(body)
  res.writeHead(code, {
    'content-type': type || 'application/json; charset=utf-8',
    'access-control-allow-origin': '*',
    'access-control-allow-headers': '*',
    'access-control-allow-methods': 'GET,POST,HEAD,OPTIONS',
    'cache-control': 'no-store',
    'content-length': Buffer.byteLength(payload),
    ...(extraHeaders || {}),
  })
  res.end(payload)
}

const json = (res, code, obj, extraHeaders) =>
  send(res, code, obj, 'application/json; charset=utf-8', extraHeaders)

function readBody(req) {
  return new Promise((resolve) => {
    const chunks = []
    let size = 0
    req.on('data', (c) => {
      size += c.length
      if (size > 256 * 1024) return req.destroy()
      chunks.push(c)
    })
    req.on('end', () => {
      const raw = Buffer.concat(chunks).toString('utf8')
      if (!raw) return resolve({})
      try {
        resolve(JSON.parse(raw))
      } catch {
        resolve({})
      }
    })
    req.on('error', () => resolve({}))
  })
}

/** token 三来源：query > X-SChat-Token 请求头 > cookie（兼容旧客户端的会话 cookie）。 */
function pickToken(req, query, body) {
  const q = (query.get('token') || '').trim()
  if (q) return q
  const h = String(req.headers['x-schat-token'] || '').trim()
  if (h) return h
  const b = typeof body.token === 'string' ? body.token.trim() : ''
  if (b) return b
  const cookie = String(req.headers.cookie || '')
  const m = cookie.match(/(?:^|;\s*)(?:schat_token|PHPSESSID)=([^;]+)/)
  return m ? decodeURIComponent(m[1]).trim() : ''
}

/** 只取白名单参数，数字型必须真的是数字，否则 PostgREST 会报类型错。 */
function buildArgs(route, query, body, token) {
  const args = {}
  for (const name of route.args) {
    if (name === 'token') continue
    let v = query.get(name)
    if (v === null && body[name] !== undefined && body[name] !== null) v = String(body[name])
    if (v === null || v === '') continue
    if (name === 'full') v = v === '1' || v === 'true' ? '1' : '0'
    if (!/^-?\d+$/.test(String(v))) continue
    args[name] = String(v)
  }
  if (token) args.token = token
  return args
}

/**
 * 文本参数版：username / pass_hash 是字符串，走不了 buildArgs 的数字白名单。
 * 只接受白名单内的键，值长度设上限，避免被当成注入的搬运工。
 */
function buildTextArgs(route, query, body, token) {
  const args = {}
  for (const name of route.args) {
    if (name === 'token') continue
    let v = query.get(name)
    if (v === null && body[name] !== undefined && body[name] !== null) v = String(body[name])
    if (v === null || v === '') continue
    args[name] = String(v).slice(0, 4000)
  }
  if (token) args.token = token
  return args
}

/** POST 版：auth_migrate 的 profile 是 jsonb，放 body 里比塞 query 稳。 */
function callUpstreamPost(fn, payload) {
  const body = JSON.stringify(payload)
  const url = new URL(UPSTREAM + RPC_PREFIX + fn)
  const opts = {
    method: 'POST',
    headers: {
      'x-wb-webapp-access-key': KEY,
      'content-type': 'application/json',
      accept: 'application/json',
      'content-length': Buffer.byteLength(body),
      'x-schat-hop': '1',
    },
    timeout: 20000,
  }
  return new Promise((resolve, reject) => {
    const req = https.request(url, opts, (r) => {
      const chunks = []
      r.on('data', (c) => chunks.push(c))
      r.on('end', () => {
        const text = Buffer.concat(chunks).toString('utf8')
        if (r.statusCode >= 200 && r.statusCode < 300) return resolve(text)
        reject(new Error(`上游 ${r.statusCode}: ${text.slice(0, 200)}`))
      })
    })
    req.on('timeout', () => req.destroy(new Error('上游超时')))
    req.on('error', reject)
    req.write(body)
    req.end()
  })
}

function callUpstream(fn, args) {
  const qs = new URLSearchParams(args).toString()
  const url = new URL(UPSTREAM + RPC_PREFIX + fn + (qs ? '?' + qs : ''))
  const opts = {
    method: 'GET',
    headers: {
      'x-wb-webapp-access-key': KEY,
      accept: 'application/json',
      // 环路标记：网关与上游同域部署时，域名相同不能当判据，
      // 真正的环路特征是「转发的请求又回到自己」。
      'x-schat-hop': '1',
    },
    timeout: 20000,
  }
  return new Promise((resolve, reject) => {
    const req = https.request(url, opts, (r) => {
      const chunks = []
      r.on('data', (c) => chunks.push(c))
      r.on('end', () => {
        const text = Buffer.concat(chunks).toString('utf8')
        if (r.statusCode >= 200 && r.statusCode < 300) return resolve(text)
        reject(new Error(`上游 ${r.statusCode}: ${text.slice(0, 200)}`))
      })
    })
    req.on('timeout', () => req.destroy(new Error('上游超时')))
    req.on('error', reject)
    req.end()
  })
}

// ---------------------------------------------------------------- GitHub 版本信息

// 边缘到 GitHub 的链路会间歇性重置 TLS 握手（线上实测约一半请求在 ~10s 后断）。
// 应对有三层：连接池复用（少握手）、失败重试、以及下载走已解析出的 CDN 直链。
const GH_AGENT = new https.Agent({ keepAlive: true, maxSockets: 8, keepAliveMsecs: 10000 })

/** 小体积 GET：自动跟 3 层重定向，最多读 maxBytes，防止被一个大响应拖死。 */
function httpsGet(url, { headers = {}, timeout = 12000, maxBytes = 256 * 1024, depth = 0 } = {}) {
  return new Promise((resolve, reject) => {
    if (depth > 3) return reject(new Error('重定向层数过多'))
    const req = https.request(
      url,
      { method: 'GET', headers: { 'user-agent': UA, ...headers }, timeout, agent: GH_AGENT },
      (r) => {
        const code = r.statusCode || 0
        if ([301, 302, 303, 307, 308].includes(code) && r.headers.location) {
          r.resume()
          const next = new URL(r.headers.location, url).toString()
          return httpsGet(next, { headers, timeout, maxBytes, depth: depth + 1 }).then(resolve, reject)
        }
        const chunks = []
        let n = 0
        r.on('data', (c) => {
          n += c.length
          if (n > maxBytes) {
            req.destroy(new Error('响应超过上限'))
            return
          }
          chunks.push(c)
        })
        r.on('end', () => resolve({ status: code, headers: r.headers, body: Buffer.concat(chunks) }))
        r.on('error', reject)
      }
    )
    req.on('timeout', () => req.destroy(new Error('GitHub 超时')))
    req.on('error', reject)
    req.end()
  })
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

/** 握手被重置是常态，不是异常：最多 3 次，间隔递增，仍失败才算真失败。 */
async function httpsGetRetry(url, opts) {
  let last
  for (let i = 0; i < 3; i++) {
    try {
      return await httpsGet(url, opts)
    } catch (e) {
      last = e
      await sleep(150 * (i + 1))
    }
  }
  throw last
}

/**
 * 取资产字节时必须带 `accept: application/octet-stream`，否则 API 会把资产当 JSON 元数据返回。
 * 重定向到 CDN 后这个头已经没用，但同一条链路里带着无害。
 */
function assetHeaders(extra) {
  const h = {
    'user-agent': UA,
    accept: 'application/octet-stream',
    'accept-encoding': 'identity',
    ...(extra || {}),
  }
  if (GITHUB_TOKEN) h.authorization = 'Bearer ' + GITHUB_TOKEN
  return h
}

/**
 * 资产没有 digest 时的兜底：把包整条流过去只算哈希、不留内存。
 * 只有 GitHub 上较早（digest 上线前）上传的 release 会走到这里。
 */
function hashAsset(url) {
  return new Promise((resolve, reject) => {
    const h = crypto.createHash('sha256')
    const go = (u, depth = 0) => {
      if (depth > 4) return reject(new Error('重定向层数过多'))
      const req = https.request(
        u,
        { method: 'GET', headers: assetHeaders(), timeout: 60000, agent: GH_AGENT },
        (r) => {
          const code = r.statusCode || 0
          if ([301, 302, 303, 307, 308].includes(code) && r.headers.location) {
            r.resume()
            return go(new URL(r.headers.location, u).toString(), depth + 1)
          }
          if (code !== 200) {
            r.resume()
            return reject(new Error(`资产 ${code}`))
          }
          r.on('data', (c) => h.update(c))
          r.on('end', () => resolve(h.digest('hex')))
          r.on('error', reject)
        }
      )
      req.on('timeout', () => req.destroy(new Error('资产超时')))
      req.on('error', reject)
      req.end()
    }
    go(url)
  })
}

const relCache = { at: 0, data: null, inflight: null }

async function refreshRelease() {
  const api = `https://api.github.com/repos/${GITHUB_REPO}/releases/latest`
  const headers = { accept: 'application/vnd.github+json' }
  if (GITHUB_TOKEN) headers.authorization = 'Bearer ' + GITHUB_TOKEN

  const r = await httpsGetRetry(api, { headers })
  if (r.status !== 200) throw new Error(`GitHub releases/latest 返回 ${r.status}`)
  const rel = JSON.parse(r.body.toString('utf8'))

  const asset = (rel.assets || []).find((a) => a.name === APK_ASSET)
  if (!asset) throw new Error(`latest(${rel.tag_name || '?'}) 里没有 ${APK_ASSET}`)

  // GitHub 现在直接在资产上给 digest，省掉一次整包下载。
  let sha = String(asset.digest || '')
    .replace(/^sha256:/i, '')
    .toLowerCase()
  if (!/^[0-9a-f]{64}$/.test(sha)) sha = await hashAsset(asset.browser_download_url)

  // versionCode/versionName 不在 Release 元数据里，唯一真源是 tag 处的 build.gradle.kts。
  // 优先走 api.github.com 的 contents 接口（base64），因为 raw.githubusercontent.com
  // 在部分边缘环境不可达（线上实测：releases/latest 通、raw 不通，versionCode 会退化成 0）。
  let versionCode = 0
  let versionName = ''
  const ref = String(rel.tag_name || '')
  const gradlePath = 'app/build.gradle.kts'
  const sources = [
    `https://api.github.com/repos/${GITHUB_REPO}/contents/${gradlePath}?ref=${encodeURIComponent(ref)}`,
    `https://raw.githubusercontent.com/${GITHUB_REPO}/${encodeURIComponent(ref)}/${gradlePath}`,
  ]
  for (const src of sources) {
    try {
      const t = await httpsGetRetry(src, { headers, maxBytes: 128 * 1024, timeout: 15000 })
      if (t.status !== 200) continue
      const text = t.body.toString('utf8')
      // contents 接口返回 {"content":"<base64>",...}，raw 直接是文本。
      let src_text = text
      if (text.trimStart().startsWith('{')) {
        try {
          const j = JSON.parse(text)
          if (typeof j.content === 'string') {
            src_text = Buffer.from(j.content.replace(/\s/g, ''), 'base64').toString('utf8')
          }
        } catch {
          // 不是 JSON 就按纯文本用
        }
      }
      const vc = src_text.match(/versionCode\s*=\s*(\d+)/)
      const vn = src_text.match(/versionName\s*=\s*"([^"]+)"/)
      if (vc) versionCode = Number(vc[1])
      if (vn) versionName = vn[1]
      if (versionCode && versionName) break
    } catch {
      // 换下一个源；都失败就退到 tag 名，且不硬猜 versionCode
    }
  }
  if (!versionName) versionName = String(rel.tag_name || rel.name || '').replace(/^v/i, '')

  return {
    versionCode,
    versionName,
    url: APK_PATH,
    size: Number(asset.size || 0),
    sha256: sha,
    // 原始资产列表：让 UWP/WP81 也能从同一个 release 自动认领自己的包，
    // 不必每次手工往 public/dl 里拷。
    rawAssets: (rel.assets || []).map((a) => ({
      name: a.name,
      size: a.size,
      digest: a.digest,
      browser_download_url: a.browser_download_url,
    })),
    notes: typeof rel.body === 'string' ? rel.body : '',
    // 下面三项只服务端用，不出现在响应里
    _tag: String(rel.tag_name || ''),
    // 不用 browser_download_url：那条要经过 github.com，而 github.com 在部分网络里
    // 直连不通（api.github.com / raw 通、github.com 不通，实测踩过，表现为下载卡到超时）。
    // API 资产端点 302 直接落到 release-assets.githubusercontent.com，少一跳且更稳。
    _assetUrl: `https://api.github.com/repos/${GITHUB_REPO}/releases/assets/${asset.id}`,
    _at: Date.now(),
  }
}

/** 5 分钟缓存 + 同一时刻只刷新一次 + 刷新失败用旧值兜底（stale），不让一次抖动把下载打成 502。 */
async function getRelease(force = false) {
  const now = Date.now()
  if (!force && relCache.data && now - relCache.at < RELEASE_TTL) {
    return { data: relCache.data, cache: 'hit' }
  }

  if (!relCache.inflight) {
    relCache.inflight = refreshRelease()
      .then((d) => {
        relCache.data = d
        relCache.at = Date.now()
        return d
      })
      .finally(() => {
        relCache.inflight = null
      })
  }

  try {
    return { data: await relCache.inflight, cache: 'miss' }
  } catch (e) {
    if (relCache.data) return { data: relCache.data, cache: 'stale', error: e }
    throw e
  }
}

/**
 * boot 里的 `release` 是库函数里写死的旧值（52 / Beta 3.3），和 action=version 打架，
 * 客户端若按 boot.release 判更新就会提示装旧包。这里用同一份缓存覆写掉。
 * 只在缓存已热时覆写（启动预热保证了这一点）；解析失败就原样返回，绝不阻断 boot。
 */
function withFreshRelease(text) {
  if (!relCache.data) return text
  try {
    const obj = JSON.parse(text)
    if (!obj || typeof obj !== 'object' || !obj.release) return text
    obj.release = publicRelease(relCache.data)
    return JSON.stringify(obj)
  } catch {
    return text
  }
}

// ---------------------------------------------------------------- WP8.1 包元数据

// WP8.1（Silverlight XAP）端的版本信息：从 public/SChat-WP81.json 读 code/name，
// size 与 sha256 直接对 public/SChat.xap 现算（避免 JSON 与真实文件漂移 —— 这个项目
// 历史上因为 size/sha 与文件不一致踩过三次）。文件不在就返回 code=0，
// 客户端据此判断「这一版没发 WP8.1 包」，不会误提示更新。
const WP81_META = path.join(__dirname, 'public', 'SChat-WP81.json')
const wp81Cache = { stamp: '', meta: null }

function readWp81() {
  let st
  try { st = fs.statSync(LOCAL_XAP) } catch { return null }
  if (!st.isFile() || st.size <= 0) return null

  const stamp = `${st.size}:${st.mtimeMs}`
  if (wp81Cache.meta && wp81Cache.stamp === stamp) return wp81Cache.meta

  let code = 0
  let name = ''
  try {
    const j = JSON.parse(fs.readFileSync(WP81_META, 'utf8'))
    if (j && typeof j === 'object') {
      code = Number(j.code) || 0
      name = String(j.name || '')
    }
  } catch { /* 没有 JSON 就只给 size/sha，code=0 */ }

  let sha = ''
  try { sha = crypto.createHash('sha256').update(fs.readFileSync(LOCAL_XAP)).digest('hex') } catch { }

  const meta = {
    code,
    name,
    url: XAP_PATH,
    size: st.size,
    sha256: sha,
  }
  wp81Cache.meta = meta
  wp81Cache.stamp = stamp
  return meta
}

// UWP（appx）版本信息：从 public/SChat-UWP.json 读 code/name，
// size 与 sha256 对 public/dl/SChat.appx 现算。文件不在就 code=0，
// 客户端据此判断"这一版没发 appx"，不会误提示更新。
/**
 * 从 GitHub release 资产里找 UWP 包。
 * 约定：资产名形如 SChat90602.appx，code 直接从文件名解析。
 * 目的：**不再手工把 appx 拷进 public/dl**。发版时把包传到 GitHub release，
 * 线上 server.js 会自动认到它（本地文件优先，本地没有才走这里）。
 */
function uwpAssetFromRelease() {
  const d = relCache && relCache.data
  if (!d || !Array.isArray(d.rawAssets)) return null
  for (const a of d.rawAssets) {
    const m = /^SChat(\d{4,6})\.appx$/i.exec(String(a.name || ''))
    if (!m) continue
    return {
      code: Number(m[1]),
      name: 'UWP ' + String(m[1]).replace(/^(\d)(\d)(\d)(\d)(\d)$/, '$1.$2.$3'),
      notes: String(d.notes || ''),
      url: APPX_PATH,
      size: Number(a.size || 0),
      sha256: String(a.digest || '').replace(/^sha256:/i, '').toLowerCase(),
      downloadUrl: String(a.browser_download_url || ''),
    }
  }
  return null
}

const UWP_META = path.join(__dirname, 'public', 'SChat-UWP.json')
const uwpCache = { stamp: '', meta: null }

function readUwp() {
  let st
  try { st = fs.statSync(LOCAL_APPX) } catch {
    // 本地没放包 -> 自动认领 GitHub release 里的 SChat<code>.appx
    return uwpAssetFromRelease()
  }
  if (!st.isFile() || st.size <= 0) return uwpAssetFromRelease()

  const stamp = `${st.size}:${st.mtimeMs}`
  if (uwpCache.meta && uwpCache.stamp === stamp) return uwpCache.meta

  let code = 0
  let name = ''
  let notes = ''
  try {
    const j = JSON.parse(fs.readFileSync(UWP_META, 'utf8'))
    if (j && typeof j === 'object') {
      code = Number(j.code) || 0
      name = String(j.name || '')
      // 更新内容：客户端在弹窗里直接显示，别再让用户问"这版改了什么"
      notes = String(j.notes || '')
    }
  } catch { /* 没有 JSON 就只给 size/sha，code=0 */ }

  let sha = ''
  try { sha = crypto.createHash('sha256').update(fs.readFileSync(LOCAL_APPX)).digest('hex') } catch { }

  const meta = { code, name, notes, url: APPX_PATH, size: st.size, sha256: sha }
  uwpCache.meta = meta
  uwpCache.stamp = stamp
  return meta
}

/** 对外的六个键，顺序固定；内部字段一律不外泄。 */
const publicRelease = (d) => {
  const x = readWp81()
  const u = readUwp()
  return {
    versionCode: d.versionCode,
    versionName: d.versionName,
    url: d.url,
    size: d.size,
    sha256: d.sha256,
    notes: d.notes,
    // WP8.1 客户端只认这几项；code=0 或 url 空表示这一版没发 XAP
    wp81Code: x ? x.code : 0,
    wp81Name: x ? x.name : '',
    wp81Url: x ? x.url : '',
    wp81Size: x ? x.size : 0,
    wp81Sha256: x ? x.sha256 : '',
    // UWP 客户端认这几项；code=0 或 url 空表示这一版没发 appx
    uwpCode: u ? u.code : 0,
    uwpName: u ? u.name : '',
    uwpUrl: u ? u.url : '',
    uwpSize: u ? u.size : 0,
    uwpSha256: u ? u.sha256 : '',
    uwpNotes: u ? (u.notes || '') : '',
  }
}

// ---------------------------------------------------------------- 好友关系缓存
const frCache = new Map() // token -> { at, ready, friendIds:Set, peerOfConv:{} }

async function friendCheck(token) {
  const hit = frCache.get(token)
  if (hit && Date.now() - hit.at < 60000) return hit
  try {
    const text = await callUpstream('boot', { token })
    const obj = JSON.parse(text)
    const myId = Number((obj.me && obj.me.id) || 0)
    const set = new Set()
    for (const f of (obj.friends || [])) {
      const id = Number(f.user_id || f.id || f.friend_id || 0)
      if (id > 0) set.add(id)
    }
    const map = {}
    const member = new Set()
    for (const c of (obj.chats || [])) {
      const cid = Number(c.id || c.conv_id || 0)
      let pid = Number(c.peer_id || c.to_id || c.user_id || 0)
      // peer 缺失时从 members[] 兜底取"不是我"的那个（direct 会话两人）
      if (!pid && Array.isArray(c.members)) {
        const other = c.members.find((x) => Number(x && x.id) !== myId)
        if (other) pid = Number(other.id)
      }
      if (cid > 0 && pid > 0) map[cid] = pid
      // memberOf 只记**群聊**：direct 会话的"放行"必须走好友关系，
      // 否则非好友只要曾经有过会话（历史遗留/被拉群被删）就能继续骚扰。
      const kind = String(c.kind || '')
      const memN = Array.isArray(c.members) ? c.members.length : 0
      if (cid > 0 && (kind === 'group' || memN > 2)) member.add(cid)
    }
    const rec = { at: Date.now(), ready: true, friendIds: set, peerOfConv: map, memberOf: member }
    frCache.set(token, rec)
    return rec
  } catch {
    const rec = { at: Date.now(), ready: false, friendIds: new Set(), peerOfConv: {}, memberOf: new Set() }
    frCache.set(token, rec)
    return rec
  }
}

// ---------------------------------------------------------------- 安装包直链

// GitHub 的资产端点 302 出去的是一个带 se=<过期时间> 的签名直链（约 1 小时有效）。
// 把它缓存下来，下载就不必每次都先跟 api.github.com 握手 —— 那个域名最容易被打断，
// 而 CDN 域名（release-assets.githubusercontent.com）明显更稳。
const cdnCache = { key: '', url: '', exp: 0 }

function signedExpiry(u) {
  try {
    const se = new URL(u).searchParams.get('se')
    const t = se ? Date.parse(se) : NaN
    return Number.isFinite(t) ? t : 0
  } catch {
    return 0
  }
}

/** 只取 302 的 Location，不读资产内容。 */
function assetRedirect(url) {
  return new Promise((resolve, reject) => {
    const req = https.request(
      url,
      {
        method: 'GET',
        headers: assetHeaders({ range: 'bytes=0-0' }),
        agent: GH_AGENT,
        timeout: 15000,
      },
      (r) => {
        const code = r.statusCode || 0
        const loc = r.headers.location
        r.resume()
        if ([301, 302, 303, 307, 308].includes(code) && loc) {
          return resolve(new URL(loc, url).toString())
        }
        // 没有 302 说明这个 URL 本身就能当字节源用
        if (code === 200 || code === 206) return resolve(url)
        reject(new Error(`资产解析 ${code}`))
      }
    )
    req.on('timeout', () => req.destroy(new Error('资产解析超时')))
    req.on('error', reject)
    req.end()
  })
}

async function resolveAssetUrl(data) {
  const key = data._tag + ':' + data.size + ':' + data.sha256.slice(0, 12)
  if (cdnCache.key === key && cdnCache.url && cdnCache.exp - Date.now() > 120000) {
    return cdnCache.url
  }
  for (let i = 0; i < 3; i++) {
    try {
      const u = await assetRedirect(data._assetUrl)
      cdnCache.key = key
      cdnCache.url = u
      // 没给 se 就保守按 10 分钟算
      cdnCache.exp = signedExpiry(u) || Date.now() + 10 * 60 * 1000
      return u
    } catch {
      await sleep(200 * (i + 1))
    }
  }
  // 解析不出来就直接打资产端点，让它在流式那一层自己跟 302。
  return data._assetUrl
}

const APK_HEADERS = {
  'content-type': 'application/vnd.android.package-archive',
  'content-disposition': 'attachment; filename="SChat.apk"',
  'accept-ranges': 'bytes',
  'cache-control': 'public, max-age=300',
  'access-control-allow-origin': '*',
}

/**
 * 流式转发 GitHub Release 资产：边收边发，2.2MB 也不会整包进内存。
 * HEAD 直接按缓存里的 size 回，不惊动 GitHub（-I 探活因此很快）。
 * Range 头透传，断点续传交给 GitHub，206/Content-Range 原样带回。
 */

/** 发送本地文件，支持 Range（安卓安装器与浏览器都可能带 Range）。 */
function sendFile(req, res, file, size, type, name) {
  const headers = {
    'content-type': type,
    'content-disposition': 'attachment; filename="' + name + '"',
    'accept-ranges': 'bytes',
    'cache-control': 'public, max-age=300',
    'access-control-allow-origin': '*',
  }
  const m = /^bytes=(\d*)-(\d*)$/.exec(req.headers.range || '')
  if (m) {
    let start = m[1] === '' ? null : parseInt(m[1], 10)
    let end = m[2] === '' ? null : parseInt(m[2], 10)
    if (start === null && end !== null) { start = Math.max(0, size - end); end = size - 1 }
    if (start !== null && end === null) end = size - 1
    if (start === null || start > end || start >= size) {
      res.writeHead(416, { 'content-range': 'bytes */' + size })
      return res.end()
    }
    end = Math.min(end, size - 1)
    res.writeHead(206, { ...headers, 'content-range': 'bytes ' + start + '-' + end + '/' + size, 'content-length': String(end - start + 1) })
    if (req.method === 'HEAD') return res.end()
    return fs.createReadStream(file, { start, end }).pipe(res)
  }
  res.writeHead(200, { ...headers, 'content-length': String(size) })
  if (req.method === 'HEAD') return res.end()
  return fs.createReadStream(file).pipe(res)
}


async function handleXap(req, res) {
  try {
    const st = fs.statSync(LOCAL_XAP)
    if (st.isFile() && st.size > 0) {
      return sendFile(req, res, LOCAL_XAP, st.size, 'application/octet-stream', 'SChat-WP81.xap')
    }
  } catch { /* 落空 */ }
  return json(res, 404, { error: 'WP8.1 包暂未放置', hint: '把 SChat.xap 放到 gateway/public/' })
}


async function handleAppx(req, res) {
  try {
    const st = fs.statSync(LOCAL_APPX)
    if (st.isFile() && st.size > 0) {
      return sendFile(req, res, LOCAL_APPX, st.size, 'application/vnd.ms-appx', 'SChat-UWP.appx')
    }
  } catch { /* 落空 */ }
  // 本地没有 -> 自动从 GitHub release 取（302 到资产直链）
  try {
    const a = uwpAssetFromRelease()
    if (a && a.downloadUrl) {
      res.writeHead(302, { location: a.downloadUrl, 'cache-control': 'no-store' })
      return res.end()
    }
  } catch { /* 落空 */ }
  return json(res, 404, { error: 'UWP 包暂未放置', hint: '把 SChat.exe 传成 GitHub release 资产名 SChat<code>.appx，或放到 gateway/public/dl/' })
}


/** 从 multipart/form-data 里取出第一个文件部分。够用即可，不追求完整 RFC。 */
function parseMultipart(buf, contentType) {
  const m = /boundary=(?:"([^"]+)"|([^;]+))/i.exec(contentType || '')
  if (!m) return null
  const boundary = '--' + (m[1] || m[2]).trim()
  const start = buf.indexOf(boundary)
  if (start < 0) return null
  // 头与体之间是两个 CRLF
  const headEnd = buf.indexOf('\r\n\r\n', start)
  if (headEnd < 0) return null
  const head = buf.slice(start, headEnd).toString('utf8')
  const next = buf.indexOf(boundary, headEnd + 4)
  const bodyEnd = next < 0 ? buf.length : next - 2 // 去掉尾随 CRLF
  const nameM = /filename="([^"]*)"/i.exec(head)
  const typeM = /Content-Type:\s*([^\r\n]+)/i.exec(head)
  return {
    data: buf.slice(headEnd + 4, bodyEnd),
    name: nameM ? nameM[1] : '',
    mime: typeM ? typeM[1].trim() : 'application/octet-stream',
  }
}

/**
 * 对外的绝对地址前缀。
 *
 * 平台的反向代理把 Host 改写成 127.0.0.1 再进容器（实测），直接拿 req.headers.host
 * 拼出来的图片地址就是 https://127.0.0.1/dl/blob/3 —— 手机装上去图片全是裂的。
 * 优先级：SCHAT_PUBLIC_URL > x-forwarded-host > Host（非回环时才信）> UPSTREAM 的 origin。
 */
function publicBase(req) {
  const env = String(process.env.SCHAT_PUBLIC_URL || '').trim()
  if (env) return env.replace(/\/+$/, '')
  const host = String(req.headers['x-forwarded-host'] || '').split(',')[0].trim()
  const proto = String(req.headers['x-forwarded-proto'] || '').split(',')[0].trim() || 'https'
  const loopback = /^(127\.0\.0\.1|localhost|0\.0\.0\.0|\[::1\])(:\d+)?$/i
  if (host && !loopback.test(host)) return proto + '://' + host
  const h = String(req.headers.host || '').trim()
  if (h && !loopback.test(h)) return proto + '://' + h
  try { return new URL(UPSTREAM).origin } catch { return 'https://schat.app.workbuddy.host' }
}

async function handleUpload(req, res, url) {
  if (req.method !== 'POST') return json(res, 405, { error: '只接受 POST' })
  try {
    const token = pickToken(req, url.searchParams, {})
    if (!token) return json(res, 200, { error: '请先登录' })
    const raw = await readBuffer(req, 12 * 1024 * 1024)
    const part = parseMultipart(raw, req.headers['content-type'])
    if (!part || !part.data || part.data.length === 0) return json(res, 200, { error: '没有收到文件' })
    const text = await callUpstreamPost('blob_put', {
      token,
      name: part.name.slice(0, 200),
      mime: part.mime,
      data: part.data.toString('base64'),
    })
    let obj
    try { obj = JSON.parse(text) } catch { return json(res, 502, { error: '上游返回非 JSON' }) }
    if (!obj || obj.error || !obj.id) return json(res, 200, { error: (obj && obj.error) || '上传失败' })
    // 与老站同形状：{path, size}，客户端把 path 当图片地址用
    // 【必须带 sharecode】平台网关对 /dl/blob/N 做了门禁：
    // 不带 ?sharecode= 直接 403（实测），客户端拿到裸地址就会显示图片裂开/发送失败。
    const sc = String(url.searchParams.get('sharecode') || '').trim()
    const q = sc ? ('?sharecode=' + encodeURIComponent(sc)) : ''
    return json(res, 200, {
      path: publicBase(req) + '/dl/blob/' + obj.id + q,
      size: obj.size || part.data.length,
    })
  } catch (e) {
    return json(res, 502, { error: '上传失败', detail: String(e.message || e).slice(0, 200) })
  }
}

async function handleBlob(req, res, idStr) {
  const id = Number(idStr)
  if (!Number.isInteger(id) || id <= 0) return json(res, 404, { error: '不存在' })
  try {
    const text = await callUpstreamPost('blob_get', { id })
    const obj = JSON.parse(text)
    if (!obj || obj.error || !obj.b64) return json(res, 404, { error: '不存在' })
    const buf = Buffer.from(obj.b64, 'base64')
    res.writeHead(200, {
      'content-type': obj.mime || 'application/octet-stream',
      'content-length': String(buf.length),
      'cache-control': 'public, max-age=86400',
      'access-control-allow-origin': '*',
    })
    if (req.method === 'HEAD') return res.end()
    return res.end(buf)
  } catch (e) {
    return json(res, 502, { error: '读取失败' })
  }
}

/** 读原始请求体（带上限） */
function readBuffer(req, limit) {
  return new Promise((resolve, reject) => {
    const chunks = []
    let n = 0
    req.on('data', (c) => {
      n += c.length
      if (n > limit) { reject(new Error('body too large')); req.destroy(); return }
      chunks.push(c)
    })
    req.on('end', () => resolve(Buffer.concat(chunks)))
    req.on('error', reject)
  })
}

async function handleApk(req, res) {
  // 本地文件优先 —— 见 LOCAL_APK 的注释
  try {
    const st = fs.statSync(LOCAL_APK)
    if (st.isFile() && st.size > 0) return sendFile(req, res, LOCAL_APK, st.size, 'application/vnd.android.package-archive', 'SChat.apk')
  } catch { /* 没有本地文件就走 GitHub */ }

  let data
  try {
    ;({ data } = await getRelease())
  } catch (e) {
    return json(res, 503, { error: '安装包暂不可用', detail: String(e.message || e).slice(0, 200) })
  }

  if (req.method === 'HEAD') {
    res.writeHead(200, {
      ...APK_HEADERS,
      'content-length': String(data.size || 0),
      'x-schat-release': data._tag,
      'x-schat-sha256': data.sha256,
    })
    return res.end()
  }

  const go = (u, depth, tries) => {
    if (depth > 4) {
      if (!res.headersSent) json(res, 502, { error: '资产重定向层数过多' })
      return
    }
    const headers = assetHeaders()
    if (req.headers.range) headers.range = req.headers.range

    let done = false
    const up = https.request(
      u,
      { method: 'GET', headers, timeout: 30000, agent: GH_AGENT },
      (r) => {
        const code = r.statusCode || 0
        if ([301, 302, 303, 307, 308].includes(code) && r.headers.location) {
          r.resume()
          done = true
          return go(new URL(r.headers.location, u).toString(), depth + 1, tries)
        }
        if (code !== 200 && code !== 206) {
          r.resume()
          done = true
          return json(res, 502, { error: 'GitHub 资产不可用', status: code })
        }

        done = true
        const h = { ...APK_HEADERS, 'x-schat-release': data._tag, 'x-schat-sha256': data.sha256 }
        // 长度以 GitHub 实际答复为准；Range 请求是分片长度；都没有才退回缓存里的整包大小。
        const len = r.headers['content-length'] || (code === 200 ? String(data.size || '') : '')
        if (len) h['content-length'] = String(len)
        if (r.headers['content-range']) h['content-range'] = r.headers['content-range']
        if (r.headers.etag) h.etag = r.headers.etag
        if (r.headers['last-modified']) h['last-modified'] = r.headers['last-modified']

        res.writeHead(code, h)
        pipeline(r, res, (err) => {
          if (err) res.destroy()
        })
      }
    )

    up.on('timeout', () => up.destroy(new Error('资产超时')))
    up.on('error', (e) => {
      if (done || res.headersSent) return res.destroy()
      // 握手被重置就整条链路重来（换一次签名直链），最多 3 轮。
      if (tries < 2) {
        return resolveAssetUrl(data)
          .then((fresh) => go(fresh, 0, tries + 1))
          .catch(() => go(data._assetUrl, 0, tries + 1))
      }
      console.error('[schat] 资产转发失败：' + e.message)
      json(res, 502, { error: 'GitHub 资产连接失败' })
    })
    up.end()
  }

  go(await resolveAssetUrl(data), 0, 0)
}

// ---------------------------------------------------------------- 其它路由

/**
 * admin_release：网页发版工具的上传口（tools/release-console/index.html）。
 *
 * 用途：不经过任何部署工具，直接把新的 appx 写到线上，覆盖后立即生效
 * （readUwp 按文件的 size+mtime 判断是否重读，handleAppx 每次请求都重新 stat，
 * 所以不需要重启）。请求体是安装包原始字节，其余参数放 query。
 *
 *   GET  kind=status                         当前线上版本 + 目录是否可写
 *   POST kind=appx&code=&name=&notes=&size=&sha256=
 *
 * 口令走 X-Schat-Admin-Key 请求头，不放 query —— query 会进各级访问日志。
 */
async function handleAdminRelease(req, res, url) {
  if (!ADMIN_KEY) return json(res, 503, { error: '发版接口未启用（缺少 SCHAT_ADMIN_KEY）' })

  const given = String(req.headers['x-schat-admin-key'] || '')
  // 先各自算 sha256 再定长比较：口令长度不外泄
  const keyOk =
    given.length > 0 &&
    crypto.timingSafeEqual(
      crypto.createHash('sha256').update(given, 'utf8').digest(),
      crypto.createHash('sha256').update(ADMIN_KEY, 'utf8').digest(),
    )
  if (!keyOk) {
    // 没通过也要把请求体读掉，否则对方看到的是连接被重置而不是 403
    req.resume()
    return json(res, 403, { error: '发版口令不对' })
  }

  const q = url.searchParams
  const kind = String(q.get('kind') || 'status')

  // 连通性探测（排查老站迁移失败用）：只读、只测这两个固定地址，不接受外部传入 URL。
  if (kind === 'netcheck') {
    const out = []
    for (const target of ['https://h-plus.gt.tc/auth.php', 'https://h-plus.gt.tc/backend/auth.php']) {
      const t0 = Date.now()
      try {
        const r = await httpsGetText(target, '')
        out.push({
          url: target,
          status: r.status,
          ms: Date.now() - t0,
          head: r.text.slice(0, 100),
          challenge: /slowAES|toNumbers/.test(r.text),
        })
      } catch (e) {
        out.push({ url: target, status: 0, ms: Date.now() - t0, error: String((e && e.message) || e).slice(0, 200) })
      }
    }
    // 网关登录流程真正依赖的一步：能否解出老站的 __test 挑战 cookie
    let cookieOk = false
    let cookieErr = ''
    try { cookieOk = !!(await ensureOldCookie()) } catch (e) { cookieErr = String((e && e.message) || e).slice(0, 200) }
    return json(res, 200, { ok: true, oldAuthUrl: String(process.env.SCHAT_OLD_AUTH_URL || ''), oldAuthMode: String(process.env.SCHAT_OLD_AUTH_MODE || ''), challengeCookie: cookieOk, challengeError: cookieErr, results: out })
  }

  if (kind === 'status') {
    let writable = true
    try {
      fs.accessSync(path.dirname(LOCAL_APPX), fs.constants.W_OK)
      fs.accessSync(path.dirname(UWP_META), fs.constants.W_OK)
    } catch { writable = false }
    const u = readUwp()
    return json(res, 200, {
      ok: true,
      code: u ? u.code : 0,
      name: u ? u.name : '',
      notes: u ? (u.notes || '') : '',
      size: u ? u.size : 0,
      sha256: u ? u.sha256 : '',
      writable,
      maxBytes: ADMIN_MAX_BYTES,
    })
  }

  if (kind !== 'appx') return json(res, 400, { error: '未知的 kind' })
  if (req.method !== 'POST') return json(res, 405, { error: '只接受 POST' })

  try {
    const code = Number(q.get('code'))
    if (!Number.isInteger(code) || code <= 0 || code > 9999999) {
      req.resume()
      return json(res, 400, { error: '版本号 code 不对' })
    }
    const name = String(q.get('name') || '').trim().slice(0, 80)
    if (!name) {
      req.resume()
      return json(res, 400, { error: '缺少版本名 name' })
    }
    const notes = String(q.get('notes') || '').slice(0, 2000)

    let buf
    try {
      buf = await readBuffer(req, ADMIN_MAX_BYTES)
    } catch {
      return json(res, 413, { error: '安装包超过 32MB，或上传中途断开' })
    }
    // appx 就是 zip，必须以 PK 开头
    if (buf.length < 4 || buf[0] !== 0x50 || buf[1] !== 0x4b) {
      return json(res, 400, { error: '这不是 appx（缺少 PK 文件头）' })
    }
    // 工具端算好的 size/sha256 必须与实际收到的一致，防止代理截断或传输出错
    const wantSize = Number(q.get('size') || 0)
    if (wantSize && wantSize !== buf.length) {
      return json(res, 400, { error: '文件大小与工具端不一致（' + buf.length + ' / ' + wantSize + '），上传可能被截断' })
    }
    const sha = crypto.createHash('sha256').update(buf).digest('hex')
    const wantSha = String(q.get('sha256') || '').trim().toLowerCase()
    if (wantSha && wantSha !== sha) {
      return json(res, 400, { error: 'sha256 与工具端不一致，文件在传输中损坏' })
    }

    // 先写临时文件再 rename：任何时刻线上的 SChat.appx 都是完整的包
    const tmp = LOCAL_APPX + '.uploading'
    fs.writeFileSync(tmp, buf)
    fs.renameSync(tmp, LOCAL_APPX)

    // 只改 code/name/notes，JSON 里若有别的字段原样保留
    let meta = {}
    try { meta = JSON.parse(fs.readFileSync(UWP_META, 'utf8')) || {} } catch { /* 原来没有就新建 */ }
    meta.code = code
    meta.name = name
    meta.notes = notes
    const tmpJson = UWP_META + '.uploading'
    fs.writeFileSync(tmpJson, JSON.stringify(meta, null, 2) + '\n')
    fs.renameSync(tmpJson, UWP_META)
    // 缓存按 appx 的 size+mtime 命中；mtime 精度有限，强制下一次读版本时重读
    uwpCache.stamp = ''

    console.log('[schat] admin_release: appx code=' + code + ' size=' + buf.length + ' sha256=' + sha.slice(0, 12))
    return json(res, 200, { ok: true, code, name, size: buf.length, sha256: sha })
  } catch (e) {
    console.error('[schat] admin_release 失败:', e && e.message)
    return json(res, 500, { error: '写入失败', detail: String((e && e.message) || e).slice(0, 200) })
  }
}

async function handleApi(req, res, url) {
  if (req.headers['x-schat-hop']) {
    return json(res, 200, {
      error: '转发环路：/.cloud/* 被路由到了网关自身，请检查域名归属',
      hop: 'detected',
    })
  }

  // 两种写法都认：/api?action=boot 与 /api/boot
  const seg = url.pathname.replace(/^\/api\/?/, '').replace(/\/$/, '')
  // 发版上传的请求体是安装包二进制，不能走下面按文本读、上限 256KB 的 readBody，必须在它之前分流
  if ((url.searchParams.get('action') || seg || '').trim() === 'admin_release') return handleAdminRelease(req, res, url)
  const body = req.method === 'POST' ? await readBody(req) : {}
  const action = (url.searchParams.get('action') || seg || '').trim()

  if (!action) return json(res, 400, { error: '缺少 action' })

  // 安卓 ChatApi.endpoint() 逐个候选打 ?action=ping，只认返回体里含 "build" 的那个。
  // 所以这里必须带 build，否则客户端会认为新站不可用、继续用老站。
  if (action === 'ping') {
    return json(res, 200, {
      ok: true,
      build: 'schat-gateway-' + (process.env.SCHAT_BUILD || '2026-12-10'),
      upstream: UPSTREAM,
    })
  }

  // 版本：不查库、不要 token。远程配置（GitHub）读不到时才 502。
  if (action === 'version') {
    try {
      const { data, cache } = await getRelease()
      return json(res, 200, publicRelease(data), { 'x-schat-release-cache': cache })
    } catch (e) {
      // 【重要】GitHub 限流(403)/不可达时**不能**让整个版本接口挂掉。
      // wp81*/uwp* 全部来自本地 public/*.json 与本地包，跟 GitHub 无关；
      // 一挂就会导致客户端连"有没有新版本"都问不出来，自动更新整条链断掉。
      // 用上次缓存（若有）或空值降级，仍返回 200，并把原因写进 notes。
      const fallback = (relCache && relCache.data)
        ? relCache.data
        : { versionCode: 0, versionName: '', url: APK_PATH, size: 0, sha256: '', notes: '' }
      let body
      try {
        body = publicRelease(fallback)
      } catch {
        body = { versionCode: 0, versionName: '', url: APK_PATH, size: 0, sha256: '', notes: '' }
      }
      body.notes = String(body.notes || '')
        + `\n(远程版本源暂不可用：${String((e && e.message) || e).slice(0, 80)})`
      return json(res, 200, body, { 'x-schat-release-degraded': '1' })
    }
  }

  // 插件下发：内核+插件架构里「插件」就是这份 JSON。
  // 客户端拉到后覆盖隔离存储里的那一小段，不需要重装 XAP。
  if (action === 'plugins') {
    try {
      const raw = fs.readFileSync(path.join(__dirname, 'public', 'SChat-Plugins.json'), 'utf8')
      const obj = JSON.parse(raw)
      return json(res, 200, obj, { 'cache-control': 'no-store' })
    } catch (e) {
      return json(res, 200, { version: 0, pages: [], error: '插件暂不可用' })
    }
  }

  if (action === 'apk') {
    // 302 到本站直链，不再跳旧站。
    res.writeHead(302, { location: APK_PATH, 'cache-control': 'no-store' })
    return res.end()
  }

  // 登录与迁移都发生在「还没有 session token」的时刻，所以必须排在 token 校验之前。
  if (action === 'auth_login') return handleAuthLogin(req, res, url, body)
  if (action === 'auth_migrate') return handleAuthMigrate(req, res, url, body)
  // 明文口令那条路（APK / 网页注册找回）：login / auth_lookup / register / sendCode / forgot / reset
  if (AUTH_ACTIONS.has(action.toLowerCase())) return handleAuthCompat(req, res, url, body)

  const token = pickToken(req, url.searchParams, body)
  if (!token) return json(res, 200, { error: '请先登录', action })

  // ---- 读切片：从 boot / poll 的返回体里取子集 ----
  const slice = SLICES[action]
  if (slice) {
    try {
      const args = { token }
      const since = url.searchParams.get('since')
      if (since && /^-?\d+$/.test(since)) args.since = since
      const conv = url.searchParams.get('conv')
      if (conv && /^-?\d+$/.test(conv)) args.conv = conv
      const before = url.searchParams.get('before')
      if (before && /^-?\d+$/.test(before)) args.before = before
      const text = await callUpstream(slice.from, args)
      let obj
      try { obj = JSON.parse(text) } catch { return json(res, 502, { error: '上游返回非 JSON', action }) }
      if (obj && obj.error) return json(res, 200, obj)
      let arr = obj[slice.key] !== undefined ? obj[slice.key] : []
      // 【网关侧按会话切片】上游 poll 的 conv 参数被忽略（实测返回全部会话），
      // 过去把过滤责任推给客户端 —— 客户端一忘就是"聊天页画进别的会话的消息"。
      // 这里在网关补一层：调用方显式给了 conv 才过滤，不给就照旧全量返回，
      // 因此对安卓端（sync 不带 conv）完全无影响。
      if (conv && /^-?\d+$/.test(conv) && Array.isArray(arr)) {
        const want = Number(conv)
        arr = arr.filter((m) => m && Number(m.conv_id) === want)
      }
      // 统一字段名：上游给的是 id / user_id，客户端历史上各写一套别名
      // （WP 端为了兼容反编译产物写了 msg_id|id、from_id|user_id|sender_id 三级别名）。
      // 在网关补别名，让两端能用同一套名字；原字段一律保留，不破坏老客户端。
      if (slice.key === 'messages' && Array.isArray(arr)) {
        for (const m of arr) {
          if (!m || typeof m !== 'object') continue
          if (m.msg_id === undefined && m.id !== undefined) m.msg_id = m.id
          if (m.from_id === undefined && m.user_id !== undefined) m.from_id = m.user_id
          if (m.from_name === undefined && m.username !== undefined) m.from_name = m.username
        }
      }
      return json(res, 200, { [slice.key]: arr })
    } catch (e) {
      return json(res, 502, { error: '上游失败', detail: String(e.message || e).slice(0, 200), action })
    }
  }

  // ---- 发消息前校验好友关系 ----
  // 现状：服务端 send 不检查关系，只要拿到 conv_id 就能发（实测：
  // swim111 只有 1 个好友，却挂着 10 个会话，非好友也能被骚扰）。
  // 这里在网关补一层：非好友直接拒，并给出可读原因。
  if (action === 'send') {
    try {
      const convId = Number(body.conv_id || url.searchParams.get('conv_id') || 0)
      const peerRaw = body.peer_id || url.searchParams.get('peer_id')
      if (convId > 0) {
        const who = await friendCheck(token)
        if (who && who.ready) {
          const peer = Number(peerRaw || who.peerOfConv[convId] || 0)
          // peer 为 0 表示查不到对应关系（群聊/系统会话），放行，避免误伤。
          // 另：我是该会话成员（conv_mem 里有记录）也放行——群聊本来就不是好友关系。
          if (peer > 0 && !who.friendIds.has(peer) && !who.memberOf.has(convId)) {
            return json(res, 200, {
              error: '对方还不是你的好友，先发送好友申请',
              action,
            })
          }
        }
      }
    } catch { /* 校验本身失败不阻断发送，避免误伤正常聊天 */ }
  }

  // ---- 写操作：POST 到 009 里的函数 ----
  const write = WRITE_ROUTES[action]
  if (write) {
    try {
      const payload = buildWriteArgs(write, url.searchParams, body, token)
      const text = await callUpstreamPost(write.fn, payload)
      return send(res, 200, text, 'application/json; charset=utf-8')
    } catch (e) {
      return json(res, 502, { error: '写入失败', detail: String(e.message || e).slice(0, 200), action })
    }
  }

  const route = ROUTES[action]
  if (!route) return json(res, 200, { error: '暂未实现：' + action, action, stage: 1 })

  try {
    let text = await callUpstream(route.fn, buildArgs(route, url.searchParams, body, token))
    if (route.fn === 'boot') text = withFreshRelease(text)
    return send(res, 200, text, 'application/json; charset=utf-8')
  } catch (e) {
    return json(res, 502, { error: '上游失败', detail: String(e.message || e).slice(0, 200) })
  }
}

/**
 * auth_login：用户名 + 老站那串哈希，命中返回 {user:{id,username}}。
 * 参数缺失时和「没这个人」返回同一个形状 —— 不给枚举用户名的机会。
 */
async function handleAuthLogin(req, res, url, body) {
  const args = buildTextArgs(ROUTES.auth_login, url.searchParams, body, '')
  if (!args.username || !args.pass_hash) return json(res, 200, { error: 'user_not_found' })

  try {
    const text = await callUpstream('auth_login', args)
    return send(res, 200, text, 'application/json; charset=utf-8')
  } catch (e) {
    return json(res, 502, { error: '上游失败', detail: String(e.message || e).slice(0, 200) })
  }
}

/**
 * auth_migrate：建用户 / 认领已有用户 / 记录 old_uid → new_id。
 *
 * 必须带口令：这个接口能建账号、能往 users.pass_hash 写值，裸奔等于给所有人
 * 一把「认领任意用户」的钥匙。口令只存在网关环境变量与老站配置里，APK 拿不到。
 */
async function handleAuthMigrate(req, res, url, body) {
  if (!MIGRATE_KEY) return json(res, 503, { error: '迁移接口未启用' })

  const given = String(req.headers['x-schat-migrate-key'] || url.searchParams.get('migrate_key') || '')
  const ok =
    given.length === MIGRATE_KEY.length &&
    crypto.timingSafeEqual(Buffer.from(given), Buffer.from(MIGRATE_KEY))
  if (!ok) return json(res, 403, { error: '迁移口令不对' })

  const payload = {}
  const un = body.username !== undefined ? body.username : url.searchParams.get('username')
  if (un) payload.username = String(un).slice(0, 64)

  const rawUid = body.old_uid !== undefined ? body.old_uid : url.searchParams.get('old_uid')
  const uid = Number(rawUid)
  if (Number.isFinite(uid) && uid > 0) payload.old_uid = Math.trunc(uid)

  let prof = body.profile !== undefined ? body.profile : url.searchParams.get('profile')
  if (typeof prof === 'string' && prof) {
    try {
      prof = JSON.parse(prof)
    } catch {
      return json(res, 400, { error: 'profile 不是合法 JSON' })
    }
  }
  if (prof && typeof prof === 'object' && !Array.isArray(prof)) payload.profile = prof

  if (!payload.username) return json(res, 400, { error: 'username_required' })
  if (!payload.old_uid) return json(res, 400, { error: 'old_uid_invalid' })

  try {
    const text = await callUpstreamPost('auth_migrate', payload)
    return send(res, 200, text, 'application/json; charset=utf-8')
  } catch (e) {
    return json(res, 502, { error: '上游失败', detail: String(e.message || e).slice(0, 200) })
  }
}

// ---------------------------------------------------------------- 登录 / 验证码
//
// 老客户端打的是 /backend/auth.php?action=login|register|sendCode|forgot|reset，
// 参数是**明文密码**（HPlus.kt:88-133）。所以这一层既要照旧形状回话，
// 又要把明文交给库里的 schat_verify / crypt() 去比对，不能自己拿哈希硬碰。

const MAIL_DRIVER = (process.env.SCHAT_MAIL_DRIVER || 'log').toLowerCase()
const MAIL_KEY = process.env.SCHAT_MAIL_KEY || ''
const MAIL_FROM = process.env.SCHAT_MAIL_FROM || 'SChat <no-reply@schat.local>'
const MAIL_URL = process.env.SCHAT_MAIL_URL || ''
const MAIL_SECRET = process.env.SCHAT_MAIL_SECRET || ''
// Brevo（Sendinblue）HTTPS API —— 与老站 backend/mailer.php 用的是同一家
const MAIL_BREVO_KEY = process.env.SCHAT_MAIL_BREVO_KEY || ''
const MAIL_FROM_NAME = process.env.SCHAT_MAIL_FROM_NAME || 'SChat'
const MAIL_FROM_EMAIL = process.env.SCHAT_MAIL_FROM_EMAIL || ''
const MAIL_DEV = process.env.SCHAT_MAIL_DEV === '1'
// 老站/老论坛的登录校验端点：新站没有的账号去那里问一次。
// 约定返回 {user:{id,username,...}} 或 {id,username,...}，别的格式一律当失败。
const OLD_AUTH_URL = process.env.SCHAT_OLD_AUTH_URL || ''
const OLD_AUTH_MODE = (process.env.SCHAT_OLD_AUTH_MODE || 'json').toLowerCase()

const AUTH_ACTIONS = new Set(['login', 'auth_lookup', 'register', 'sendcode', 'forgot', 'reset'])

const EMAIL_RE = /^[^@\s]+@[^@\s]+\.[^@\s]+$/
const sha256hex = (s) => crypto.createHash('sha256').update(String(s), 'utf8').digest('hex')
const sixDigits = () => String(crypto.randomInt(100000, 1000000))

/** POST JSON 到外部服务，返回 { status, text }；不跟重定向。 */
function httpsPostJson(target, payload, headers = {}, timeout = 15000) {
  const body = JSON.stringify(payload)
  const opts = {
    method: 'POST',
    headers: {
      'content-type': 'application/json',
      accept: 'application/json',
      'content-length': Buffer.byteLength(body),
      'user-agent': UA,
      ...headers,
    },
    timeout,
  }
  return new Promise((resolve, reject) => {
    const req = https.request(target, opts, (r) => {
      const chunks = []
      r.on('data', (c) => chunks.push(c))
      r.on('end', () =>
        resolve({ status: r.statusCode || 0, text: Buffer.concat(chunks).toString('utf8') })
      )
    })
    req.on('timeout', () => req.destroy(new Error('外部请求超时')))
    req.on('error', reject)
    req.write(body)
    req.end()
  })
}


/** 老站 openresty 的 slowAES 挑战：无 cookie 的请求一律回挑战页（HTML）。
 *  解法：GET 一次拿挑战页 → 解出 __test cookie → 带 cookie 重试原请求。
 *  AES-128-CBC、无 padding，key/iv/c 密文都在挑战页的 JS 里，openssl 可解。 */
const OLD_UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120 Safari/537.36'
let oldCookie = ''            // 进程内缓存，过期就再解一次
let oldCookieAt = 0

function httpsGetText(target, cookie) {
  return new Promise((resolve, reject) => {
    const req = https.request(target, {
      method: 'GET',
      headers: { 'user-agent': OLD_UA, ...(cookie ? { cookie } : {}) },
      timeout: 15000,
    }, (r) => {
      const chunks = []
      // 302 的 Set-Cookie 也可能直接带上答案
      const sc = r.headers['set-cookie']
      r.on('data', (c) => chunks.push(c))
      r.on('end', () => resolve({ status: r.statusCode || 0, text: Buffer.concat(chunks).toString('utf8'), setCookie: sc || [] }))
    })
    req.on('timeout', () => req.destroy(new Error('超时')))
    req.on('error', reject)
    req.end()
  })
}

/** 返回可用的 __test cookie；失败返回 ''。 */
async function ensureOldCookie() {
  if (oldCookie && Date.now() - oldCookieAt < 20 * 60 * 1000) return oldCookie
  const { text, setCookie } = await httpsGetText(process.env.SCHAT_OLD_AUTH_URL || 'https://h-plus.gt.tc/backend/auth.php', '')
  // 服务端直接发 cookie 的场景
  const direct = setCookie.map((c) => c.split(';')[0]).find((c) => c.startsWith('__test='))
  if (direct) { oldCookie = direct; oldCookieAt = Date.now(); return oldCookie }
  const m = /c=toNumbers\("([0-9a-f]+)"\)/.exec(text)
  const a = /var a=toNumbers\("([0-9a-f]+)"\)/.exec(text)
  const iv = /b=toNumbers\("([0-9a-f]+)"\)/.exec(text)
  if (!m || !a || !iv) return ''
  const pt = crypto.createDecipheriv('aes-128-cbc', Buffer.from(a[1], 'hex'), Buffer.from(iv[1], 'hex'))
  pt.setAutoPadding(false)
  const out = Buffer.concat([pt.update(Buffer.from(m[1], 'hex')), pt.final()]).toString('hex')
  oldCookie = '__test=' + out
  oldCookieAt = Date.now()
  return oldCookie
}

/** 表单模式：老 PHP 只认 $_POST。 */
function httpsPostForm(target, fields, headers = {}, timeout = 15000) {
  const body = new URLSearchParams(fields).toString()
  const opts = {
    method: 'POST',
    headers: {
      'content-type': 'application/x-www-form-urlencoded',
      'content-length': Buffer.byteLength(body),
      'user-agent': UA,
      ...headers,
    },
    timeout,
  }
  return new Promise((resolve, reject) => {
    const req = https.request(target, opts, (r) => {
      const chunks = []
      r.on('data', (c) => chunks.push(c))
      r.on('end', () =>
        resolve({ status: r.statusCode || 0, text: Buffer.concat(chunks).toString('utf8') })
      )
    })
    req.on('timeout', () => req.destroy(new Error('外部请求超时')))
    req.on('error', reject)
    req.write(body)
    req.end()
  })
}

/** 调 RPC 并解析成 JS 值（对象或标量，pass_hash_new 回的就是一个字符串）；失败返回 null。 */
async function rpcJson(fn, args) {
  try {
    const text = await callUpstreamPost(fn, args || {})
    const obj = JSON.parse(text)
    return obj === undefined ? null : obj
  } catch (e) {
    console.error('[schat] rpc ' + fn + ' 失败：' + e.message)
    return null
  }
}

async function sendMail(to, subject, text) {
  // Brevo：POST https://api.brevo.com/v3/smtp/email，头带 api-key。
  // 形状照抄老站 mailer.php 的 brevo_send()，只是换成 node 的 fetch。
  if (MAIL_DRIVER === 'brevo') {
    if (!MAIL_BREVO_KEY) throw new Error('未配置 SCHAT_MAIL_BREVO_KEY')
    const senderEmail = MAIL_FROM_EMAIL || MAIL_FROM.replace(/^.*<|>.*$/g, '').trim()
    const r = await httpsPostJson(
      'https://api.brevo.com/v3/smtp/email',
      {
        sender: { name: MAIL_FROM_NAME, email: senderEmail },
        to: [{ email: to }],
        subject,
        textContent: text,
      },
      { 'api-key': MAIL_BREVO_KEY }
    )
    if (r.status < 200 || r.status >= 300) throw new Error('brevo ' + r.status + ' ' + String(r.text || '').slice(0, 160))
    return
  }
  if (MAIL_DRIVER === 'resend') {
    if (!MAIL_KEY) throw new Error('未配置 SCHAT_MAIL_KEY')
    const r = await httpsPostJson(
      'https://api.resend.com/emails',
      { from: MAIL_FROM, to: [to], subject, text },
      { authorization: 'Bearer ' + MAIL_KEY }
    )
    if (r.status < 200 || r.status >= 300) throw new Error('resend ' + r.status + ' ' + r.text.slice(0, 120))
    return
  }
  if (MAIL_DRIVER === 'http') {
    if (!MAIL_URL) throw new Error('未配置 SCHAT_MAIL_URL')
    const r = await httpsPostJson(
      MAIL_URL,
      { to, subject, text },
      MAIL_SECRET ? { 'x-schat-mail-key': MAIL_SECRET } : {}
    )
    if (r.status < 200 || r.status >= 300) throw new Error('mail http ' + r.status)
    return
  }
  // log：不发信，只打日志（本地/灰度用；dev_code 由 SCHAT_MAIL_DEV=1 决定是否回给客户端）
  console.log('[schat] mail(log) -> ' + to + ' | ' + subject + '\n' + text)
}

/** 用明文换会话：库里比对 + 发 token + 回写 cookie。 */
async function mintSession(res, login, pass, extra) {
  const r = await rpcJson('auth_token', { username: login, pass_hash: pass })
  if (!r || !r.ok) return null
  res.setHeader(
    'set-cookie',
    'schat_token=' + r.token + '; Path=/; Max-Age=2592000; HttpOnly; SameSite=Lax'
  )
  return { token: r.token, user_id: r.user_id, ...(extra || {}) }
}

/** 去老站问一次账号。回来的是老站的 user_id，正好当 auth_migrate 的 old_uid。 */
async function lookupOld(login, pass) {
  if (!OLD_AUTH_URL) return null
  try {
    // 老站 openresty 的 slowAES 门：无 __test cookie 的请求一律回挑战页（HTML），
    // JSON.parse 必炸。先解一次挑战拿 cookie，再带着它问。
    const ck = await ensureOldCookie().catch(() => '')
    const headers = ck ? { cookie: ck } : {}
    // 老站 auth.php 读的是 $_GET['action']：action 必须在 URL query 里，JSON body 它不认
    // （body 里的 action 只作保留）。实测：打裸 auth.php → 404 {"error":"未知操作"}。
    const postUrl = OLD_AUTH_URL + '?action=login'
    let r =
      OLD_AUTH_MODE === 'form'
        ? await httpsPostForm(postUrl, { action: 'login', login, password: pass }, { ...headers, 'user-agent': OLD_UA })
        : await httpsPostJson(postUrl, { action: 'login', login, password: pass }, { ...headers, 'user-agent': OLD_UA })
    // cookie 失效（又给了挑战页）→ 重新解一次再试
    if (r.text.includes('slowAES') || !(r.text || '').trim().startsWith('{')) {
      oldCookie = ''
      const ck2 = await ensureOldCookie().catch(() => '')
      if (ck2) {
        r = OLD_AUTH_MODE === 'form'
          ? await httpsPostForm(postUrl, { action: 'login', login, password: pass }, { cookie: ck2, 'user-agent': OLD_UA })
          : await httpsPostJson(postUrl, { action: 'login', login, password: pass }, { cookie: ck2, 'user-agent': OLD_UA })
      }
    }
    if (r.status < 200 || r.status >= 300) return null
    const j = JSON.parse(r.text)
    if (j && j.error) return null
    const u = (j && j.user) || j
    const id = Number(u && (u.id ?? u.uid))
    const username = String((u && (u.username || u.name)) || '')
    if (!Number.isFinite(id) || id < 0 || !username) return null
    // 老站的「配置创建者」是虚拟账号，故意回 id=0（不查库，盐+bcrypt 写死在 config）。
    // 它是合法登录成功，不能当失败扔掉。给它一个不与真实老 uid 冲突的稳定 old_uid：
    // 0 会撞掉映射表语义，用 1e15 段（真实 uid 是小整数，永远到不了这里）。
    const oldUid = id === 0 ? 1e15 : Math.trunc(id)
    return { old_uid: oldUid, username, avatar: String(u.avatar || ''), email: String(u.email || '') }
  } catch (e) {
    console.error('[schat] 老站校验失败：' + e.message)
    return null
  }
}

/**
 * 登录：本地优先，本地没有再去老站认领（认领 = auth_migrate，顺手把密码哈希成 bcrypt 存下来）。
 * 返回 {ok:true,user,token,migrated} 或 {ok:false,error}。
 */
async function loginFlow(res, login, pass) {
  const local = await rpcJson('auth_lookup', { login, pass })
  if (local && local.ok && local.user) {
    const s = await mintSession(res, login, pass)
    if (!s) return { ok: false, error: '登录失败' }
    return { ok: true, user: local.user, token: s.token, migrated: false }
  }

  const old = await lookupOld(login, pass)
  if (!old) {
    // 不区分「本地没有」和「老站说密码错」—— 两句话不一样就等于给了枚举用户名的接口
    return { ok: false, error: '账号或密码不对' }
  }

  const hashed = await rpcJson('pass_hash_new', { p_plain: pass })
  const prof = { pass_hash: typeof hashed === 'string' ? hashed : '', avatar: old.avatar, email: old.email }
  const m = await rpcJson('auth_migrate', { username: old.username, old_uid: old.old_uid, profile: prof })
  if (!m || m.error) return { ok: false, error: '账号迁移失败' }

  const s = await mintSession(res, old.username, pass)
  if (!s) return { ok: false, error: '登录失败' }

  return {
    ok: true,
    user: { id: m.new_id ?? m.id, username: old.username },
    token: s.token,
    migrated: true,
  }
}

/** 发验证码：写库 + 发信。scene = register | reset。 */
async function issueCode(res, scene, email) {
  const addr = String(email || '').trim().toLowerCase()
  if (!EMAIL_RE.test(addr)) return { ok: false, error: '邮箱格式不对' }

  const code = sixDigits()
  const r = await rpcJson('code_issue', { p_addr: addr, p_scene: scene, p_hash: sha256hex(code), p_ttl: 600 })
  if (!r) return { ok: false, error: '服务暂不可用' }
  if (r.error === 'too_frequent') return { ok: false, error: '发送太频繁，请 1 分钟后再试' }
  if (r.error) return { ok: false, error: '发送失败' }

  const subject = 'SChat 验证码'
  const text =
    '你在 SChat 的验证码是：' + code + '\n' +
    '10 分钟内有效，请勿泄露给他人。\n\n' +
    '如果不是你本人操作，忽略这封邮件即可。'
  try {
    await sendMail(addr, subject, text)
  } catch (e) {
    console.error('[schat] 发信失败：' + e.message)
    // 发信失败不把码废掉：修好通道后同一个码还能用；客户端这次拿不到就重发。
    return { ok: false, error: '邮件发送失败，请稍后再试' }
  }
  return { ok: true, message: '验证码已发送（10 分钟内有效）。', dev_code: MAIL_DEV ? code : '' }
}

/**
 * /backend/auth.php 与 /api?action=login… 共用。保持老站的响应形状：
 *   {user:{id,username,...}} / {error} / {message, dev_code}
 */
async function handleAuthCompat(req, res, url, body) {
  const action = String(url.searchParams.get('action') || body.action || '').trim().toLowerCase()
  const q = (k) => {
    const v = url.searchParams.get(k)
    if (v !== null) return v
    return body[k] !== undefined && body[k] !== null ? String(body[k]) : ''
  }

  if (action === 'login' || action === 'auth_lookup') {
    const login = (q('login') || q('username') || '').trim()
    const pass = q('password') || q('pass') || ''
    if (!login || !pass) return json(res, 200, { error: '请填写账号和密码' })
    const r = await loginFlow(res, login, pass)
    if (!r.ok) return json(res, 200, { error: r.error })
    if (action === 'auth_lookup') {
      return json(res, 200, { ok: true, user: r.user, migrated: r.migrated, token: r.token })
    }
    return json(res, 200, {
      user: { id: r.user.id, username: r.user.username, avatar: '', bio: '' },
      token: r.token,
      migrated: r.migrated,
    })
  }

  // 改资料（昵称 / 签名 / 头像）。客户端 MePage 打的就这个 action，
  // 之前这里没实现，所以「保存资料」永远失败。
  if (action === 'profile' || action === 'update_profile') {
    const tk = String(req.headers['x-schat-token'] || q('token') || '').trim()
    if (!tk) return json(res, 200, { error: '请先登录' })
    const payload = { token: tk }
    const uname = q('username').trim()
    if (uname) payload.username = uname.slice(0, 32)
    if (url.searchParams.get('bio') !== null || body.bio !== undefined) {
      payload.bio = q('bio').slice(0, 500)
    }
    if (url.searchParams.get('avatar') !== null || body.avatar !== undefined) {
      payload.avatar = q('avatar').slice(0, 500)
    }
    try {
      const text = await callUpstreamPost('user_update', payload)
      return send(res, 200, text, 'application/json; charset=utf-8')
    } catch (e) {
      return json(res, 200, { error: '保存失败', detail: String(e.message || e).slice(0, 200) })
    }
  }

  if (action === 'sendcode' || action === 'register_code') {
    const r = await issueCode(res, 'register', q('email'))
    if (!r.ok) return json(res, 200, { error: r.error })
    return json(res, 200, { message: r.message, dev_code: r.dev_code })
  }

  if (action === 'forgot' || action === 'reset_code') {
    const email = q('email').trim().toLowerCase()
    const r = await issueCode(res, 'reset', email)
    // 找回密码不暴露「邮箱是否注册过」：无论结果都回同一句话
    if (!r.ok && r.error && r.error !== '邮箱格式不对') {
      return json(res, 200, { message: '若该邮箱已注册，验证码已发送（10 分钟内有效）。', dev_code: '' })
    }
    if (!r.ok) return json(res, 200, { error: r.error })
    return json(res, 200, { message: r.message, dev_code: r.dev_code })
  }

  if (action === 'register') {
    const username = q('username').trim()
    const email = q('email').trim().toLowerCase()
    const password = q('password')
    const code = q('code').trim()
    if (!username || !email || !password || !code) {
      return json(res, 200, { error: '请填写用户名、邮箱、密码和验证码' })
    }
    if (!/^\d{6}$/.test(code)) return json(res, 200, { error: '验证码为 6 位数字' })

    const hashed = await rpcJson('pass_hash_new', { p_plain: password })
    if (typeof hashed !== 'string' || !hashed) return json(res, 200, { error: '服务暂不可用' })

    const r = await rpcJson('auth_register', {
      p_username: username,
      p_email: email,
      p_passhash: hashed,
      p_codehash: sha256hex(code),
    })
    if (!r || r.error) return json(res, 200, { error: (r && r.error) || '注册失败' })

    const s = await mintSession(res, username, password)
    if (!s) return json(res, 200, { error: '注册成功但登录失败，请手动登录' })
    return json(res, 200, {
      user: { id: r.user.id, username: r.user.username, avatar: '', bio: '' },
      token: s.token,
    })
  }

  if (action === 'reset') {
    const email = q('email').trim().toLowerCase()
    const code = q('code').trim()
    const password = q('password')
    if (!email || !code || !password) return json(res, 200, { error: '请填写邮箱、验证码和新密码' })
    if (!/^\d{6}$/.test(code)) return json(res, 200, { error: '验证码为 6 位数字' })

    const hashed = await rpcJson('pass_hash_new', { p_plain: password })
    if (typeof hashed !== 'string' || !hashed) return json(res, 200, { error: '服务暂不可用' })

    const r = await rpcJson('auth_reset', {
      p_addr: email,
      p_codehash: sha256hex(code),
      p_passhash: hashed,
    })
    if (!r || r.error) return json(res, 200, { error: (r && r.error) || '重置失败' })
    return json(res, 200, { ok: true, message: '密码已重置，请用新密码登录' })
  }

  return json(res, 200, { error: '暂未实现：' + (action || '(empty)') })
}

function serveStatic(res, file) {
  const full = path.join(STATIC_DIR, file)
  fs.readFile(full, (err, buf) => {
    if (err) return json(res, 404, { error: '页面不存在' })
    send(res, 200, buf.toString('utf8'), 'text/html; charset=utf-8')
  })
}

// /dl/ 下的静态附件：目前只放行 .wuts（ImMobile WUTScript 启动器）。
// 按字节原样发、不猜编码；content-type 用 octet-stream，浏览器点了就是下载。
function serveDlFile(res, name) {
  fs.readFile(path.join(STATIC_DIR, 'dl', name), (err, buf) => {
    if (err) return json(res, 404, { error: '页面不存在' })
    send(res, 200, buf.toString('utf8'), 'application/octet-stream; charset=utf-8', {
      'content-disposition': 'attachment; filename*=UTF-8\'\'' + encodeURIComponent(name),
    })
  })
}

const server = http.createServer(async (req, res) => {
  if (req.method === 'OPTIONS') {
    res.writeHead(204, {
      'access-control-allow-origin': '*',
      'access-control-allow-headers': '*',
      'access-control-allow-methods': 'GET,POST,HEAD,OPTIONS',
    })
    return res.end()
  }

  const url = new URL(req.url, 'http://localhost')
  const p = url.pathname

  // 安装包直链：公开，不需要 token（平台那道分享口令仍挡在前面）。
  if (p.toLowerCase() === APK_PATH.toLowerCase()) return handleApk(req, res)
  if (p.toLowerCase() === XAP_PATH.toLowerCase()) return handleXap(req, res)
  // UWP 安装包直链（自动更新用）。之前只挂了 apk/xap，appx 落到下面的
  // /dl/*.wuts 白名单之外，于是返回 openresty 的纯文本 404 ——
  // 客户端自动更新下载必然失败。
  if (p.toLowerCase() === APPX_PATH.toLowerCase()) return handleAppx(req, res)

  // /dl/ 下的静态附件：只放行 .wuts（ImMobile WUTScript 启动器）。
  // URL 里是百分号编码，先解码；名字段不允许目录穿越。
  if (p.startsWith('/dl/') && p.toLowerCase().endsWith('.wuts')) {
    const name = decodeURIComponent(p.slice('/dl/'.length))
    if (!name || name.includes('/') || name.includes('\\') || name.includes('..')) {
      return json(res, 404, { error: '未开放' })
    }
    return serveDlFile(res, name)
  }

  // 静态页只有这两个，别的地方不加。
  if (STATIC[p]) return serveStatic(res, STATIC[p])

  // API 全部挂在 /api 下；/api 后面带不带东西都算。
  if (p === '/api' || p.startsWith('/api/')) return handleApi(req, res, url)

  // 兼容口：老客户端把聊天接口路径写死成 /touch.php（安卓 ChatApi.candidates、
  // WP8.1 Api.TOUCH 都是）。把它当 /api 处理，客户端就只需要换域名，不必改路径。
  if (p === '/touch.php' || p === '/touch') return handleApi(req, res, url)

  // 老客户端上传附件打的是 /backend/api.php?r=upload-attachment（安卓 ChatApi.upload、
  // WP8.1 Api.UploadAttachment 都写死了这条）。迁移后新站没有它，客户端发图会 502。
  // 这里按老形状提供：收 multipart → 存进 blobs 表 → 回 {path, size}。
  if (p === '/backend/api.php' && (url.searchParams.get('r') || '') === 'upload-attachment') {
    return handleUpload(req, res, url)
  }
  // 附件回读
  if (p.startsWith('/dl/blob/')) return handleBlob(req, res, p.slice('/dl/blob/'.length))

  // 老客户端把登录/注册写死在 /backend/auth.php 上（HPlus.kt），
  // 这一条是给它留的兼容口，参数与响应形状都照老 PHP。
  if (p === '/backend/auth.php' || p === '/backend/auth') return handleAuthCompat(req, res, url, req.method === 'POST' ? await readBody(req) : {})

  // 根路径与其它路径一律不接 —— 根路径的呈现归平台和既有页面，
  // 这里只给一个不带任何内容的 404，避免把域名根变成 API 出口。
  return json(res, 404, { error: '未开放', path: p })
})

server.listen(PORT, '0.0.0.0', () => {
  console.log(
    '[schat] gateway 0.0.0.0:' +
      PORT +
      ' -> ' +
      UPSTREAM +
      ' | release: ' +
      GITHUB_REPO +
      ' | api at /api, apk at ' +
      APK_PATH
  )
  // 预热 + 后台续杯：边缘到 GitHub 一次要 1-10 秒（且可能失败），
  // 不能让用户等。每 4 分钟在后台刷新一次，缓存（5 分钟）几乎永远是热的，
  // 刷新失败也只会停在旧值上，下载链接不会因此断掉。
  const warm = () =>
    getRelease(true).catch((e) => console.error('[schat] 版本信息刷新失败（沿用旧值）：' + e.message))
  warm()
  setInterval(warm, 4 * 60 * 1000).unref()
})
