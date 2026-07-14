# Enterprise Keycloak IdP POC

A runnable proof-of-concept proving out [`keycloak-evaluation.md`](keycloak-evaluation.md)'s findings end-to-end: Keycloak as the identity provider for two independent React SPAs, each backed by its own .NET 10 API, orchestrated by .NET Aspire — plus real Okta federation (both OIDC and SAML brokers, including genuine IdP-initiated login, verified against a live Okta org).

## What's here

| Path | What |
|---|---|
| `src/EnterpriseIdp.AppHost` | Aspire AppHost — one `dotnet run` starts everything |
| `src/apis/CustomerApi`, `src/apis/AdminApi` | .NET 10 minimal APIs, JWT bearer + RBAC |
| `src/web/customer-portal`, `src/web/admin-portal` | React + Vite SPAs, PKCE login via `react-oidc-context` |
| `keycloak/realm-export.json` | The realm: clients, roles, password policy, MFA flow, Okta brokers |
| `keycloak/themes/` | Per-client login page branding |
| `docs/ARCHITECTURE-WALKTHROUGH.md` | Every config decision explained — requirement, design, why |
| `docs/DEMO-GUIDE.md` | Step-by-step: every evaluation.md item mapped to a concrete action |
| `docs/OKTA-SETUP.md` | Wiring up real Okta federation (OIDC and SAML), including IdP-initiated login |

## Prerequisites

- **.NET 10 SDK**
- **Node.js 20.19+ or 22.12+** — anything older breaks Vite's native bindings on `npm install` ([details](docs/ARCHITECTURE-WALKTHROUGH.md#15-bugs-we-actually-hit-running-this))
- **Docker Desktop**, running
- Aspire project templates (one-time, global — not part of this repo):
  ```bash
  dotnet new install Aspire.ProjectTemplates
  ```

## First-time setup

```bash
# from the repo root
cd src/web/customer-portal && npm install && cd -
cd src/web/admin-portal && npm install && cd -
```

## Run it

```bash
cd src/EnterpriseIdp.AppHost
dotnet run
```

First run pulls the Keycloak and Mailpit container images and imports the realm — give it a minute. Then:

| Resource | URL |
|---|---|
| Customer Portal | http://localhost:5173 |
| Admin Portal | http://localhost:5174 |
| Keycloak Admin Console | http://localhost:8080/admin (`admin` / `admin`) |
| Mailpit inbox | http://localhost:8025 |

Seed users (password `ChangeMe123!` for all): `alice.customer`, `bob.manager`, `carol.admin`.

**Shut down with `Ctrl+C`**, not `kill`/`pkill` — killing the AppHost abruptly can orphan its `dcp` control-plane process, which then squats on port 8080 and breaks the next run. If that happens:

```bash
pkill -f "EnterpriseIdp.AppHost"
pkill -f "aspire.hosting.orchestration"
docker ps -a --format '{{.Names}}' | grep -E 'keycloak|mail' | xargs -r docker rm -f
```

## Real Okta federation

No Okta credentials are committed to this repo — they're per-developer secrets, configured live in the running Keycloak Admin Console after the fact. Full walkthrough, including the genuinely-verified IdP-initiated SAML flow: [`docs/OKTA-SETUP.md`](docs/OKTA-SETUP.md).

## Where to start reading

New to this repo? Read [`docs/ARCHITECTURE-WALKTHROUGH.md`](docs/ARCHITECTURE-WALKTHROUGH.md) first — it explains every configuration decision (the requirement it answers, the design, and why), traces one login end to end, and documents every real bug hit building this, not just the happy path.
