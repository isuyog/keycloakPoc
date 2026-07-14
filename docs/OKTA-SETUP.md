# Okta Setup — External IdP Brokering

This POC demonstrates Keycloak brokering login through Okta (evaluation §2 "External SSO / Federated Login" and §12 "External IdP Management"). The `okta` identity provider is already declared in [`keycloak/realm-export.json`](../keycloak/realm-export.json) with placeholder values — you need a real Okta developer org to fill them in.

Okta credentials are per-developer secrets and are **not** committed to source control. Configure them after the realm import, directly in the running Keycloak Admin Console.

## 1. Create a free Okta developer org

1. Go to Okta's developer signup and create a free org (this is the only step that requires visiting an external URL — do it in your own browser).
2. Note your org's base domain, e.g. `dev-12345678.okta.com`.

## 2. Register an OIDC Web app in Okta

1. In the Okta Admin Console: **Applications → Applications → Create App Integration**.
2. Sign-in method: **OIDC - OpenID Connect**. Application type: **Web Application**.
3. Grant type: keep **Authorization Code** enabled.
4. Sign-in redirect URI: `http://localhost:8080/realms/enterprise-poc/broker/okta/endpoint`
   (matches Keycloak's standard broker callback path: `{authServerUrl}/realms/{realm}/broker/{alias}/endpoint`, where alias is `okta`.)
5. Sign-out redirect URI: `http://localhost:8080/realms/enterprise-poc/broker/okta/endpoint/logout_response`
6. Assign the app to yourself (or "Everyone" for the demo) under **Assignments**.
7. Save, then copy the **Client ID** and **Client secret** from the app's General tab.
8. Under **Security → API → Authorization Servers**, open the `default` server and copy its **Issuer URI** (e.g. `https://dev-12345678.okta.com/oauth2/default`).

## 3. Wire the credentials into Keycloak

With the stack running (`dotnet run` from `EnterpriseIdp.AppHost`):

1. Open the Keycloak Admin Console (via the Aspire dashboard, or `http://localhost:8080/admin`), realm `enterprise-poc`.
2. **Identity Providers → okta**.
3. Replace the placeholder fields:
   - Client ID → your Okta app's Client ID
   - Client Secret → your Okta app's Client secret
   - Authorization URL → `https://<your-okta-domain>/oauth2/default/v1/authorize`
   - Token URL → `https://<your-okta-domain>/oauth2/default/v1/token`
   - User Info URL → `https://<your-okta-domain>/oauth2/default/v1/userinfo`
   - JWKS URL → `https://<your-okta-domain>/oauth2/default/v1/keys`
   - Issuer → `https://<your-okta-domain>/oauth2/default`
4. Save.

## 4. Test it

Open the Customer Portal (`http://localhost:5173`) and click **Log in with Okta**. This calls `signinRedirect` with `kc_idp_hint=okta`, which sends the browser straight to Keycloak's broker redirect for the `okta` alias — skipping Keycloak's own login form entirely. After authenticating with Okta, you land back on the Customer Portal already signed in.

Inspect the access token in devtools (`auth.user.access_token` from `react-oidc-context`, or the Network tab): the token's `iss` claim is Keycloak's own issuer (`http://localhost:8080/realms/enterprise-poc`), never Okta's. This is the point of brokering — the application only ever receives a Keycloak-issued JWT (evaluation §6 "Applications Never Receive External IdP Tokens").

## Toggling the IdP without a deployment

Disable the button instantly: **Identity Providers → okta → Enabled → off → Save**. No restart, no code change — demonstrates evaluation §12 "Enable / Disable IdP Without Deployment."

## 5. IdP-initiated login (click a tile in Okta, land in the app)

Everything above is **SP-initiated** — the flow always starts at Customer Portal. OIDC has no way to genuinely "push" a login the way SAML tiles do (there's no assertion that can be POSTed cold — PKCE specifically requires the app to generate a secret *before* redirecting out). What OIDC defines instead is **third-party-initiated login**: Okta redirects the browser to a URL you register, and the app, on loading that URL, immediately starts its own normal SP-initiated flow. From the user's perspective it's indistinguishable from a true IdP-initiated flow — click the Okta tile, land in the app, already signed in.

Customer Portal already has the landing route wired up: `/sso/okta` ([`src/App.tsx`](../src/web/customer-portal/src/App.tsx)) auto-triggers `signinRedirect({ extraQueryParams: { kc_idp_hint: 'okta' } })` the instant it loads, with no button click needed.

To wire Okta up to use it:

1. In the Okta Admin Console, open your app (**Applications → Applications → your app → General**).
2. Edit **General Settings** → **Login initiated by** → change from *App Only* to **Either Okta or App**.
3. This reveals a **Login flow** section — choose **Redirect to app to initiate login (OIDC compliant)** and set **Initiate Login URI** to:
   ```
   http://localhost:5173/sso/okta
   ```
4. Leave **Application visibility** checked so the tile shows on the Okta End-User Dashboard, and confirm the app is assigned to your test user under **Assignments**.
5. Save.

**Test it:** log into the Okta End-User Dashboard (`https://<your-okta-domain>/app/UserHome`) as the assigned user, find the app's tile, and click it. Okta redirects the browser to `/sso/okta`, which immediately redirects into the Keycloak broker flow for `okta` — since you're already authenticated at Okta, this typically completes with no further prompts, and you land back on Customer Portal signed in.

**What this proves, and what it doesn't:** it confirms Okta can be the starting point of the flow, not just Keycloak's login page — the practical thing "IdP-initiated" is usually asked to demonstrate. It does *not* mean Keycloak ever accepts an unsolicited token; every request, including this one, is still a real Authorization Code + PKCE exchange that Customer Portal initiates itself, just automatically. A literal unsolicited push (no redirect back to the IdP at all) is a SAML-specific pattern — Keycloak's SAML identity providers have a dedicated "IdP-initiated SSO URL Name" field for exactly that, but it isn't available for OIDC providers like this one, in Keycloak or in the protocol itself.

## 6. SAML broker (if your organization's Okta app is SAML-only)

Realistically, many enterprise Okta integrations are configured as SAML rather than OIDC. Keycloak brokers SAML just as natively as OIDC — it's a separate identity provider type, not a workaround. A second identity provider, `okta-saml`, is already declared in [`keycloak/realm-export.json`](../keycloak/realm-export.json) alongside the OIDC one, with placeholder values. Customer Portal already has a **Log in with Okta (SAML)** button wired to it (`kc_idp_hint=okta-saml`).

The upside of the SAML path: it gets you a **genuinely native IdP-initiated flow** — no app-side redirect trick required, unlike the OIDC section above. SAML natively supports an unsolicited assertion POST straight from the Okta tile.

### 6.1 Register a SAML app in Okta

1. **Applications → Applications → Create App Integration → SAML 2.0**.
2. **Single sign-on URL (ACS URL)**:
   ```
   http://localhost:8080/realms/enterprise-poc/broker/okta-saml/endpoint/clients/customer-portal
   ```
   This is the *client-scoped* broker endpoint, not the plain `/broker/okta-saml/endpoint` path — Keycloak needs this specific form to know which client to land the user on when there's no preceding request to correlate against (i.e., for the tile-click case). The final `customer-portal` segment isn't matched against the identity provider at all — Keycloak looks it up as a **client attribute**: `customer-portal`'s `saml_idp_initiated_sso_url_name` attribute (already set in `realm-export.json`) must equal this exact string, or Keycloak throws "client not found" regardless of how correctly the identity provider itself is configured. It also transparently handles the normal SP-initiated case (when Customer Portal's own button starts the flow), so you don't need a second URL.
3. **Audience URI (SP Entity ID)**: `http://localhost:8080/realms/enterprise-poc` (Keycloak's realm issuer — its identity as a SAML Service Provider).
4. Name ID format: **Persistent**. Application username: email (or whatever matches how your users are provisioned).
5. Assign the app to your test user under **Assignments**, and leave app visibility on so a tile appears on the Okta End-User Dashboard.
6. Save, then open the app's **Sign On** tab and copy three things Keycloak needs:
   - **Sign-on URL** → Keycloak's `singleSignOnServiceUrl`
   - **Issuer** → Keycloak's `idpEntityId`
   - **Signing Certificate** (download it, then base64-encode the certificate body without the `BEGIN/END CERTIFICATE` lines) → Keycloak's `signingCertificate`

### 6.2 Wire the metadata into Keycloak

1. Admin Console → realm `enterprise-poc` → **Identity Providers → okta-saml**.
2. Replace the placeholder fields with the three values from 6.1, plus `singleLogoutServiceUrl` if you want SLO too (same app, "SLO" section).
3. Save.

### 6.3 Test SP-initiated (the button)

Open Customer Portal, click **Log in with Okta (SAML)**. Same shape as the OIDC button — Keycloak redirects to Okta, Okta authenticates and POSTs a signed SAML assertion back to Keycloak's broker endpoint, Keycloak verifies the signature against the certificate you pasted in, then re-issues its own OIDC JWT to the SPA exactly as before.

### 6.4 One more client attribute this actually requires

Beyond `saml_idp_initiated_sso_url_name` from step 6.1, `customer-portal` needs a second attribute — **`realm-export.json` already has both**, but if you're configuring this by hand or troubleshooting a different client, both matter:

```json
"saml_idp_initiated_sso_url_name": "customer-portal",
"saml_assertion_consumer_url_redirect": "http://localhost:5173/"
```

Without the second one, Keycloak accepts the unsolicited assertion fine but then has nowhere to send the browser afterward, and throws **"invalid redirect uri."**

**Do not also set `saml_assertion_consumer_url_post`.** Keycloak checks that attribute first, and if it's present, uses SAML **POST binding** — an auto-submitting HTML form that does a real browser `POST` straight to the target URL. Vite's dev server (and most static SPA hosts) only serve `index.html` on `GET` requests; a `POST /` returns a bare 404, which is what actually causes "localhost page can't be found" after an otherwise-successful login. Setting only `saml_assertion_consumer_url_redirect` forces **redirect binding** instead — a normal `302` with the response as a query string, i.e. an ordinary `GET /` that any SPA dev server handles fine.

### 6.5 Test true IdP-initiated (the tile) — verified working end to end

Log into the Okta End-User Dashboard directly (`https://<your-okta-domain>/app/UserHome`), click the tile. Okta POSTs the SAML assertion straight to the ACS URL from step 6.1 — **no redirect back through Customer Portal first**. What actually happens next, confirmed by testing this against a real Okta org:

1. **First login for a given Okta identity**: Keycloak has no matching local user yet, so it runs its standard **First Broker Login** flow — you'll see a profile-review/registration form, then (because this realm has `verifyEmail: true`) an email verification step. Check **Mailpit** (`http://localhost:8025`) for that email — it isn't sent anywhere real. Click the link inside to complete it. This only happens once per Okta identity; it's normal new-user onboarding, not a bug.
2. Keycloak then establishes your Keycloak session and redirects the browser to `http://localhost:5173/?SAMLResponse=...` (the query param is harmless and ignored). You land on Customer Portal's plain "Sign in" screen — **not yet showing you as logged in**.
3. Click **any** login button there (even the plain "Log in with Keycloak" one). It completes **instantly, with no password prompt and no bounce back to Okta**, because your Keycloak session from step 2 is already live.

Step 3 is unavoidable and isn't specific to this setup — a public browser SPA can never receive a token it didn't request itself; that's what PKCE exists to prevent, for every OIDC app on every platform. What we've confirmed here is the maximum honestly achievable: a **genuinely unsolicited SAML push** (steps 1–2, no app-side redirect trick, no bookmark-link substitute) followed by one unavoidable, but completely silent, SSO-backed click.

### Caveat

Exact Okta Admin Console field names/layout may shift over time — if a field isn't exactly where described in 6.1, look for the SAML equivalent (Sign-on URL / ACS URL, Issuer / Entity ID, Signing Certificate are the three values that matter). `signingCertificate` **must** be the raw base64 body only — Keycloak's import rejects a value that still has PEM header/footer lines.

### Debugging notes — three real mistakes made building this, in order

1. **Wrong object entirely.** First attempt put an `idpInitiatedSsoUrlName` setting on the `okta-saml` **identity provider**. Silently did nothing. Keycloak's actual lookup (confirmed by reading `SAMLEndpoint.java`) is `session.clients().searchClientsByAttributes(realm, Collections.singletonMap("saml_idp_initiated_sso_url_name", clientUrlName), 0, 1)` — it searches **clients** by attribute, never identity providers.
2. **Wrong key format.** Second attempt set the assertion-consumer-URL attributes using dots (`saml.assertion.consumer.url.post`) by pattern-matching against unrelated Keycloak attributes that do use dots. The actual constants (`SamlProtocol.SAML_ASSERTION_CONSUMER_URL_POST_ATTRIBUTE` / `..._REDIRECT_ATTRIBUTE`) use **underscores**: `saml_assertion_consumer_url_post`, `saml_assertion_consumer_url_redirect`.
3. **Wrong binding.** Third attempt set both the POST and redirect attributes "to be safe." Keycloak checks POST first when present, silently picked POST binding, and that's what produced "localhost page can't be found" — see 6.4 above. Setting *only* the redirect attribute was the actual fix.

If you're troubleshooting a similarly "should just work" Keycloak SAML/broker feature and getting a generic error, this is the general lesson: Keycloak's Admin Console UI and docs don't always surface every relevant attribute clearly — reading the actual source (`SAMLEndpoint.java`, `SamlService.java`, `SamlProtocol.java` in the `keycloak/keycloak` repo) settled every one of these faster than guessing against the UI would have.
