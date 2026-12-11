# ERP API

[![Deploy API](https://github.com/summerino/erp-api/actions/workflows/deploy-api.yml/badge.svg)](https://github.com/summerino/erp-api/actions/workflows/deploy-api.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet)
![EF Core 10](https://img.shields.io/badge/EF%20Core-10-512BD4)
![SQL Server](https://img.shields.io/badge/SQL%20Server-2022-CC2927?logo=microsoftsqlserver)
![Docker](https://img.shields.io/badge/Docker-ready-2496ED?logo=docker)

The REST API behind a multi-tenant ERP for distribution companies. It covers purchasing, sales, inventory, accounting, finance and approvals. The web client lives in [erp-frontend](https://github.com/summerino/erp-frontend).

## Live demo

**https://erp-frontend.verano.workers.dev**

| Username | Password |
|---|---|
| `demo@erp.dev` | `demo1234` |

- Demo data resets every day at 03:00 WIB.
- The demo account can create, edit and approve, but cannot delete, void or close.
- The first request after a quiet period wakes the server and database, which takes up to a minute. The site shows a "waking up" screen while it waits.

![Dashboard](docs/screenshots/01-dashboard.png)

## Features

- **Multi-tenant.** A catalog database holds tenants and users. Each tenant has its own database, migrated and seeded on startup.
- **Purchasing.** Purchase order → receipt → invoice → return, with approvals, debit memos, and AP aging, mutation and card reports.
- **Sales.** Sales order → delivery → invoice → return, plus delivery plans, promotions, sales targets, credit memos and AR aging.
- **Inventory.** Items with unit-of-measure conversions, warehouses, opening stock, transfers, adjustments, consignment, and a stock mutation report with COGS history.
- **Accounting.** Chart of accounts, general journal, automatic posting from transactions, month closing, general ledger, trial balance, balance sheet and income statement.
- **Finance.** Cash and bank transactions, inter-account transfers, outstanding cheques and cash flow.
- **More.** Fixed assets, expedition invoices, attendance, mobile sales and warehouse endpoints, and user-defined SQL reports.
- **Security.** JWT auth, per-role menu and action permissions, and an approval workflow.
- **Dashboard.** `GET /dashboard` returns three months of sales and purchase totals, top customers and a receivables split.

## Architecture

```mermaid
flowchart LR
  user([Browser]) --> web["erp-frontend<br/>Vue 2 SPA<br/>Cloudflare Workers"]
  phone([Phone]) --> pwa["erp-mobile<br/>Vue 3 PWA<br/>Cloudflare Workers"]
  web -- "REST + JWT" --> api["ERP.Web.API<br/>back office<br/>Azure Container Apps"]
  pwa -- "REST + JWT" --> mapi["ERP.Mobile.API<br/>phone app<br/>Azure Container Apps"]
  api --> catalog[("ERPCatalog<br/>tenants, users")]
  api --> tenant[("ERPTenant<br/>business data")]
  mapi --> catalog
  mapi --> tenant
  subgraph azsql [Azure SQL, free serverless]
    catalog
    tenant
  end
  gha["GitHub Actions"] -- "images" --> ghcr["GHCR"] --> api
  ghcr --> mapi
  gha -- "daily reset + seed" --> tenant
```

| Project | What it holds |
|---|---|
| `ERP.Web.API` | Back-office API for the web app: its controllers, plus startup migrations and seeds |
| `ERP.Mobile.API` | Phone-app API ([erp-mobile](https://github.com/summerino/erp-mobile)): the `/mobile/*` controllers and the two mobile logins |
| `ERP.Core` | Everything both APIs share: services, auth, models and startup (`ErpHost`). Namespaces are still `ERP.Web.API.*`, because the code moved here unchanged. |
| `ERP.Entity` | EF Core entities, `CatalogContext`, `TenantContext`, migrations (with T-SQL views and procedures) |
| `ERP.Common` | Query helpers (filtering, sorting, paging) and shared models |

The two APIs are separate deployables over the same databases, not separate data owners: the phone-app endpoints read and write sales, stock and credit in the same transactions as the back office. The back-office API alone runs migrations and seeds. Uploaded photos are saved by the phone-app API, so the web app loads them from there (`VUE_APP_MOBILE_API_BASE_URL`).

## Run it locally

You need Docker, and Node 20+ for the demo data.

1. Copy `.env.example` to `.env` and set `DB_PASSWORD` and `JWT_SECRET`.
2. Start SQL Server and the API:
   ```bash
   docker compose up -d --build
   ```
   The back-office API listens on http://localhost:8080 and the phone-app API on http://localhost:8081. On first start the back-office API it creates both databases, runs the migrations, and creates the demo user.
3. Load demo data through the API:
   ```bash
   API_URL=http://localhost:8080 DEMO_USERNAME=demo@erp.dev DEMO_PASSWORD=demo1234 node scripts/seed-demo.mjs
   ```
4. Run [erp-frontend](https://github.com/summerino/erp-frontend) against port 8080 and [erp-mobile](https://github.com/summerino/erp-mobile) against port 8081.

### Configuration

Settings come from environment variables in ASP.NET's `Section__Key` form:

| Variable | Purpose |
|---|---|
| `ConnectionStrings__CatalogConnection` | Catalog database. Tenant databases reuse its server and login. |
| `JwtConfig__Secret` | JWT signing key, at least 32 characters |
| `Cors__AllowedOrigins` | Comma-separated frontend origins. Empty allows any origin. |
| `Demo__Username`, `Demo__Password` | Optional public demo login, created on startup |
| `SyncfusionLic`, `BoldLic` | Optional commercial licences for Excel export and printing |

## Deployment

- `deploy-api.yml` builds both images, pushes them to GHCR, and rolls them out to their Azure Container Apps on every push to `main`: the back office first, because it migrates the schema.
- `scripts/mobile-split-check.mjs` and `scripts/web-split-check.mjs` compare two running builds endpoint by endpoint. They proved the split changed no response.
- `reset-demo.yml` empties the tenant database at 03:00 WIB, starts a fresh revision (which rebuilds the schema), and reseeds. It skips days when nobody used the demo, to save the database's free monthly budget.

## Modernization (2026)

This project was last touched in May 2024. In 2026 it was revived as a public demo:

- .NET 8 (end of life) → **.NET 10 LTS**, EF Core 10, `Microsoft.Data.SqlClient`.
- **Security fixes.** About 30 report services built SQL from query-string values; they now use parameters. Other fixes: an anonymous master-data endpoint now requires login, upload paths can no longer escape the upload folder, and CORS now allows only the configured origins instead of any origin.
- **No secrets in code.** Connection strings, the JWT key and licences moved to environment variables, and tenant credentials left the seed files.
- **Docker** image and `docker-compose.yml` for a one-command local stack.
- **Demo mode.** A shared demo login that is exempt from the one-session-per-user rule, plus a server-side guard against deletes and admin changes.
- Azure SQL cold-start handling, demo seed script, daily reset, and a dashboard endpoint.

[REVIVAL_NOTES.md](REVIVAL_NOTES.md) logs every decision, problem and fix.
