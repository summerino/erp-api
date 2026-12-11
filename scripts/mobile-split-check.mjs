// Equivalence check for moving the phone-app endpoints into ERP.Mobile.API.
// Calls every GET the phone app (../mobile) uses, as each demo role, and records status + body.
//   node scripts/mobile-split-check.mjs record <apiUrl> <file>
//   node scripts/mobile-split-check.mjs compare <apiUrl> <file>   (exits 1 on any difference)
// Also checks that the web API still answers its own login and stops serving the mobile login when WEB_API is set.
import fs from 'node:fs'
import path from 'node:path'

const [mode, base, file] = process.argv.slice(2)
if (!['record', 'compare'].includes(mode) || !base || !file) {
  console.error('usage: mobile-split-check.mjs record|compare <apiUrl> <file>')
  process.exit(2)
}
const password = process.env.DEMO_MOBILE_PASSWORD ?? 'demo1234'
const appSrc = path.resolve(import.meta.dirname, '../../mobile/src')

const roles = {
  sales: { user: 'penjual@erp.dev', type: 2, login: '/mobile-auth/login', dirs: ['views/sales', 'views/Account.vue'] },
  warehouse: { user: 'gudang@erp.dev', type: 4, login: '/mobile-auth/login', dirs: ['views/warehouse', 'views/Account.vue'] },
  customer: { user: 'pelanggan@erp.dev', login: '/mobile-customer-auth/login', dirs: ['views/customer', 'views/Account.vue'] },
}
// Endpoints that only answer with a key; the values exist in the seeded demo data.
const params = {
  '/mobile/deliveryplanmobile/item': { code: 'SJ-261210-00001' },
  '/mobile/customerorder/promotion-discount': { itemId: 1, itemCatId: 1, qty: 1, unitId: 1 },
  '/mobile/customerorder/promotion-freegood': { itemId: 1, itemCatId: 1, qty: 1, unitId: 1 },
  '/mobile/customerorder/tax': { taxId: 1 },
}

function endpoints(dirs) {
  const found = new Set()
  const walk = (p) => {
    if (fs.statSync(p).isDirectory()) return fs.readdirSync(p).forEach((f) => walk(path.join(p, f)))
    if (!/\.(vue|js)$/.test(p)) return
    for (const m of fs.readFileSync(p, 'utf8').matchAll(/\bget\('(\/[a-zA-Z0-9/-]+)'/g)) found.add(m[1])
  }
  dirs.forEach((d) => walk(path.join(appSrc, d)))
  return [...found].sort()
}

async function login(r) {
  const res = await fetch(base + r.login, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username: r.user, password, type: r.type }),
  })
  const body = await res.json().catch(() => ({}))
  if (!body.accessToken) throw new Error(`${r.user}: login failed with ${res.status}`)
  return body.accessToken
}

const result = {}
for (const [name, r] of Object.entries(roles)) {
  const token = await login(r)
  for (const ep of endpoints(r.dirs)) {
    const q = new URLSearchParams({ lastUpdate: '2000-01-01T00:00:00', ...(params[ep] ?? {}) })
    const res = await fetch(`${base}${ep}?${q}`, { headers: { Authorization: `Bearer ${token}` } })
    result[`${name} ${ep}`] = { status: res.status, body: await res.text() }
  }
}

let failed = false
if (process.env.WEB_API) {
  const web = process.env.WEB_API
  // An unknown route answers 401 there (the fallback policy wants a login), so check that a real mobile login gets no token.
  const stillServed = await fetch(`${web}/mobile-auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ username: roles.sales.user, password, type: 2 }) })
  const token = (await stillServed.json().catch(() => ({}))).accessToken
  if (token) { console.error('web API still serves /mobile-auth/login'); failed = true }
  const health = await fetch(`${web}/health`)
  if (!health.ok) { console.error(`web API /health answered ${health.status}`); failed = true }
}

if (mode === 'record') {
  fs.writeFileSync(file, JSON.stringify(result, null, 1))
  console.log(`recorded ${Object.keys(result).length} responses`)
} else {
  const before = JSON.parse(fs.readFileSync(file, 'utf8'))
  for (const key of new Set([...Object.keys(before), ...Object.keys(result)])) {
    const a = before[key], b = result[key]
    if (!a || !b || a.status !== b.status || a.body !== b.body) {
      failed = true
      console.error(`DIFF ${key}: ${a?.status} -> ${b?.status}${a && b && a.status === b.status ? ' (body differs)' : ''}`)
    }
  }
  console.log(failed ? 'differences found' : `same: ${Object.keys(result).length} responses match`)
}
process.exit(failed ? 1 : 0)
