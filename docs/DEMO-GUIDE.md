# Demo Guide

Maps each in-scope item from [`keycloak-evaluation.md`](../keycloak-evaluation.md) to a concrete action in this POC. Run everything with `dotnet run` from `src/EnterpriseIdp.AppHost` first — see [Running the stack](#running-the-stack) below.

## Seed users

All in realm `enterprise-poc`, password `ChangeMe123!` for all three:

| Username | Realm role | Notes |
|---|---|---|
| `alice.customer` | `customer` | Baseline authenticated user |
| `bob.manager` | `manager` (includes `customer`) | Can see `/api/orders` on Customer API |
| `carol.admin` | `admin` (includes `manager`, `customer`) | Forced through TOTP enrollment on first login to the Admin Portal (any user of that client is, regardless of role) |

## Running the stack

```bash
cd src/EnterpriseIdp.AppHost
dotnet run
```

Open the Aspire dashboard URL printed in the console. All six resources (`keycloak`, `mail`, `customer-api`, `admin-api`, `customer-portal`, `admin-portal`) should show **Running**. First boot pulls container images and can take a few minutes.

- Customer Portal: http://localhost:5173
- Admin Portal: http://localhost:5174
- Keycloak Admin Console: http://localhost:8080/admin (admin / admin)
- Mailpit inbox: http://localhost:8025

## §1 User Lifecycle Management

- **Create / edit / disable / lock a user**: Admin Console → Users → select `alice.customer` → toggle **Enabled**, or **Reset password**, or edit attributes directly. All one-click.
- **Cross-application user directory**: log in to Customer Portal as `bob.manager`, then open Admin Portal and log in with the *same* credentials — same realm, same user, no duplication.
- **Account status validation at login**: disable `alice.customer` in the Admin Console, then try logging in on the Customer Portal — rejected immediately.

## §2 Authentication & Login

- **Email or username + password**: log in to either portal with `alice.customer` or `alice@enterprise-poc.local` — both work (`loginWithEmailAllowed: true`).
- **External SSO via Okta**: see [OKTA-SETUP.md](OKTA-SETUP.md) — "Log in with Okta" button on the Customer Portal.
- **Branded login page per client**: open the Customer Portal login (teal header, "Customer Portal" title) vs. the Admin Portal login (maroon header, "Admin Portal" title) side by side — different `login_theme` per Keycloak client.
- **Post-login redirect**: both SPAs redirect back to their own origin after login; try changing `redirect_uri` in a request to something not in the client's allow-list — Keycloak rejects it.

## §3 Password Management

- **Complexity / history / expiry**: try registering a new user (Customer Portal login page → "Register") with a weak password — rejected per `passwordPolicy` in the realm (min length 10, upper/lower/digit/special, not username/email, reused-password blocked, forced change every 90 days).
- **Self-service reset**: Customer Portal login page → "Forgot Password?" → enter `alice@enterprise-poc.local` → check http://localhost:8025 for the reset email (Mailpit).
- **Admin-initiated reset**: Admin Console → Users → `alice.customer` → Credentials → Reset Password, or add the "Update Password" required action so she must set a new one on next login.

## §4 Account Lockout & Security

- Fail `alice.customer`'s password 5 times in a row on the Customer Portal login form → account locks (`bruteForceProtected`, `failureFactor: 5`). Admin Console → Users → `alice.customer` shows the lockout state; wait 60s (`waitIncrementSeconds`) or clear it manually.

## §5 Multi-Factor Authentication

- Log in to the **Admin Portal** as `carol.admin` (or any seed user) → forced into TOTP QR enrollment before reaching the app. The `admin-portal` client is bound to the custom `admin-browser` flow, which requires `auth-otp-form` unconditionally for every user of that client — no role check.
- Log in to the **Customer Portal** as `carol.admin` → no OTP prompt — Customer Portal is bound to the realm's default `browser` flow, which has no OTP step at all, showing MFA is enforced per-application (by which client you're authenticating to), not per-role or realm-wide.
- MFA recovery: Admin Console → Users → `carol.admin` → Credentials → delete the OTP credential → she re-enrolls on next Admin Portal login.

## §6 Token Management

- Log in anywhere, copy the access token (devtools → Application/Storage, or Network tab on any `/api/*` call), decode it at any JWT decoder — RS256-signed, `realm_access.roles` present, `aud` includes `customer-api` or `admin-api` depending on which portal issued it.
- **Refresh rotation**: capture a refresh token from the network tab, use it once (reload the SPA to trigger a silent refresh), then replay the *same* original refresh token via curl against `POST /realms/enterprise-poc/protocol/openid-connect/token` — the second use is rejected (`revokeRefreshToken: true`).
- **Emergency revocation**: Admin Console → Realm Settings → Sessions → Revocation → "Set to now" — every previously issued token stops working immediately, no restart.

## §7 Sessions

- Admin Console → Users → `alice.customer` → Sessions shows her active session, IP, and start time; she can also see and revoke it herself in the Account Console at `http://localhost:8080/realms/enterprise-poc/account`.
- Idle 30+ minutes (`ssoSessionIdleTimeout: 1800`) → next API call's token refresh fails, SPA bounces back to login.

## §8 Authorization & RBAC

- `alice.customer` (role `customer`) hitting `GET /api/orders` on the Customer API → **403** (needs `manager` or `admin`).
- `bob.manager` (role `manager`, composite includes `customer`) → **200** on both `/api/profile` and `/api/orders`.
- `carol.admin` on the Admin Portal → `GET /api/admin/users` on the Admin API succeeds; `alice.customer`'s token against the same endpoint → **403**.
- Composite roles: Admin Console → Realm Roles → `admin` → shows `manager` as an associated composite role, which itself includes `customer` — the effective-role chain is flattened straight into every admin's `realm_access.roles`.

## §9 Audit & Logging

- Admin Console → Realm Settings → Sessions/Events confirms **Save Events** and **Save Admin Events** are on. After a few logins and one admin action (e.g. disabling a user), check **Events** and **Admin Events** tabs — every action is there with timestamp, IP, and actor.

## §10 Email Notifications

- Password reset and (for new self-registrations) welcome/verification emails land in Mailpit (http://localhost:8025) — SMTP is wired to the `mail` container, no real mail server needed for the demo.

## §11 Service-to-Service Auth

- Log in to the Admin Portal as `carol.admin`, then call `GET /api/admin/customer-summary` (wire a button/fetch in devtools console, or curl with her access token). This makes Admin API fetch its **own** client-credentials token from Keycloak (`admin-api` client, service-account role `manager`) and call Customer API's `/api/internal/summary` with it — inspect that token's `aud`/`realm_access.roles` to see it's a distinct, narrowly-scoped service identity, not Carol's user token.

## §12 External IdP Management

- Covered fully in [OKTA-SETUP.md](OKTA-SETUP.md): register, configure, enable/disable without deployment.

## Known hand-authored risk: the `admin-browser` flow

The OTP flow in `keycloak/realm-export.json` was hand-written against Keycloak 26.x's known authenticator provider IDs (`auth-username-password-form`, `auth-otp-form`, etc.). If after import the Admin Portal does **not** prompt for OTP, open Admin Console → **Authentication**, confirm the `admin-browser` flow imported with its `admin-browser Forms` subflow, and that the Admin Portal client's **Advanced → Authentication flow overrides → Browser Flow** points at `admin-browser`. If the import silently dropped the flow, recreate it there: duplicate the `browser` flow, add `OTP Form` as `REQUIRED` alongside the username/password form in its `Forms` subflow, then bind it to the client.

To instead scope MFA to a specific role rather than every user of the client, add a `Condition - user role` execution as `REQUIRED` immediately before `OTP Form`, inside its own `CONDITIONAL` subflow, and set its config to the role you want to gate on.
