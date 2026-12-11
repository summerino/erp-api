# ERP Revival Notes

Running log of decisions, problems and fixes. Copied into both repos; server names and the admin password are left out.

## 2026-12-02 — Phase 1 audit (read-only)

### Stack
- **API** (`erp-api`, branch `development`, last commit 2024-05-21): ASP.NET Core **.NET 8** (EOL 2026-11-10), EF Core 8 on **SQL Server**, 3 projects (`ERP.Web.API`, `ERP.Entity`, `ERP.Common`).
  - Multi-tenant: `CatalogContext` (tenants and users) plus one `TenantContext` DB per tenant. Tenant DB credentials are stored in the catalog `Tenant` table.
  - Migrations and JSON seeds run automatically on startup (`Program.cs` → `CatalogMigrationService`, `ShardingService`).
  - Heavy T-SQL: 98 views, 44 stored procedures and 3 functions in migrations, plus about 290 raw SQL calls. Moving off SQL Server would mean a rewrite.
  - Auth: JWT bearer with ASP.NET `PasswordHasher`, plus a custom session-check policy. **One active session per user**, so a shared demo account would lock out other visitors.
  - Commercial dependencies: Bold Reports and Syncfusion XlsIO (both license keys committed), plus `Swift.Framework` from a local `.nupkg` (proprietary, 5 usages).
  - Uploads: base64 images written to disk by `ImageService` (mobile). Push notifications use Firebase tokens.
  - CORS: `AllowAnyOrigin`.
  - Builds today with the .NET 10 SDK (0 errors, 37 warnings). 16+ vulnerable transitive packages (High), and `System.Linq.Dynamic.Core` 1.3.14 is High.
- **Frontend** (`erp-frontend`, branch `main`, last commit 2024-05-20): **Vue 2.7** (EOL), Vuetify 2, Vue CLI 4 (webpack 4), Vuex 3, vue-router 3, Bold Reports JS viewer, Google Maps.
  - The API URL already comes from `VUE_APP_API_BASE_URL` (`src/axios.js`).
  - The JWT is stored in localStorage.
  - `npm ci` and the build work on Node 24 with `--openssl-legacy-provider`. The `build` script uses Windows-only `set`, so it fails on Linux CI.
  - `npm audit`: 155 vulnerabilities (16 critical), almost all in Vue CLI 4 build-time tooling.

### Committed secrets (rotate; values not recorded here)
- api `ERP.Web.API/appsettings.json`: SQL Server password, JWT secret, Syncfusion license, Bold license
- api `ERP.Web.API/appsettings.Development.json`: SQL Server password
- api `wwwroot/data/catalog/dbo.Tenant.json`: tenant DB server, user and password
- api `wwwroot/data/catalog/dbo.User.json`: admin password hash
- api history only: `appsettings.Staging.json`, `ERP-API/appsettings*.json`, one revision of `bitbucket-pipelines.yml`
- frontend `.env`, `.env.apnm`, `.env.sms`: Google Maps API key. History only: `.env.staging`, `src/main.js`

### Problems for public hosting
1. SQL Server lock-in. The realistic $0 option is Azure SQL Database's free offer (to verify in Phase 3).
2. The single-session login rule conflicts with a shared demo login.
3. Bold Reports and Syncfusion keys belong to the original company. A public demo needs your own (community) licenses, or printing/Excel export disabled.
4. Client-specific configs (`apnm`, `sms`) and the original company branding suggested client code. The branding is now "Demo" everywhere.

## 2026-12-02 — Phase 2: get it running locally (branch `revive-2026` in both repos)

### Decisions
- **Keep SQL Server.** The schema has 98 views and 44 procedures in T-SQL. Local dev uses the SQL Server 2022 container.
- **.NET 10 LTS, not 11.** .NET 11 is short-term support. EF Core and ASP.NET packages are 10.0.15.
- **Roslyn pin moved to 5.0.0.** BoldReports pins `Microsoft.CodeAnalysis.Common` 4.8.0 and EF Core Design 10 needs 5.0.0; the original code already solved the same conflict with a direct pin.
- **No Vue 3 or Vite migration.** The remaining 117 npm advisories are in build tools (Vue CLI 4 / webpack 4) and don't ship to the browser.
- **Config through env vars**, using ASP.NET's `Section__Key` convention: `ConnectionStrings__CatalogConnection`, `JwtConfig__Secret`, `Cors__AllowedOrigins`, `SyncfusionLic`, `BoldLic`, `Demo__Username`, `Demo__Password`.
- **Tenant connection strings.** The copy-pasted string in 8 places is now `Tenant.ConnectionString()`. An empty `ServerName` means "same server and login as the catalog DB", so the seed holds no credentials.
- **Shared demo login.** The app allowed one active session per user, so a shared demo account would sign out each previous visitor. `Demo__Username` exempts that one user; JWT signature and expiry still apply.
- **Demo role** = every menu and action except Delete, Void, Close, Change Date and Unlock. Approvals stay enabled so visitors can walk through the whole workflows.
- **Inherited `admin` account locked.** Its committed password hash came from the original deployment, so it now holds the hash of a random, discarded password.
- **Fictional company** ("PT Nusantara Demo Trading") replaces the real company's address in the seed.

### Problems found and fixed
- A fresh DB couldn't log anyone in: login requires an `Employee` row with the same Id as the user, and no employees were seeded. `DemoSeed` now creates them.
- `MasterController` (generic Swift master-data read/write, including POST) was `[AllowAnonymous]`. It now requires login; no frontend screen calls it.
- `LocalReportService` used the deprecated `System.Data.SqlClient`. It now uses `Microsoft.Data.SqlClient`.
- The frontend `build` script used Windows-only `set`. `.npmrc` `node-options` now passes `--openssl-legacy-provider` on every OS.

### Security audit fixes (audit findings 1–5)
1. **SQL injection in report filters.** About 30 report and transaction services built SQL by pasting query-string values into it (confirmed live: `/cb-report?coaCode=1 AND 1=CONVERT(int,'x')` raised a SQL error). They now pass values as `SqlParameter`s. Values that pick SQL text (aging `duration`, dynamic-report `source`) are checked against fixed lists. After the fix the same probe returns an empty report.
2. **Demo write guard.** The audit said the API never checks role actions on the server. That was wrong: most controllers call `_auth.GetActions(...)`. About 40 of 251 write actions skip that check, and the demo role is allowed to create users. So a small middleware in `Program.cs` refuses DELETE, `/close/`, password changes, and writes under `/user`, `/role`, `/company-profile`, `/system-parameter` and `/dynamic-report-template` (templates store SQL that `/custom-dynamic-report` runs) for the demo user only. Verified: all return 403; normal creates still work.
3. **Upload path traversal.** `ImageService` joined a client-supplied folder and file name into a disk path. It now keeps the file name only and refuses folders outside `wwwroot/upload`.
4. **Time zone.** C# used `DateTime.Now` (container UTC) while SQL used Jakarta time. The image sets `TZ=Asia/Jakarta`.
5. **Stored XSS (frontend).** COA and financial report names rendered through `v-html`. They now use `v-text` with real non-breaking spaces for indentation. Verified in the browser.

### Demo data
- `DemoSeed` (startup) sets `DATA_START_DATE` to the first day of the month two months back, on first run only. Transactions must be on or after that date and opening stock before it, so the demo always shows about three months of history.
- `scripts/seed-demo.mjs` fills the rest through the public API, the same way a user would: masters, opening stock, purchase and sales flows with approvals, then monthly journal posting. It stops if customers already exist.

- First run of `seed-demo.mjs` stalled on journal posting: the script polled `date` (when the run started) instead of `processDate` (the month posted). Fixed. A fresh stack now seeds in about 17 seconds: 8 customers, 4 suppliers, 12 items, 6 purchase and 12 sales flows, opening stock, and journals for 4 months (debits equal credits for every source).

### Found during the end-to-end check
- **Wrong audit user.** Seven master-data controllers (currency, item category, item group, area, visit order, visit plan, role) saved `CreatedBy`/`UpdatedBy = 1` (admin) whatever the user. They now use the signed-in user. The other 74 already did.
- **Buttons disabled after a page reload (frontend).** The page's allowed actions could arrive before the global action list, so the store set no permission flags and Create/Save stayed greyed out. The store now keeps both lists and rebuilds the flags when either arrives.
- End to end in the UI as the demo user: log in, open customers, items, purchase invoices and trial balance, create an item group, edit it. All work.

- **Report smoke test.** Every parameterized report was called with normal filters and with a quote-laden value. The first run found two regressions from the parameterization: `@statusUNION` and `@timeoutAND` (the old literals ended in a quote, so the next fragment could follow without a space). Fixed by putting a space after each parameter. All reports now return 200 for both kinds of input, except cash flow (below).

### Known leftovers
- Cash flow report returns 500 when no cash/bank account (COA type 1) exists, as it did before the revival. The demo seed has no cash/bank account yet.
- The demo seed has no cash/bank transactions, so the Finance module shows empty lists.
- SSH.NET 2020.0.2 (pulled in by BoldReports 6) has a High advisory. Fixing it needs a BoldReports major upgrade.
- **No commercial licences in the demo.** Print (Bold Reports) runs without a `BoldLic` key; the demo role was given Print on 2026-12-09 (see below). Excel export runs in the browser (exceljs) and works; the two server-side Excel exports (GL, AR) would carry a Syncfusion watermark.
- Commits on `revive-2026` are authored as `summerino`.

## 2026-12-03 — Phase 3: free hosting choice (proposal)

### Recommendation
| Part | Host | Free limits (checked 2026-12-03) |
|---|---|---|
| Database | Azure SQL Database free offer (serverless) | 100,000 vCore-seconds, 32 GB per DB per month; up to 10 free DBs per subscription; on overage: auto-pause until next month |
| API | Azure Container Apps (Consumption), image from GitHub Container Registry | 180,000 vCPU-s, 360,000 GiB-s, 2M requests per subscription per month; scales to zero |
| Frontend | Cloudflare Pages | 500 builds/month; serves `index.html` for unknown paths, so Vue history mode works |

### Why
- **Keeps SQL Server.** Azure SQL is the only free managed SQL Server that fits. SQL Server needs 2 GB RAM on x86, and no always-free VM offers that (Oracle's free x86 VMs have 1 GB; its free ARM VMs can't run SQL Server).
- **Same Azure region** for the API and the DB keeps queries fast. Render's free tier (512 MB RAM, 0.1 CPU) is too small for this API, and it would sit outside Azure.
- **GHCR instead of Azure Container Registry**, because ACR has no free tier.

### Costs to watch
- The DB's monthly budget is about 55 awake hours at the 0.5 vCore minimum. It pauses after 15 idle minutes (the smallest delay) and resumes on the next connection.
- So: no keep-warm pings (they would burn the DB budget), and the daily reset must be short. One reset a day costs about 600 vCore-s, roughly 18% of the budget.
- Overage setting: **auto-pause until next month** (stays $0, demo goes offline). Add an alert when under 10,000 vCore-s remain.

### Gotchas for Phase 4
- **Create both databases (catalog and tenant) in the portal as free-offer DBs before the first start.** `MigrateAsync()` on a missing database runs `CREATE DATABASE`, which in Azure creates a *paid* database.
- The first connection after a pause fails with error 40613 for up to a minute. EF needs `EnableRetryOnFailure()`, and the frontend needs a "waking up" screen that polls `/health`.
- Uploads go to an ephemeral disk. That only affects the mobile app, which the demo doesn't use.

## 2026-12-03 — Phase 4: deploy

### Hosted configuration (values live only in Azure / GitHub / Cloudflare, never in git)
| Where | Name | Value |
|---|---|---|
| Container App env (secret) | `ConnectionStrings__CatalogConnection` | `Server=tcp:<server>.database.windows.net,1433;Database=ERPCatalog;User Id=<admin>;Password=<secret>;Encrypt=True;MultipleActiveResultSets=True` |
| Container App env (secret) | `JwtConfig__Secret` | random 64+ chars |
| Container App env (secret) | `Demo__Password` | `demo1234` (public on purpose) |
| Container App env | `Demo__Username` | `demo@erp.dev` |
| Container App env | `Cors__AllowedOrigins` | the Cloudflare Pages URL |
| Cloudflare Pages build env | `VUE_APP_API_BASE_URL` | the Container App URL |
| Cloudflare Pages build env | `VUE_APP_DEMO_BANNER` | `Demo — data resets daily` |
| GitHub secret (api repo) | `AZURE_CREDENTIALS`, `TENANT_DB_PASSWORD`, `DEMO_PASSWORD` | service principal JSON, SQL admin password, demo password |
| GitHub variable (api repo) | `AZURE_RESOURCE_GROUP`, `AZURE_CONTAINERAPP`, `AZURE_SQL_SERVER`, `AZURE_SQL_USER`, `API_URL`, `DEMO_USERNAME` | names and URLs |

The tenant DB uses the catalog's server and login (`Tenant.ServerName` is empty), so the two Azure databases must be named `ERPCatalog` and `ERPTenant`.

### Decisions
- **Startup retry instead of EF `EnableRetryOnFailure`.** EF's retrying strategy rejects user-started transactions, and 75 service files call `BeginTransaction()`. Only startup meets a paused DB in practice (the container scales to zero after 5 idle minutes, the DB pauses after 15), so startup retries error 40613 for up to 2 minutes.
- **Waking-up screen.** The frontend polls `/health` before mounting the app, and shows a message after 1 second. After 3 minutes it says the demo is offline (for example, when the monthly DB budget is used up).
- **Daily reset** (`reset-demo.yml`, 03:00 WIB). It opens the SQL firewall for the runner's IP only, empties `ERPTenant` (`scripts/reset-demo.sql`, which refuses any other DB), and rolls a new API revision (a new revision only takes traffic after its migrations finish). Then it runs `seed-demo.mjs` and closes the firewall.
- **Deploys** (`deploy-api.yml`) run on push to `main`. Frontend deploys come from Cloudflare Pages' Git integration.

### What was created (2026-12-03)
- Resource group `rg-erp-demo` in Southeast Asia (Singapore).
- SQL server `<sql-server>` (admin login kept private), firewall: Azure services only. `ERPCatalog` and `ERPTenant` are free-offer serverless DBs (GP_S_Gen5_2, min 0.5 vCore), set to auto-pause when the monthly budget runs out.
- **Correction to Phase 3:** a free-offer DB that auto-pauses on exhaustion must keep the **default 60-minute pause delay**; the 15-minute delay was refused. Each wake-up costs at least 1,800 vCore-s (about 1.8% of the month). So `reset-demo.yml` now checks Azure's `connection_successful` metric and skips the reset on days nobody connected.
- Container Apps environment `erp-demo-env` (no Log Analytics, to avoid ingestion charges) and app `erp-demo-api`: 0.5 vCPU / 1 GiB, 0–1 replicas. URL: `https://erp-demo-api.orangesand-7b56e3f0.southeastasia.azurecontainerapps.io`.
- Service principal `gh-erp-demo-deploy`, Contributor on `rg-erp-demo` only, stored as the `AZURE_CREDENTIALS` secret in `summerino/erp-api`.
- Image `ghcr.io/summerino/erp-api` (public, like the repo).
- Generated secrets (SQL admin password, JWT secret) are in `erp/.deploy-secrets.json` on the owner's machine, outside both repos.

### Verified on the hosted API
First deploy run passed. `/health` returns ok, migrations ran, and the seed loaded 4 months of journals. Report smoke test: all 200 except cash flow (known gap). Demo guard: all 403. Injection probe: harmless. CORS: only `https://erp-demo.pages.dev` is allowed.

### Frontend live (2026-12-03)
- URL: https://erp-frontend.verano.workers.dev (Cloudflare Worker, static assets, production branch `revive-2026` until the PR merges, then `main`).
- Problem: branch builds ran `wrangler preview`, which failed without a `previews` block. Fix: added `"previews": {}` to `wrangler.jsonc` (78a04afc).
- Problem: the site stuck on "Waking up the demo server" because the API only allowed `https://erp-demo.pages.dev` in CORS. Fix: set `Cors__AllowedOrigins=https://erp-frontend.verano.workers.dev` on the Container App (revision 0000002).
- Verified in a browser: login as the demo user, dashboard, customer list with seeded data, no console errors.
- Renamed the Cloudflare account subdomain from `galangbilal` to `verano`. API CORS now allows only `https://erp-frontend.verano.workers.dev` (revision 0000004). Login and customer list verified on the new address.

## 2026-12-03 — Before Phase 5

- **Version** is now `v1.0` in the UI (`src/configs/index.js`) and `1.0.0` in `package.json` and `ERP.Common.csproj` (npm and NuGet need semver).
- **`admin` account re-enabled** at the owner's request with a new password, which is not published. The demo write guard covers it (below).
- `admin` keeps the one-session-per-user rule: a second login within 4 hours of the last one is refused with "Pengguna sedang digunakan." unless the first session logs out.
- **Dashboard.** The home page was an empty placeholder. New `GET /dashboard` returns approved, non-void invoice totals for the last 3 months (the span of the demo seed): sales and purchases by month, top 5 customers, receivables split into paid, not yet due and overdue, and the active customer count. The page draws them with Chart.js 3.9.1 (transpiled for webpack 4). Verified locally and on the hosted API.
- Receivables show nothing paid, because the demo seed has no customer payments (see Known leftovers).
- **Admin guarded too.** On the demo (when `Demo__Username` is set), the write guard now also covers `admin`: deletes, closing, password changes, and writes to users, roles, settings and report templates return 403. Verified on the hosted API; reads and normal creates still work. Local installs without demo mode keep a full admin.

## 2026-12-03 — First run of the daily reset on Azure

- **No `sqlcmd` package.** `ubuntu-latest` is now Ubuntu 26.04, which Microsoft's apt repo does not serve yet (unknown signing key, no `sqlcmd` package). The workflow now downloads the official go-sqlcmd binary, pinned to v1.10.0.
- **SQL login failed.** The `TENANT_DB_PASSWORD` and `DEMO_PASSWORD` secrets had been piped into `gh secret set` from PowerShell, which appended a newline. They were set again with `--body`.
- **Seed login returned 500.** `/health` was still answered by the old revision, whose tables had just been emptied. The workflow now waits until `latestReadyRevisionName` equals the new revision before seeding.
- Verified: a full run passed. The demo has 8 customers and three months of sales again, and the temporary firewall rule was removed.

## 2026-12-09: One commit, branch renamed to main

- History was squashed into a single "Initial commit" with the same files, and the default branch `development` was renamed to `main`. `deploy-api.yml` now deploys on push to `main`. The unused Azure DevOps and Bitbucket pipeline files (`azure-pipelines.yml`, `azure-pipelines-staging.yml`, `bitbucket-pipelines.yml`) were deleted.
- Also removed: the IIS configs (`applicationHost.xdt`, `web.config`, `web.Release.config`), the former client report templates (`printout/apnm`, `printout/sms`), and three unused Swift.Framework packages (only 22.3.28.2 is referenced). The demo templates in `printout/dev` embedded an old server address and password; each `ConnectString` is now `Data Source=.;Initial Catalog=ERPTenant`. Both report paths override it at runtime with the tenant connection.
- **Printing fixed and enabled (2026-12-09).** The Bold Reports viewer built the template path with Windows backslashes, so it never found a template on Linux; it now uses `Path.Combine`. The demo role now has Print, and `DemoSeed` tops up any allowed action the role lacks on every start, so the live database got it without a reset. Rendering was checked on localhost with no `BoldLic` set and showed no watermark. The unused `local-report` endpoint (ReportViewerCore) cannot render PDF on Linux at all: it needs the Windows `usp10.dll`.
- **Audit fixes 1-3 (2026-12-09).** `GET /user` no longer returns session tokens, session ids or IP addresses (TokenId held a live login token, so any user could act as another); filtering on those fields now fails. The toast renders messages as text, so names typed by users cannot run script; the API's `<br/>` and `&bull;` still show as a line break and a bullet. The demo guard now also blocks closing months, rejecting cash/bank entries, and releasing other users' edit locks.
- **Audit fixes 4-8 (2026-12-09).** Cash/bank checks for overpayment now add up every line of one document that pays the same invoice or memo. Before, two lines could each pass alone and together overpay, and only the last line's amount was stored. New tenant migration `20261209120000_FixPaymentsViewAndStockQty`: `Finance.vwDebitCreditPayment` uses `UNION ALL`, so two equal payments on one invoice both count, and it includes the tax of down payments applied to a sales invoice. The seven `sp_update_stock_mutation_from_*` procedures now sum stock rows per key before updating warehouse quantities, and hold quantities as `decimal(18,6)` instead of whole numbers. Before, an order with the same item on two lines moved stock for only one line, and 2.5 became 2 or 3. Voiding or rejecting a cash/bank entry first claims it with one conditional update inside a transaction, so a double click or two users restore the invoice amounts once. Posting clears unsaved rows before recording a failure. A posting left "running" by a restart shows as failed, so it can be run again; posting rebuilds the whole month. Not done: two different documents saved at the same moment can still overpay one invoice together, because the check reads before it writes. All of this was checked on localhost.

## 2026-12-10: Mobile API fixes and demo mobile logins

- **Why.** A new mobile web app (salesman, warehouse, customer) will use the `/mobile` API. A review found 22 suspected bugs, and the demo had no account that could log in on mobile.
- **Auth.** `/mobile-auth/login-warehouse` always failed with 500; it now runs the normal login with type 4. Login reads the allowed employee types from the app configuration, so environment overrides work. The three mobile session checks compared months with minutes, so a server session never expired; they now count minutes. The web session check had the same mistake and is fixed too.
- **Trust.** The server no longer takes identity from the request body. A customer order is always for the logged-in customer, and visits, orders, payments and item requests are filed under the logged-in salesman. Customers can no longer read other customers' order lines, delivery lines or invoice lines, and staff can no longer read other people's attendance. The warehouse receipt log shows only the user's own receipts.
- **Wrong results.** Item stock subtracted the quantity on order the wrong way, and one item without a sell unit made the whole item list fail. Customer order lines showed the wrong discounts and every free good of the order. Multiple free goods were computed from a fixed 10 instead of the quantity. Promotions for a customer type never showed. Three sales history queries ignored the date range for most orders. The monthly sales total could be halved when the two halves were equal. Stock transfers were listed once per salesman of the warehouse. A visit route left out customers without a default address. The invoice item list was always empty, because it matched deliveries to the invoice code instead of the invoice lines.
- **Crashes.** Sync calls failed when `lastUpdate` had a `Z`, as JavaScript sends it; one parser now accepts any ISO 8601 time. A missing date now means today (or this month for attendance) instead of 500. Unknown codes and tax ids return 204 instead of 500. A second order in one visit no longer breaks the order lookup, and orders for customers created on mobile now show.
- **Writes.** A double tap no longer creates two receipts for one purchase order: a second receipt is refused while one is still waiting for approval, so partial receipts still work. Uploaded images get a unique name, so nobody can overwrite another user's image. Customer orders were all saved with an empty code, because the `MOB_SO_NUM_FMT` code format was never seeded; it is now (`MSO-{Y}{M}{D}-{5}`), and existing databases get it on the next start.
- **Ruled out.** Delivery plan lines always hold a delivery code, never an invoice code (the web form rejects anything else), so the delivery plan item list was right. Every invoice has a sales order (direct invoices create one), so the invoice lists do not drop direct invoices.
- **Demo mobile logins.** `penjual@erp.dev` (salesman Rizki), `gudang@erp.dev` (warehouse Agus) and `pelanggan@erp.dev` (customer UD Grosir Makmur) use the demo password. `DemoSeed` creates their logins on every start and links them once `seed-demo.mjs` has created the employees and customer. The daily reset therefore restarts the API once more after seeding and waits until the salesman can log in. Like the web demo login, several visitors can use them at once, and the demo guard blocks their password changes.
- **Demo data for the app.** The seed now adds a driver, a vehicle, today's visit route for Rizki with his invoices, an approved purchase order for the Jakarta warehouse to receive, a delivery plan, a stock transfer to Surabaya, and two cost accounts shown on mobile.
- **Seed gaps the app needed.** The seed had no payment methods, areas or promotions, so the salesman could not record a payment and promos never showed. It now adds cash and bank accounts (111001, 111002) with the payment methods Tunai and Transfer Bank, the area JKT with three sub-areas, and the promotion "Diskon Akhir Tahun 5%" on one item.
- **Verified** on localhost after a full reset and seed: all three logins work, the main read endpoints answer 200 with rows, and one write per role succeeds (a visit with an order, a purchase order receipt, a customer order). A second login and another visitor's logout do not end a shared session. Not checked: the reset workflow on Azure, and the web admin's session expiry.

## 2026-12-11: Phone-app API split into its own service

- **Why.** The owner asked to split the mobile API out, as the first step toward services. A full microservice (its own database, synced by events) was ruled out: the mobile endpoints change stock and customer credit in the same transactions as the back office. So this is a deployment split over the same databases.
- **Shape.** `ERP.Core` is a new class library holding everything both APIs share: services, auth, models and startup (`ErpHost.AddErpCore` / `UseErpCore`). The code moved with `git mv` and kept its `ERP.Web.API.*` namespaces, so no business code changed. `ERP.Web.API` keeps the web app's controllers and is the only one that runs migrations and seeds. `ERP.Mobile.API` holds the `/mobile/*` controllers and the two mobile login controllers. The `mobile-*` back-office screens (visit logs, mobile costs, receipts to approve) stay in the web API.
- **Problem: the move compiled but broke at runtime.** Services return anonymous objects, which are internal to the assembly that creates them, and 67 controller files read them through `dynamic`. Once the controllers sat in another assembly, the runtime binder could not see the properties (`'object' does not contain a definition for 'Code'`). Fix: `ERP.Core` grants `InternalsVisibleTo` to both APIs.
- **Proof.** `scripts/mobile-split-check.mjs` recorded the 68 responses the phone app reads (every GET it uses, for all three roles) from the old single API, then compared the new mobile API: all identical. `scripts/web-split-check.mjs` ran the old build (from `main`) and the new web API side by side: 240 GET routes, identical answers (229 return data; the same 11 fail on both because they need values the check does not send). The web API no longer issues mobile logins.
- **Problem: photos uploaded but returned 401.** ASP.NET only serves static files when the project has a `wwwroot` folder at startup, and the new project had none, so the request fell through to the login check. `ERP.Mobile.API/wwwroot/upload` now exists in the repo.
- **Photos.** Uploads are saved on the disk of the API that receives them, which is now the phone-app API, so the web app loads photos from `VUE_APP_MOBILE_API_BASE_URL`. They were already lost on every restart; shared storage would fix both.
- **Deploy.** One Dockerfile builds either API (`PROJECT` build argument). Both images go into the public `erp-api` package (`:<sha>` and `:mobile-<sha>`), since a new package would start private. The back office rolls out first because it migrates the schema.
