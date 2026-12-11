// Equivalence check for the back-office API after the mobile split: calls every GET route without a path id
// declared in ERP.Web.API/Controllers on two running builds and compares status + body.
//   node scripts/web-split-check.mjs <oldApiUrl> <newApiUrl>     (exits 1 on any difference)
// Logs in as the public demo user (DEMO_USERNAME / DEMO_PASSWORD, default demo@erp.dev / demo1234).
import fs from 'node:fs'
import path from 'node:path'

const [oldBase, newBase] = process.argv.slice(2)
if (!oldBase || !newBase) {
  console.error('usage: web-split-check.mjs <oldApiUrl> <newApiUrl>')
  process.exit(2)
}
const username = process.env.DEMO_USERNAME ?? 'demo@erp.dev'
const password = process.env.DEMO_PASSWORD ?? 'demo1234'
const controllers = path.resolve(import.meta.dirname, '../ERP.Web.API/Controllers')

function routes() {
  const found = new Set()
  const walk = (p) => {
    if (fs.statSync(p).isDirectory()) return fs.readdirSync(p).forEach((f) => walk(path.join(p, f)))
    if (!p.endsWith('Controller.cs')) return
    const src = fs.readFileSync(p, 'utf8')
    const name = path.basename(p, 'Controller.cs')
    const prefix = (src.match(/\[Route\("([^"]*)"\)\]\s*(?:\[[^\]]*\]\s*)*public\s+class/) ?? [])[1]
    if (prefix === undefined) return
    const base = prefix.replace('[controller]', name)
    for (const m of src.matchAll(/\[HttpGet(?:\("([^"]*)"\))?\]\s*(?:\[[^\]]*\]\s*)*public[^(]*\s(\w+)\s*\(([^)]*)\)/g)) {
      const [, template = '', action, args] = m
      if (template.includes('{') || /\[From(Route|Body)\]/.test(args)) continue // needs an id or a body
      const sub = template.replace('[action]', action)
      found.add(('/' + [base, sub].filter(Boolean).join('/')).toLowerCase())
    }
  }
  walk(controllers)
  return [...found].sort()
}

async function token(base) {
  const res = await fetch(base + '/auth/login', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username, password }),
  })
  const body = await res.json().catch(() => ({}))
  if (!body.accessToken) throw new Error(`${base}: demo login failed with ${res.status}`)
  return body.accessToken
}

// List endpoints take optional paging and filter values; one fixed page keeps both answers comparable.
const query = '?skip=0&take=20'
const normalize = (body) => body.replace(/"utcTime":"[^"]*"/, '"utcTime":""')
const list = routes()
const [oldToken, newToken] = [await token(oldBase), await token(newBase)]
let differences = 0
const statuses = {}
for (const r of list) {
  const [a, b] = await Promise.all([
    fetch(oldBase + r + query, { headers: { Authorization: `Bearer ${oldToken}` } }).then(async (x) => [x.status, normalize(await x.text())]),
    fetch(newBase + r + query, { headers: { Authorization: `Bearer ${newToken}` } }).then(async (x) => [x.status, normalize(await x.text())]),
  ])
  statuses[b[0]] = (statuses[b[0]] ?? 0) + 1
  if (a[0] !== b[0] || a[1] !== b[1]) {
    differences++
    console.error(`DIFF ${r}: ${a[0]} -> ${b[0]}${a[0] === b[0] ? ' (body differs)' : ''}`)
  }
}
console.log(`new build statuses: ${JSON.stringify(statuses)}`)
console.log(differences ? `${differences} of ${list.length} routes differ` : `same: ${list.length} routes match`)
process.exit(differences ? 1 : 0)
