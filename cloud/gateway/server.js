'use strict'

// SChat HTTP 路由层。
//
// 只做协议翻译：把客户端 `?action=boot&since=…` 翻成云数据面
// `/.cloud/database/rest/rpc/boot?since=…`。不碰数据库、不做业务判断、不缓存。
//
// 三条硬约束（不要在这里改回去）：
//   1. 路由只挂 /api，根路径不挂任何东西 —— 根路径归平台与既有页面。
//   2. 静态页只允许 /dl 与 /reg 两处。
//   3. 访问密钥只从环境变量 SCHAT_CLOUD_KEY 读，源码里不留默认值，更不许进客户端。

const http = require('node:http')
const https = require('node:https')
const fs = require('node:fs')
const path = require('node:path')

const PORT = Number(process.env.PORT || 3000)
const UPSTREAM = process.env.SCHAT_UPSTREAM || 'https://schat.app.workbuddy.host'
const RPC_PREFIX = '/.cloud/database/rest/rpc/'
const KEY = process.env.SCHAT_CLOUD_KEY || ''

if (!KEY) {
  console.error('[schat] 缺少环境变量 SCHAT_CLOUD_KEY，拒绝启动（密钥不写进源码）')
  process.exit(1)
}

// 版本信息：action=version / action=apk 用，和现网 backend-chat-live.php 的 release 一致。
const RELEASE = {
  versionCode: 52,
  versionName: 'Beta 3.3',
  url: 'backend/uploads/attachments/SChat-bate3.3.apk.bin',
  size: 2248665,
  notes: '',
}

// action -> 上游函数名 + 允许透传的参数（顺序无关，只做白名单）
const ROUTES = {
  boot: { fn: 'boot', args: ['since', 'token'] },
  poll: { fn: 'poll', args: ['since', 'conv', 'full', 'token'] },
  recalls: { fn: 'recalls', args: ['conv', 'token'] },
}

const STATIC_DIR = path.join(__dirname, 'public')
const STATIC = {
  '/dl': 'dl.html',
  '/reg': 'reg.html',
}

function send(res, code, body, type) {
  const payload = typeof body === 'string' ? body : JSON.stringify(body)
  res.writeHead(code, {
    'content-type': type || 'application/json; charset=utf-8',
    'access-control-allow-origin': '*',
    'access-control-allow-headers': '*',
    'access-control-allow-methods': 'GET,POST,OPTIONS',
    'cache-control': 'no-store',
    'content-length': Buffer.byteLength(payload),
  })
  res.end(payload)
}

const json = (res, code, obj) => send(res, code, obj, 'application/json; charset=utf-8')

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

  if (action === 'version') return json(res, 200, RELEASE)
  if (action === 'apk') {
    // 安装包还在旧站，先 302 过去；迁到 Storage 后改成直链。
    res.writeHead(302, { location: 'https://h-plus.gt.tc/' + RELEASE.url })
    return res.end()
  }

  const route = ROUTES[action]
  if (!route) return json(res, 200, { error: '暂未实现：' + action, action, stage: 1 })

  const token = pickToken(req, url.searchParams, body)
  if (!token) return json(res, 200, { error: '请先登录', action })

  try {
    const text = await callUpstream(route.fn, buildArgs(route, url.searchParams, body, token))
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
      'access-control-allow-methods': 'GET,POST,OPTIONS',
    })
    return res.end()
  }

  const url = new URL(req.url, 'http://localhost')
  const p = url.pathname

  // 静态页只有这两个，别的地方不加。
  if (STATIC[p]) return serveStatic(res, STATIC[p])

  // API 全部挂在 /api 下；/api 后面带不带东西都算。
  if (p === '/api' || p.startsWith('/api/')) return handleApi(req, res, url)

  // 根路径与其它路径一律不接 —— 根路径的呈现归平台和既有页面，
  // 这里只给一个不带任何内容的 404，避免把域名根变成 API 出口。
  return json(res, 404, { error: '未开放', path: p })
})

server.listen(PORT, '0.0.0.0', () => {
  console.log('schat gateway on 0.0.0.0:' + PORT + ' -> ' + UPSTREAM + ' (api only at /api)')
})
