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

const GITHUB_REPO = process.env.SCHAT_GH_REPO || 'asdfasdfasdfasdfasdf111/SChat'
const GITHUB_TOKEN = process.env.SCHAT_GH_TOKEN || ''
const APK_ASSET = 'SChat.apk'
const APK_PATH = '/dl/SChat.apk'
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
  poll: { fn: 'poll', args: ['since', 'conv', 'full', 'token'] },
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
  send:     { fn: 'send',        args: { conv_id: 'int', kind: 'str', text: 'str', file_name: 'str', file_size: 'int', file_hash: 'str', client_id: 'str' } },
  start:    { fn: 'conv_start',  args: { user_id: 'int' }, rename: { user_id: 'peer' } },
  group:    { fn: 'group_create', args: { title: 'str', members: 'arr' } },
  leave:    { fn: 'group_leave', args: { conv_id: 'int' } },
  dissolve: { fn: 'group_leave', args: { conv_id: 'int' } },
  recall:   { fn: 'msg_recall',  args: { msg_id: 'int' } },
  request:  { fn: 'friend_request', args: { to_id: 'int', note: 'str' } },
  accept:   { fn: 'friend_answer', args: { id: 'int' }, rename: { id: 'req_id' }, fixed: { accept: true } },
  decline:  { fn: 'friend_answer', args: { id: 'int' }, rename: { id: 'req_id' }, fixed: { accept: false } },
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
    if (kind === 'int') {
      if (!/^-?\d+$/.test(String(v))) continue
      v = Number(v)
    } else if (kind === 'str') {
      v = String(v).slice(0, 4000)
    } else if (kind === 'arr') {
      v = Array.isArray(v) ? v.map(String) : String(v).split(',').map((x) => x.trim()).filter(Boolean)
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

/** 对外的六个键，顺序固定；内部字段一律不外泄。 */
const publicRelease = (d) => ({
  versionCode: d.versionCode,
  versionName: d.versionName,
  url: d.url,
  size: d.size,
  sha256: d.sha256,
  notes: d.notes,
})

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
async function handleApk(req, res) {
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

async function handleApi(req, res, url) {
  if (req.headers['x-schat-hop']) {
    return json(res, 200, {
      error: '转发环路：/.cloud/* 被路由到了网关自身，请检查域名归属',
      hop: 'detected',
    })
  }

  // 两种写法都认：/api?action=boot 与 /api/boot
  const seg = url.pathname.replace(/^\/api\/?/, '').replace(/\/$/, '')
  const body = req.method === 'POST' ? await readBody(req) : {}
  const action = (url.searchParams.get('action') || seg || '').trim()

  if (!action) return json(res, 400, { error: '缺少 action' })

  if (action === 'ping') return json(res, 200, { ok: true, upstream: UPSTREAM })

  // 版本：不查库、不要 token。远程配置（GitHub）读不到时才 502。
  if (action === 'version') {
    try {
      const { data, cache } = await getRelease()
      return json(res, 200, publicRelease(data), { 'x-schat-release-cache': cache })
    } catch (e) {
      return json(res, 502, { error: '版本信息暂不可用', detail: String(e.message || e).slice(0, 200) })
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
      const text = await callUpstream(slice.from, args)
      let obj
      try { obj = JSON.parse(text) } catch { return json(res, 502, { error: '上游返回非 JSON', action }) }
      if (obj && obj.error) return json(res, 200, obj)
      return json(res, 200, { [slice.key]: obj[slice.key] !== undefined ? obj[slice.key] : [] })
    } catch (e) {
      return json(res, 502, { error: '上游失败', detail: String(e.message || e).slice(0, 200), action })
    }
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

function serveStatic(res, file) {
  const full = path.join(STATIC_DIR, file)
  fs.readFile(full, (err, buf) => {
    if (err) return json(res, 404, { error: '页面不存在' })
    send(res, 200, buf.toString('utf8'), 'text/html; charset=utf-8')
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

  // 静态页只有这两个，别的地方不加。
  if (STATIC[p]) return serveStatic(res, STATIC[p])

  // API 全部挂在 /api 下；/api 后面带不带东西都算。
  if (p === '/api' || p.startsWith('/api/')) return handleApi(req, res, url)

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
