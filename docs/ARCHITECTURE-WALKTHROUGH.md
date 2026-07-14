# Anatomy of an Identity Provider

*A junior-developer walkthrough of the `enterprise-poc` realm and everything built around it.*

This POC exists to prove Keycloak can actually do the things [`keycloak-evaluation.md`](../keycloak-evaluation.md) claimed it could — not just on paper, but wired up to two real React apps and two real .NET APIs. This document walks through **every configuration decision**: the requirement it answers, the design we chose, and — most importantly — **why** that design and not another one.

## Contents

1. [The big picture](#1-the-big-picture)
2. [The realm](#2-the-realm)
3. [Password policy](#3-password-policy)
4. [Brute-force lockout](#4-brute-force-lockout)
5. [Roles & the composite hierarchy](#5-roles--the-composite-hierarchy)
6. [Users & the service account](#6-users--the-service-account)
7. [The four clients](#7-the-four-clients)
8. [Per-app MFA flow](#8-per-app-mfa-flow)
9. [Okta as a broker](#9-okta-as-a-broker)
10. [Per-client login pages](#10-per-client-login-pages)
11. [The two .NET APIs](#11-the-two-net-apis)
12. [The two React SPAs](#12-the-two-react-spas)
13. [Aspire ties it together](#13-aspire-ties-it-together)
14. [One login, traced end to end](#14-one-login-traced-end-to-end)
15. [Bugs we actually hit running this](#15-bugs-we-actually-hit-running-this)
16. [Glossary](#16-glossary)

---

## 1. The big picture

One realm (`enterprise-poc`) is the single source of truth for identity. Two browser apps and two backend APIs all trust it instead of each other. Nobody re-implements login.

| Piece | What it is | Trusts Keycloak how |
|---|---|---|
| `customer-portal` | React SPA, port 5173 | Redirects browser to Keycloak login (PKCE) |
| `admin-portal` | React SPA, port 5174 | Same, but its login flow forces OTP |
| `customer-api` | .NET 10 minimal API | Validates JWTs against Keycloak's public keys |
| `admin-api` | .NET 10 minimal API | Validates JWTs, *and* fetches its own token to call Customer API |
| Keycloak | Container, port 8080 | — |
| Mailpit | Container, port 8025 | Catches Keycloak's outgoing emails so you can see them |

**Why one realm, not one per app?** A realm is Keycloak's word for "a tenant" — its own users, roles, and clients, fully isolated from other realms. Splitting Customer and Admin into separate realms would mean Carol needs *two different accounts* to use both apps. Sharing one realm is what makes "log in once, both apps recognize you" possible at all — it's literally what evaluation.md calls out as *Cross-Application User Directory*.

---

## 2. The realm

**Requirement:** Email or username login, self-registration, password reset — no code.

```json
"sslRequired": "none",
"registrationAllowed": true,
"resetPasswordAllowed": true,
"loginWithEmailAllowed": true,
"duplicateEmailsAllowed": false,
"verifyEmail": true
```

**Design:** Every one of these is a boolean flip in the realm, not a line of application code. `loginWithEmailAllowed` lets the same login box accept either `alice.customer` or `alice@enterprise-poc.local`. `verifyEmail` means a brand-new self-registered user gets a confirmation email (routed to Mailpit in this POC) before their account is fully live.

**Why `sslRequired: "none"` specifically?** Keycloak refuses non-HTTPS traffic by default. We're running on plain `http://localhost:8080` for local development, so this is turned off — **only** appropriate for localhost. In a real deployment this goes back to `external` (HTTPS required for anything off `localhost`).

---

## 3. Password policy

**Requirement:** Complexity rules, reuse prevention, forced expiry.

```
length(10) and notUsername and notEmail and passwordHistory(3) and
forceExpiredPasswordChange(90) and specialChars(1) and upperCase(1) and
lowerCase(1) and digits(1)
```

**Design:** Keycloak's password policy isn't JSON — it's a tiny DSL, a list of named checks joined by `and`. Reading left to right: minimum 10 characters, can't contain your own username or email, can't reuse any of your last 3 passwords, must be changed every 90 days, and needs at least one special character, uppercase, lowercase, and digit.

**Why this exact policy, not something looser?** It's deliberately opinionated to demonstrate the *breadth* of what one config string can enforce — complexity *and* history *and* expiry — since evaluation.md scored these as three separate capabilities. In a real org you'd tune the numbers to your actual compliance requirement (NIST 800-63B, for instance, argues *against* forced periodic rotation) rather than copy this verbatim.

---

## 4. Brute-force lockout

**Requirement:** Lock an account after repeated failed logins, without an admin lifting a finger.

```json
"bruteForceProtected": true,
"permanentLockout": false,
"failureFactor": 5,
"waitIncrementSeconds": 60,
"maxFailureWaitSeconds": 900,
"maxDeltaTimeSeconds": 43200
```

**Design:** Five wrong passwords in a row (`failureFactor`) locks the account. The lockout is **progressive**: it starts at 60 seconds (`waitIncrementSeconds`) and doubles with each further attempt, capped at 15 minutes (`maxFailureWaitSeconds`). `permanentLockout: false` means it always self-heals — nobody has to file a helpdesk ticket to get back in. `maxDeltaTimeSeconds` resets the failure counter entirely after 12 hours of no attempts, so one bad day months ago doesn't linger.

**Why progressive instead of one fixed lockout window?** A flat "locked for 5 minutes" is trivial for an automated attacker to just wait out and retry indefinitely. Doubling the wait each time makes brute-forcing computationally unattractive while a genuine human who mistyped their password twice barely notices the first lockout.

---

## 5. Roles & the composite hierarchy

**Requirement:** Three tiers of access where a higher tier includes everything a lower tier can do.

```json
"roles": {
  "realm": [
    { "name": "customer" },
    { "name": "manager", "composite": true, "composites": { "realm": ["customer"] } },
    { "name": "admin",   "composite": true, "composites": { "realm": ["manager"] } }
  ]
}
```

**Design:** Keycloak doesn't have a strict parent/child role tree. Instead a role can declare other roles as its **composites**, and at token-issue time Keycloak flattens the whole chain. `admin` composites `manager`, which itself composites `customer` — so a user assigned only `admin` walks away with all three roles in their token, transitively.

**Why bother chaining instead of assigning all three roles directly?** Assigning `[customer, manager, admin]` to every admin by hand works until someone adds a fourth tier, or a fifth role that should also flow through the chain — now every existing admin needs re-assigning. Composite roles mean the hierarchy is declared *once*, in one place, and every user who holds the top role automatically inherits changes below it.

| Assigned role | Token actually contains | Can reach |
|---|---|---|
| `customer` | `[customer]` | `/api/profile` |
| `manager` | `[manager, customer]` | `/api/profile`, `/api/orders` |
| `admin` | `[admin, manager, customer]` | everything above, plus `/api/admin/*` |

---

## 6. Users & the service account

**Requirement:** One user per role tier to demo RBAC differences, plus a non-human identity for machine-to-machine calls.

| Username | Role | Is a real person? |
|---|---|---|
| `alice.customer` | `customer` | Yes (seed data) |
| `bob.manager` | `manager` | Yes (seed data) |
| `carol.admin` | `admin` | Yes (seed data) |
| `service-account-admin-api` | `manager` | **No** — auto-created |

**Design:** The fourth "user" isn't in the file because we typed it there for a human — Keycloak **automatically** creates a synthetic user for any client with `serviceAccountsEnabled: true` (see the `admin-api` client below), and that synthetic user needs role assignments just like anyone else. We gave it `manager` so it can call `customer-api`'s manager-gated endpoints on its own authority.

**Why a service account instead of hard-coding a shared secret between the two APIs?** Without this, `AdminApi` calling `CustomerApi` would need either a shared static API key (leaks easily, can't be scoped or revoked individually) or would have to forward whatever user's token happened to be logged in (wrong — the admin API might need to run background work with nobody logged in at all). A service account gives the *backend itself* a first-class, independently-auditable identity with its own role grant.

---

## 7. The four clients

In Keycloak, a "client" is any application registered to use the realm — SPAs and backend APIs both register as clients, but with very different settings depending on what they're allowed to do.

| Client | Key settings |
|---|---|
| `customer-portal` | `publicClient: true`, `standardFlowEnabled: true`, `pkce.code.challenge.method: S256` |
| `admin-portal` | Same as above, plus `authenticationFlowBindingOverrides` pointing at the MFA-forcing flow (§8) |
| `customer-api` | `publicClient: false`, `bearerOnly: true` — never logs anyone in, only validates tokens |
| `admin-api` | `serviceAccountsEnabled: true`, has a real `secret` — it authenticates as itself |

**Why public vs. confidential, and why it isn't arbitrary:** A **public** client is one that literally cannot keep a secret — a React SPA ships its entire source to the browser, so any "client secret" baked into it would be visible to anyone who opens devtools. Public clients instead prove their identity using **PKCE** (Proof Key for Code Exchange): the browser generates a random secret *per login attempt*, hashes it, sends the hash up front, then proves it knew the original value when exchanging the auth code for a token. A **confidential** client (the two APIs) runs entirely server-side, so it's safe to hand it a real, permanent secret.

**Design — the audience mapper, and why tokens carry an `aud` claim at all:**

```json
{
  "protocolMapper": "oidc-audience-mapper",
  "config": {
    "included.custom.audience": "customer-api",
    "access.token.claim": "true"
  }
}
```

Attached to `customer-portal`, `admin-portal`, and `admin-api`. Without this mapper, a token issued to `customer-portal` would carry no `aud` claim identifying which API it's meant for. `CustomerApi`'s JWT validation explicitly checks `ValidAudience == "customer-api"` — so this mapper is what makes that check pass. Skip it, and the API rejects every token with a 401, even a perfectly valid, correctly-signed one.

> **Bug we actually hit here:** `admin-api`'s service-account token initially had **no audience mapper of its own** — only the two SPA clients had one. When `AdminApi` fetched its own `client_credentials` token to call `CustomerApi`, that token had no `aud` claim at all, and `CustomerApi` silently 401'd it. Caught by decoding the token live and noticing the missing claim — not by reading the code twice. **Fix:** added the same `customer-api` audience mapper directly on the `admin-api` client.

---

## 8. Per-app MFA flow

**Requirement:** Force TOTP for the admin app, leave the customer app alone — enforced by which app you're using, not realm-wide.

Keycloak has **no** "require MFA for this client" checkbox. Enforcement lives entirely in **authentication flows** — the tree of steps a login walks through. A client can only be pointed at *which flow* it uses.

1. **Client override** — `admin-portal` declares `authenticationFlowBindingOverrides: { "browser": "<admin-browser flow id>" }`. Anyone logging into it uses this flow instead of the realm default.
2. **`admin-browser`** — a full clone of Keycloak's built-in `browser` flow (cookie check → identity-provider redirector → forms), so nothing else about login behavior changes.
3. **`admin-browser Forms`** — `auth-username-password-form` then `auth-otp-form`, both marked `REQUIRED` — unconditional, no role check.

**Design:** `auth-otp-form` as `REQUIRED` does double duty: if the user has no OTP credential enrolled yet, it *becomes* the enrollment screen (QR code, "scan this"). If they already have one, it's a plain verification prompt. So the same single step handles both first-login setup and every-login challenge.

**Why clone the whole flow instead of editing the shared one?** `customer-portal` has no override, so it still uses the realm's default `browser` flow untouched. If we'd edited that shared flow directly to add OTP, *every* app in the realm would suddenly require it. Cloning it gives Admin Portal its own flow to modify freely without touching Customer Portal's login at all — this is what "per-application MFA policy" concretely means in Keycloak.

*(If you want MFA scoped to a specific role instead of every user of the client, add a `Condition - user role` execution as `REQUIRED` immediately before `auth-otp-form`, inside its own `CONDITIONAL` subflow.)*

---

## 9. Okta as a broker

**Requirement:** "Login with Okta" — but the application should never see an Okta token, only a Keycloak one.

```json
{
  "alias": "okta",
  "providerId": "oidc",
  "firstBrokerLoginFlowAlias": "first broker login",
  "config": {
    "clientId": "REPLACE_WITH_OKTA_CLIENT_ID",
    "authorizationUrl": "https://REPLACE_WITH_OKTA_DOMAIN/oauth2/default/v1/authorize",
    "tokenUrl": "https://REPLACE_WITH_OKTA_DOMAIN/oauth2/default/v1/token"
  }
}
```

**Design — Keycloak as a broker, not a passthrough:** This registers Keycloak *itself* as an OIDC client of Okta. When a user clicks "Login with Okta," their browser goes: React app → Keycloak → Okta → back to Keycloak → back to the React app. Keycloak talks to Okta on the user's behalf, receives Okta's token, verifies it, then mints its **own** Keycloak-signed JWT for the application. The application *never sees Okta's token at all*.

**Why that matters:** If `CustomerApi` had to understand and validate tokens from Keycloak *and* Okta *and* whatever IdP gets added next year, every API in the system would need broker-specific logic. Because Keycloak re-issues its own token regardless of which upstream IdP was used, `CustomerApi`'s auth code (§11) never has to know Okta exists — it validates exactly one issuer, always.

Real Okta credentials are deliberately left as `REPLACE_WITH_*` placeholders — they're per-developer secrets that get pasted into the running Admin Console after the fact, never committed to source. Full steps in [`docs/OKTA-SETUP.md`](OKTA-SETUP.md).

**A second broker, alongside the first — SAML:** many enterprise Okta setups are SAML, not OIDC, so a second identity provider, `okta-saml` (`providerId: "saml"`), is registered the same way, and Customer Portal has a matching "Log in with Okta (SAML)" button. Same design principle applies: whichever protocol Okta speaks, Keycloak absorbs the difference and always hands the app a plain Keycloak-issued OIDC token. Both brokers were tested end-to-end against a real Okta developer org, including genuine **IdP-initiated login** — clicking the app's tile on Okta's own dashboard (not our login page) and landing back in Customer Portal already authenticated. That required two extra client attributes on `customer-portal`, not on the identity provider itself:

```json
"saml_idp_initiated_sso_url_name": "customer-portal",
"saml_assertion_consumer_url_redirect": "http://localhost:5173/"
```

The first tells Keycloak which client an unsolicited assertion (no prior request from us) is meant for; the second tells it where to send the browser afterward. Full detail, including three real wrong turns taken finding this (wrong object, wrong key format, wrong SAML binding), is in [`docs/OKTA-SETUP.md`](OKTA-SETUP.md) §6.

**A real gap this surfaced, worth knowing about:** a brand-new user created on the fly through either broker gets **no application roles** — not `customer`, `manager`, or `admin`, only Keycloak's baseline `default-roles-*`. Nothing in this realm currently tells Keycloak "anyone logging in via Okta should get role X" — that needs an Identity Provider Mapper (hardcoded role, or mapped from an Okta group/attribute), which isn't configured yet. Until it is, a freshly-federated user can authenticate successfully but gets 403'd on every role-gated endpoint. This is the practical, current-day cousin of evaluation.md's "Approval Workflow for User Provisioning" gap — new federated identities need an explicit access decision, not an implicit one.

---

## 10. Per-client login pages

**Requirement:** Customer Portal and Admin Portal should look visually distinct at login, without two separate Keycloak realms.

```json
"attributes": { "login_theme": "customer" }   // on customer-portal
"attributes": { "login_theme": "admin" }      // on admin-portal
```

**Design:** `login_theme` is a client-level attribute, not a realm-level one — so two clients in the *same realm* can render completely different login pages. Each theme is a folder (`keycloak/themes/customer/`, `keycloak/themes/admin/`) with its own CSS and message overrides, mounted into the Keycloak container as a read-only bind volume.

**Why this proves something about the shared-realm decision:** It answers the obvious objection to sharing one realm across two apps: "won't they look the same, then?" No — branding is a per-client concern, identity is a per-realm one. You get one without sacrificing the other.

---

## 11. The two .NET APIs

**Requirement:** Reject anything that isn't a valid, correctly-scoped Keycloak token — then enforce roles on top.

```csharp
// apis/CustomerApi/Program.cs
options.Authority = keycloakAuthority;      // "http://localhost:8080/realms/enterprise-poc"
options.Audience = audience;                // "customer-api"
options.TokenValidationParameters = new TokenValidationParameters
{
    ValidateAudience = true,
    ValidAudience = audience,
    NameClaimType = "preferred_username",
    RoleClaimType = "roles",
};
```

**Design — three independent checks, not one:** Setting `Authority` makes ASP.NET Core fetch Keycloak's public signing keys automatically and verify the token's **signature** (nobody forged it) and **issuer** (it really came from `enterprise-poc`, not some other realm). `ValidAudience` adds a third, separate check: this token was minted *for this specific API*, not just for the realm in general — the audience mapper from §7 is what makes that claim exist at all.

**Design — turning `realm_access.roles` into ASP.NET Core roles:**

```csharp
options.Events = new JwtBearerEvents
{
    OnTokenValidated = context =>
    {
        var realmAccess = context.Principal.FindFirst("realm_access")?.Value;
        // ...parse the JSON, add each role as its own "roles" claim...
    }
};

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("ManagerOrAbove", p => p.RequireRole("manager", "admin"));
```

**Why this translation step is necessary at all:** Keycloak nests roles inside the token as `realm_access: { roles: [...] }` — a JSON object, not the flat claim shape ASP.NET Core's `[Authorize(Roles = "...")]` expects out of the box. The `OnTokenValidated` hook unpacks that object once, at authentication time, and re-adds each role as an individual claim — after which standard ASP.NET Core role-based authorization (`RequireRole`) works completely normally, with zero further Keycloak-specific code anywhere else in the API.

**Requirement:** Admin API needs to call Customer API as itself, not as whoever's logged in.

```csharp
// apis/AdminApi/Program.cs — the service-to-service call
var tokenResponse = await tokenClient.PostAsync("/protocol/openid-connect/token",
    new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["grant_type"] = "client_credentials",
        ["client_id"] = clientId,          // "admin-api"
        ["client_secret"] = clientSecret,  // matches realm-export.json
    }));

customerApiClient.DefaultRequestHeaders.Authorization =
    new AuthenticationHeaderValue("Bearer", tokenPayload.AccessToken);
```

**Why `client_credentials` instead of forwarding the caller's own token?** Forwarding the logged-in admin's token would work for interactive calls, but breaks the moment `AdminApi` needs to call `CustomerApi` from a background job with nobody logged in — and it conflates "what the user is allowed to do" with "what the service is allowed to do," which are legitimately different permission sets. `client_credentials` is the standard OAuth2 grant for exactly this: a service authenticating *as itself*.

---

## 12. The two React SPAs

**Requirement:** Redirect to Keycloak, come back with a token, never touch a password directly.

```tsx
// web/customer-portal/src/main.tsx
const oidcConfig = {
  authority: `${keycloakUrl}/realms/${realm}`,
  client_id: clientId,
  redirect_uri: window.location.origin,
  scope: 'openid profile email',
};

<AuthProvider {...oidcConfig}>
  <App />
</AuthProvider>
```

**Design:** `react-oidc-context` (built on `oidc-client-ts`) implements the full Authorization Code + PKCE dance: generate a code verifier, redirect to Keycloak with its hash, receive an auth code on return, exchange it for tokens, and silently refresh them in the background before they expire. None of that is hand-rolled — the app only ever touches the result via `useAuth()`.

```ts
// web/customer-portal/src/App.tsx — the "Login with Okta" button
auth.signinRedirect({ extraQueryParams: { kc_idp_hint: 'okta' } })
```

**Why `kc_idp_hint` instead of a plain login redirect?** A normal `signinRedirect()` lands on Keycloak's own login form, with the Okta button as one option among several. `kc_idp_hint=okta` is a Keycloak-specific query parameter that skips that form entirely and sends the browser straight to the Okta redirect — the difference between "Okta is available" and "this button *is* the Okta login."

---

## 13. Aspire ties it together

**Requirement:** One command starts Keycloak, Mailpit, both APIs, and both SPAs — correctly wired to each other.

```csharp
// src/EnterpriseIdp.AppHost/AppHost.cs
var keycloak = builder
    .AddKeycloakContainer("keycloak", userName: ..., password: ..., port: 8080)
    .WithHostname(keycloakPublicUrl)          // KC_HOSTNAME
    .WithImport("../../keycloak/realm-export.json")
    .WithEndpoint("http", endpoint => endpoint.Port = 8080);

var customerApi = builder.AddProject<Projects.CustomerApi>("customer-api")
    .WithEnvironment("Keycloak:Authority", $"{keycloakPublicUrl}/realms/{realmName}")
    .WithEnvironment("Keycloak:Audience", "customer-api")
    .WaitFor(keycloak);
```

**Design:** Aspire's `AppHost` is a C# program that describes the whole system as a graph of resources and dependencies, then actually runs it — spinning up containers, launching the two .NET projects, and running `npm run dev` for both React apps, all from one `dotnet run`. `WaitFor(keycloak)` makes sure nothing tries to validate a token before Keycloak has finished importing the realm.

**Why the hostname/port is pinned instead of left to Aspire's defaults:** Every JWT carries an `iss` (issuer) claim, and every validator checks it for an *exact string match*. If Keycloak landed on a random port, the browser would get tokens stamped with one URL while `Authority` in the two APIs pointed at another — a mismatch that fails validation even though the token is otherwise completely legitimate. Fixing the hostname and port is what keeps that one string consistent everywhere: browser redirects, API token validation, and the realm's own discovery document.

---

## 14. One login, traced end to end

Bob logs into Customer Portal and looks at his orders. Here's everywhere that request actually goes:

1. **Browser → Keycloak** — Customer Portal redirects to `/realms/enterprise-poc/protocol/openid-connect/auth` with a PKCE challenge. Bob enters `bob.manager` / his password.
2. **Realm checks run** — Account enabled? Not locked out (brute-force)? Password correct? Customer Portal's flow has no OTP step, so this is the last gate.
3. **Token minted** — Keycloak signs a JWT: `iss: http://localhost:8080/realms/enterprise-poc`, `aud: customer-api` (the audience mapper), `realm_access.roles: [manager, customer]` (the composite chain flattened).
4. **Browser → Customer Portal** — `react-oidc-context` exchanges the auth code for that token behind the scenes; Bob never sees a token or a redirect stutter.
5. **Customer Portal → customer-api** — `fetch('/api/orders', { headers: { Authorization: 'Bearer <token>' } })`.
6. **customer-api validates** — Signature checked against Keycloak's public key, issuer checked, audience checked against `"customer-api"`, roles unpacked from `realm_access` into ASP.NET Core claims.
7. **Policy check** — `/api/orders` requires `ManagerOrAbove`. Bob's roles include `manager` → **200 OK**. If Alice (role `customer` only) made the same call, this step returns **403** — same code path, different outcome, purely from what's in the token.

---

## 15. Bugs we actually hit running this

Worth reading even though they're fixed — this is the debugging methodology, not just the fix, and it's the part a written spec never shows you.

**Orphaned Aspire control-plane process squats on port 8080.** Killing the AppHost with `pkill` instead of `Ctrl+C` left its `dcp` child process running. The next `dotnet run` found port 8080 already taken and silently fell back to a random port — so Keycloak came up fine, just not where every other piece of config expected it.
- *Caught by:* `docker port keycloak-...` showing a random host port instead of 8080.
- *Fix:* `lsof -nP -iTCP:8080 -sTCP:LISTEN` to find the culprit, kill it, restart clean. Always shut the stack down with `Ctrl+C` in future.

**Vite 8 silently failed to install on this machine's Node version.** Vite 8 bundles a native `rolldown` binding that requires Node ≥ 20.19. This machine runs 20.13.1, just under that line — `npm install` printed an `EBADENGINE` warning (easy to miss) and quietly skipped the platform-specific binary. Both dev servers then crashed on startup with a "cannot find native binding" error, and Aspire showed no running SPA processes at all.
- *Caught by:* running `npm run dev` directly outside Aspire to see the real stack trace, instead of trusting the dashboard's silence.
- *Fix:* pinned both SPAs to Vite 6 (esbuild-based, no native binding requirement) rather than asking to upgrade Node.

**Missing audience mapper on the service account** (see §7). Not caught by a compiler or a type checker — only by decoding a live token and noticing the `aud` claim simply wasn't there.

**SAML IdP-initiated login — three wrong turns in a row, in order.** Getting Okta's tile to push an unsolicited SAML login into `customer-portal` took three separate incorrect fixes before the real one, each confirmed wrong only by testing live against a real Okta org:
1. First put an `idpInitiatedSsoUrlName` setting on the `okta-saml` **identity provider**. Did nothing — reading Keycloak's own source (`SAMLEndpoint.java`) showed the actual lookup searches **clients** by attribute, never identity providers.
2. Set the correct attribute but with **dots** (`saml.assertion.consumer.url.post`), pattern-matching against unrelated Keycloak attributes that do use dots. The real constant uses **underscores**: `saml_assertion_consumer_url_post`.
3. Set both the POST and redirect variants of that attribute "to be safe." Keycloak checks POST first when present and silently picked it — an auto-submitting HTML form doing a real `POST /` to the SPA, which Vite's dev server 404s on (it only serves `index.html` on `GET`). That's what surfaced as "localhost page can't be found" *after* the login had actually already succeeded. Fix: set only the redirect-binding attribute.
- *Caught by:* reading Keycloak's actual Java source for each step rather than continuing to guess against Admin Console field names — the docs pages themselves were incomplete on this specific feature.
- *Also surfaced along the way:* a first-time login through either broker triggers Keycloak's standard new-user onboarding (profile review, then email verification since `verifyEmail: true`) — not a bug, just easy to mistake for one mid-debugging. Verification emails land in Mailpit, not a real inbox.

---

## 16. Glossary

**Realm** — Keycloak's word for an isolated tenant — its own users, roles, and clients. This POC has exactly one, `enterprise-poc`.

**Client** — Any application registered with a realm — an SPA, a backend API, anything that either logs users in or validates their tokens.

**PKCE** — Proof Key for Code Exchange — how a public client (one that can't hold a secret, like a browser SPA) proves its identity per-login instead of with a fixed password.

**Bearer token / JWT** — A signed, self-contained proof of identity. "Bearer" means whoever holds it can use it — no further password check needed, which is why it must be transmitted and stored carefully.

**Audience (`aud`)** — The claim inside a token saying which API it was minted for. An API should reject a token whose audience doesn't name it, even if the token is otherwise perfectly valid.

**Composite role** — A role that automatically includes other roles when assigned — Keycloak's mechanism for role hierarchies.

**Service account** — A synthetic, non-human user Keycloak creates for a client, so a backend can authenticate as itself rather than as a borrowed human identity.

**Broker** — Keycloak acting as a client of another IdP (Okta, Google, SAML...) and re-issuing its own token afterward, so applications only ever deal with one issuer.
