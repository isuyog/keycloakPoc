# Keycloak Enterprise IdP Evaluation

> **Verdict Summary:** Keycloak covers ~84% of enterprise requirements natively or with simple configuration. It is a strong choice for most organizations. Gaps exist in soft-delete, approval workflows, inactivity-based disabling, concurrent session limits, and advanced email notifications — all of which require custom SPI development or scheduled scripts.

---

## Score Legend

| Score | Meaning |
|-------|---------|
| ⭐⭐⭐⭐⭐ 5/5 | Full native support — works out of the box |
| ⭐⭐⭐⭐ 4/5 | Works with configuration or minor theme customization |
| ⭐⭐⭐ 3/5 | Needs a community extension or non-trivial workaround |
| ⭐⭐ 2/5 | Requires custom SPI code or external tooling |
| ⭐ 1/5 | Not feasible without major engineering effort |

## Implementation Tags

- `Native` — zero configuration, works immediately
- `Config` — needs a setting change or UI configuration
- `Extension` — community/third-party plugin required
- `Custom Dev` — requires writing a Keycloak SPI or external service

---

## Overall Score: 4.2 / 5.0

| Category | Score |
|----------|-------|
| User Lifecycle Management | 4.1 / 5 |
| Authentication & Login | 4.2 / 5 |
| Password Management | 4.5 / 5 |
| Account Lockout & Security | 3.3 / 5 |
| Multi-Factor Authentication | 4.2 / 5 |
| Token Management | 4.7 / 5 |
| Sessions & Session Lifecycle | 4.0 / 5 |
| Authorization & RBAC | 4.4 / 5 |
| Audit & Logging | 4.3 / 5 |
| Email Notifications | 3.3 / 5 |
| Service-to-Service Auth | 5.0 / 5 |
| External IdP Management | 4.5 / 5 |

---

## 1. User Lifecycle Management

### Create User Account — ⭐⭐⭐⭐⭐ 5/5 `Native`
Admin Console + Admin REST API + self-registration are all supported out of the box. No extra work needed.

### Edit User Profile — ⭐⭐⭐⭐⭐ 5/5 `Native`
Full user attribute editing via Admin Console, REST API, and User Account Console (for self-service). Custom user profile attributes (address, department, etc.) are supported.

### Disable User Account — ⭐⭐⭐⭐⭐ 5/5 `Native`
Toggle the "Enabled" flag on any user. Disabled users receive an error at login instantly. Available as a one-click action in the Admin Console or a single REST API call.

### Lock User Account — ⭐⭐⭐⭐ 4/5 `Config`
Manual lock via Admin Console or REST API. Keycloak also auto-locks accounts via Brute Force Protection after a configurable number of failed login attempts. Unlocking is equally straightforward.

### Unlock User Account — ⭐⭐⭐⭐ 4/5 `Config`
Admin unlocks via console or REST API. Brute Force settings also support auto-unlock after a configurable cooldown period — no admin intervention needed in that case.

### Soft-Delete User Account — ⭐⭐ 2/5 `Custom Dev`
No native soft-delete support. **Workaround:** Set a custom attribute (e.g., `status=deleted`) and simultaneously disable the account. Hard deletion via API permanently removes the record. If soft-delete is a strict requirement, this gap needs a custom wrapper layer around the Admin REST API.

### Account Status Validation at Login — ⭐⭐⭐⭐⭐ 5/5 `Native`
Keycloak checks enabled status, lockout state, and credential validity on every single login attempt automatically. Nothing to configure — this is always enforced.

### Cross-Application User Directory — ⭐⭐⭐⭐⭐ 5/5 `Native`
One Keycloak realm = one shared user directory for all registered client applications. All apps share the same users, credentials, and profile data without any duplication.

### Cross-Application Role Visibility — ⭐⭐⭐⭐ 4/5 `Config`
Realm-level roles are shared across all clients by default. Client-specific roles are scoped to that application but can be mapped to realm roles using Role Mappers, making them accessible to other apps.

### Approval Workflow for User Provisioning — ⭐⭐ 2/5 `Custom Dev`
No built-in multi-step approval workflow. Options: (a) custom Keycloak SPI that intercepts self-registration and queues it for approval, (b) integration with an external workflow tool (Camunda, Temporal, custom REST service). Self-registration with email verification is built in but is not the same as a human-approval workflow.

### Inactivity-Based Account Disable — ⭐⭐ 2/5 `Custom Dev`
No native scheduler for this. **Workaround:** A cron job or scheduled service queries the Admin REST API for user login event timestamps, identifies users inactive beyond the threshold, and calls the disable API. Not complex to build, but requires external infrastructure.

### Unified User Identity Repository — ⭐⭐⭐⭐⭐ 5/5 `Native`
All users are stored in Keycloak's database. LDAP/Active Directory can be federated in as a user storage provider, making Keycloak the single unified identity layer across all user stores.

### Central Management UI — ⭐⭐⭐⭐⭐ 5/5 `Native`
The Keycloak Admin Console is a full-featured web interface covering users, roles, clients, authentication flows, identity providers, and all settings. The new Admin UI (shipped in Keycloak 20+) is significantly improved.

---

## 2. Authentication & Login

### Email + Password Login — ⭐⭐⭐⭐⭐ 5/5 `Config`
Enable "Email as username" in Realm Settings. Keycloak's login form then accepts email + password. One setting toggle — no code required.

### Username + Password Login — ⭐⭐⭐⭐⭐ 5/5 `Native`
Default out-of-the-box behavior. Users log in with their username and password without any configuration.

### External SSO / Federated Login — ⭐⭐⭐⭐⭐ 5/5 `Native`
Keycloak ships with full identity brokering. Supports SAML 2.0, OpenID Connect, Google, GitHub, Microsoft, Facebook, LinkedIn, and custom providers. Configuration is entirely UI-driven.

### Login Type Segregation — ⭐⭐⭐ 3/5 `Config`
Different authentication flows can be assigned per client. You can allow password login for App A and force SSO-only for App B. Requires creating and assigning custom authentication flows per client — not complex, but requires understanding of Keycloak's flow system.

### Post-Login Redirect — ⭐⭐⭐⭐⭐ 5/5 `Native`
Standard OAuth2/OIDC `redirect_uri` parameter. Keycloak validates it against the allowed redirect URI list configured per client before redirecting. Wildcards and exact matches supported.

### New Device / Unknown Location Alert — ⭐⭐ 2/5 `Custom Dev`
Not built in. Keycloak logs every login event with IP address. A custom event listener SPI is required to detect new IP/device patterns and trigger alerts (email, Slack, etc.). Needs non-trivial fingerprinting logic.

### Login Activity Logging — ⭐⭐⭐⭐⭐ 5/5 `Config`
Enable "Save Events" under Realm Settings > Events. Every login success and failure is stored with timestamp, source IP, user agent, and user details. Queryable via the Admin Console or Events REST API.

### Branded Login Page (Per-Application) — ⭐⭐⭐⭐ 4/5 `Config`
Custom Freemarker themes can be applied per realm. Using the `login_theme` client attribute, different clients within the same realm can render completely different branded login pages — different logos, colours, and layouts.

### Help / Contact Support on Login Page — ⭐⭐⭐⭐ 4/5 `Config`
Customize the Freemarker login page template (HTML/CSS) to add a help link, phone number, or support chat button. Standard front-end customization — no backend code required.

### Federation-Only Client Mode — ⭐⭐⭐⭐ 4/5 `Config`
Use the "Identity Provider Redirector" authenticator in a custom authentication flow and assign it to a specific client. Users of that client are forced to authenticate via an external IdP with no username/password option shown.

---

## 3. Password Management

### Password Complexity Enforcement — ⭐⭐⭐⭐⭐ 5/5 `Config`
Configure in Realm Settings > Password Policy. Available rules: minimum length, uppercase letters, lowercase letters, digits, special characters, and a free-form regex pattern. All UI-driven.

### Block Username/Email in Password — ⭐⭐⭐⭐⭐ 5/5 `Config`
Add "Username Not In Password" to the Password Policy. One-line addition. Keycloak automatically rejects passwords that contain the user's username or email.

### Password Expiry (Configurable) — ⭐⭐⭐⭐⭐ 5/5 `Config`
Add "Password Age" policy in days. After expiry, users are forced to set a new password on next login before they can access any application. Configurable per realm.

### Password History / Reuse Prevention — ⭐⭐⭐⭐⭐ 5/5 `Config`
Add "Password History" policy specifying the number of previous passwords to block. Keycloak stores hashed history entries and automatically rejects passwords that match any of them.

### Self-Service Password Change — ⭐⭐⭐⭐⭐ 5/5 `Native`
Users visit their Account Console (`https://your-domain/realms/{realm}/account`) to change their own password. No admin involvement required. Available out of the box.

### Forgot Password / Self-Service Reset — ⭐⭐⭐⭐⭐ 5/5 `Config`
Enable "Forgot Password" in Realm Settings > Login. A "Forgot Password?" link appears on the login page. Users enter their email and receive a reset link. No code required.

### Password Reset via Email Link — ⭐⭐⭐⭐⭐ 5/5 `Native`
The default reset flow sends a time-limited, single-use secure link to the user's email. Clicking it opens a new password form. Built in and fully operational with zero additional configuration.

### Password Reset via Security Questions — ⭐⭐⭐ 3/5 `Extension`
Not built in by default. Available via third-party Keycloak extensions (e.g., `keycloak-secret-question-authenticator` on GitHub). Can be wired into the authentication flow as a custom required action. Stable but requires vetting the extension.

### Admin / Help-Desk-Initiated Reset — ⭐⭐⭐⭐⭐ 5/5 `Native`
Admin sends the "Update Password" required action to a user via the Admin Console or REST API. On their very next login — regardless of when — the user is forced to set a new password before accessing anything.

### Password Verify API — ⭐⭐⭐ 3/5 `Config`
No dedicated "verify this password" endpoint. **Workarounds:** (a) Resource Owner Password Credentials (ROPC) grant — attempt a token request and check the response; (b) custom REST SPI that wraps Keycloak's credential validation internally. ROPC is being deprecated in OIDC, so option (b) is preferred long-term.

### Notification on Password Change — ⭐⭐⭐⭐ 4/5 `Config`
Configure the Email Event Listener SPI to listen for the `UPDATE_PASSWORD` event. Keycloak ships with an email listener that just needs to be activated and pointed at an SMTP server. Minor template customization recommended.

---

## 4. Account Lockout & Security

### Automatic Lockout on Failed Attempts — ⭐⭐⭐⭐⭐ 5/5 `Config`
Enable Brute Force Protection in Realm Settings > Security Defenses. Set max failures and wait period. Keycloak auto-locks after the threshold. Very simple to configure.

### Lockout Duration Options — ⭐⭐⭐⭐⭐ 5/5 `Config`
Configure "Wait Increment", "Max Wait", and "Failure Reset Time" independently. Supports progressive lockout (each failure increases wait time up to a maximum). Highly flexible.

### User Notification on Lockout — ⭐⭐⭐ 3/5 `Extension`
Not automatic out of the box. Requires a custom event listener SPI that listens for `USER_DISABLED_BY_PERMANENT_LOCKOUT` or `LOGIN_ERROR` events and sends an email notification to the locked-out user.

### Admin / Security Team Alert on Lockout — ⭐⭐⭐ 3/5 `Extension`
Same event listener approach. The listener can push to a Slack webhook, PagerDuty, SIEM, or security team email when lockout events fire. Custom code is required but the pattern is well-established.

### IP Whitelisting Support — ⭐⭐ 2/5 `Custom Dev`
No native per-user or per-client IP allowlist in Keycloak. **Options:** (a) Custom authenticator SPI that reads the request IP and allows/blocks it against a configurable list; (b) Handle at the reverse proxy / WAF layer (nginx, AWS ALB, Cloudflare) — the more common enterprise approach. Recommended to handle at the infrastructure layer.

### Suspicious Activity Detection — ⭐⭐ 2/5 `Custom Dev`
Keycloak has no ML-based risk scoring or anomaly detection. It does generate detailed events (failed logins, new IPs, rapid attempts). These can be streamed to a SIEM (Splunk, Elastic, Datadog) for external detection. Keycloak provides the raw signals; intelligence must come from elsewhere.

---

## 5. Multi-Factor Authentication

### MFA Policy Mode (Mandatory vs Optional) — ⭐⭐⭐⭐⭐ 5/5 `Config`
Use the "Conditional OTP" authenticator in the authentication flow. Set a realm attribute or user attribute as the condition to make MFA mandatory for all users, for specific groups, or optional by user preference.

### TOTP Authenticator App Support — ⭐⭐⭐⭐⭐ 5/5 `Native`
Fully built in. Compatible with Google Authenticator, Authy, Microsoft Authenticator, and any RFC 6238 TOTP-compliant app. QR code enrollment is included in the UI.

### Email OTP Support — ⭐⭐⭐⭐⭐ 5/5 `Native`
Available natively in recent Keycloak versions (22+). Add the "Email OTP" authenticator to your authentication flow. Sends a time-limited, single-use code to the user's registered email address.

### SMS OTP Support — ⭐⭐⭐ 3/5 `Extension`
Not built in. Requires a custom SPI that integrates with SMS gateways (Twilio, AWS SNS, Vonage, MessageBird). Several community extensions are available on GitHub. Functional but requires setup, testing, and ongoing maintenance of the gateway integration.

### User Can Select Preferred MFA Method — ⭐⭐⭐⭐ 4/5 `Config`
Place multiple MFA authenticators (TOTP, Email OTP) in the authentication flow using "ALTERNATIVE" execution mode. Keycloak presents all methods the user has enrolled in and lets them pick at login time.

### User Can Register Multiple MFA Methods — ⭐⭐⭐⭐ 4/5 `Native`
Users can register multiple OTP devices (e.g., two different authenticator apps) in their Account Console. Each device is named and listed. All are available during authentication.

### Service Account MFA Exemption — ⭐⭐⭐⭐⭐ 5/5 `Native`
Service accounts use the Client Credentials grant — there is no user login interaction, so MFA simply does not apply. This is by design and requires no configuration to exempt them.

### MFA Recovery: Help Desk Path — ⭐⭐⭐⭐ 4/5 `Config`
Admin removes the user's OTP credential via the Admin Console or REST API (`DELETE /admin/realms/{realm}/users/{id}/credentials/{credentialId}`). The user is then prompted to re-enroll on next login. Simple and clean.

### MFA Recovery: Secondary Method — ⭐⭐⭐ 3/5 `Config`
Backup codes can be configured as an alternative in the authentication flow. Not fully automated out of the box — requires authentication flow design. Third-party extensions offer more polished backup code UX with printable recovery sets.

### No Trusted Device Bypass — ⭐⭐⭐⭐ 4/5 `Config`
Keycloak does not bypass MFA for "trusted devices" by default. The "Remember Me" feature extends the SSO session duration but does not skip MFA challenges. Enforce strict per-session MFA by configuring the authentication flow to always require OTP.

### MFA Enrollment Trigger at First Login — ⭐⭐⭐⭐⭐ 5/5 `Config`
Add "Configure OTP" as a default required action in Realm Settings > Required Actions. All new users are automatically forced to enroll in MFA on their very first login before accessing any application.

### MFA Re-Challenge After Session Inactivity — ⭐⭐⭐ 3/5 `Config`
Session timeout (idle or max) forces full re-authentication including MFA. For mid-session re-challenge on sensitive actions, Keycloak supports Step-Up Authentication using ACR (Authentication Context Class Reference) claims — requires application-level integration to request an elevated ACR.

---

## 6. Token Management

### RS256-Signed JWT Access Tokens — ⭐⭐⭐⭐⭐ 5/5 `Native`
RS256 is the default signing algorithm. Keycloak also supports RS384, RS512, ES256, ES384, ES512, PS256, PS384, PS512, and HS256. All configurable per realm in the Keys settings tab.

### Opaque Refresh Tokens (Server-Side) — ⭐⭐⭐⭐⭐ 5/5 `Native`
Refresh tokens are opaque random strings by default. Keycloak validates them server-side on each use. They are never decodable by client applications, protecting session continuity data.

### Configurable Token TTL — ⭐⭐⭐⭐⭐ 5/5 `Config`
Set access token lifespan, refresh token lifespan, and SSO session idle/max in Realm Settings > Tokens. Each individual client can also override the realm defaults for its specific use case.

### Refresh Token Rotation + Theft Detection — ⭐⭐⭐⭐⭐ 5/5 `Config`
Enable "Revoke Refresh Token" in Realm Settings > Tokens. Every refresh token use issues a brand new token and invalidates the previous one. Reuse of an old, already-consumed refresh token triggers full session revocation (theft detection by RFC 6749 spec).

### Admin Token Revocation (Emergency Kill Switch) — ⭐⭐⭐⭐⭐ 5/5 `Native`
In the Admin Console, go to Realm Settings > Sessions > Revocation. Set a "Not Before" timestamp. Every token issued before that moment is instantly rejected by all Keycloak-protected resources. Immediate, realm-wide effect.

### Applications Never Receive External IdP Tokens — ⭐⭐⭐⭐⭐ 5/5 `Native`
By architectural design, Keycloak brokers external IdP sessions internally. Applications always receive Keycloak-issued JWT tokens — never the raw Google, Microsoft, or SAML tokens from the upstream provider. The external tokens stay inside Keycloak.

### Token Size / Claim Minimization — ⭐⭐⭐⭐⭐ 5/5 `Config`
Use Protocol Mappers to control exactly which claims appear in each token type (access token, ID token, userinfo). Remove standard mappers you don't need. Per-client mapper scopes allow fine-grained control per application.

### Token Privacy — No PHI in Plaintext JWT — ⭐⭐⭐⭐ 4/5 `Config`
Configure Protocol Mappers to exclude sensitive or PHI fields from access tokens. Note that JWTs are base64-encoded, not encrypted, by default (readable by anyone who intercepts them). For true claim confidentiality, enable **JWT Encryption (JWE)** — Keycloak supports it but it requires additional configuration and client-side decryption support.

### Secure Token Storage Guidance — ⭐⭐⭐ 3/5 `Config`
Keycloak documentation and security guides cover best practices (HttpOnly cookies, token binding, etc.). However, enforcing secure storage in client applications is outside Keycloak's control. This is an application architecture concern, not an IdP feature.

---

## 7. Sessions & Session Lifecycle

### Configurable Session Idle Timeout — ⭐⭐⭐⭐⭐ 5/5 `Config`
Set "SSO Session Idle" in Realm Settings > Sessions. Any session with no activity longer than this value is automatically expired. Per-client overrides available.

### Configurable Maximum Session Duration — ⭐⭐⭐⭐⭐ 5/5 `Config`
Set "SSO Session Max" to cap the total lifetime of any session regardless of activity. This is an absolute ceiling — even active users are forced to re-authenticate after this limit is reached.

### Session Expiry Warning Notification — ⭐⭐ 2/5 `Custom Dev`
No built-in session expiry warning. Client applications must read the `exp` claim from the access token and implement their own countdown timer and warning UI (e.g., "Your session expires in 5 minutes"). This is a front-end concern.

### Concurrent Session Limits — ⭐⭐ 2/5 `Extension`
Not built in natively. Requires a custom Keycloak SPI or community extension. Several open-source implementations enforce max-N-concurrent-sessions per user (kicking the oldest session when the limit is exceeded). Requires vetting and maintenance.

### Comprehensive Session Invalidation Triggers — ⭐⭐⭐⭐⭐ 5/5 `Native`
Sessions are automatically invalidated on: explicit logout, password change, admin revocation, Not-Before policy update, idle timeout expiry, and max session lifetime. All enforced without application-level code.

### Session Inventory — Admin and User Visibility — ⭐⭐⭐⭐⭐ 5/5 `Native`
Admin Console shows all active sessions per user or per client with IP address and start time. Users can see and individually revoke their own active sessions in the Account Console — no admin involvement needed.

---

## 8. Authorization & RBAC

### Role Assignment to Users — ⭐⭐⭐⭐⭐ 5/5 `Native`
Assign realm-level or client-specific roles directly to users, or via group membership. All available in the Admin Console UI or via the Admin REST API. Bulk assignment through group roles is also supported.

### Roles Embedded in JWT Claims — ⭐⭐⭐⭐⭐ 5/5 `Native`
Realm roles appear in the `realm_access.roles` array in every access token automatically. Client-specific roles appear in `resource_access.[client-id].roles`. No Protocol Mapper configuration needed — this is the default behavior.

### Role Hierarchy Support — ⭐⭐⭐⭐ 4/5 `Config`
Keycloak supports **Composite Roles** — a role that automatically includes other roles when assigned. A user assigned a "Manager" composite role automatically inherits all roles that "Manager" includes. Not a strict parent-child tree but achieves hierarchy behavior effectively.

### Compute and Surface Effective Role — ⭐⭐⭐⭐ 4/5 `Config`
When composite roles are assigned, Keycloak flattens and includes the complete effective role set in the JWT token automatically. Applications receive the full expanded list — no server-side lookup needed at the application layer.

### Entity-Level Access Scoping — ⭐⭐⭐⭐ 4/5 `Config`
Keycloak **Authorization Services** (UMA 2.0) provides fine-grained resource-level and policy-based access control (e.g., "User X can read Resource Y but not delete it"). Powerful and standards-based, but more complex to configure and operate than basic RBAC.

---

## 9. Audit & Logging

### Login Event Logging (Success + Failure) — ⭐⭐⭐⭐⭐ 5/5 `Config`
Enable "Save Events" in Realm Settings > Events. Every login success and failure is stored with timestamp, source IP, session ID, and user details. Queryable via Admin Console UI or the Events REST API.

### Administrative Action Logging — ⭐⭐⭐⭐⭐ 5/5 `Config`
Enable "Admin Events" in Realm Settings > Events. Every create, update, and delete operation on users, roles, clients, and realm settings is captured — including who performed it and when.

### Role and Authorization Context Logging — ⭐⭐⭐ 3/5 `Config`
Role assignment and removal are captured as admin events. Fine-grained authorization decisions (from Keycloak Authorization Services) are logged at the IdP level. Authorization decisions made by applications themselves require application-level logging — Keycloak cannot log what happens inside an app after the token is issued.

### Audit Log Retention and Query — ⭐⭐⭐⭐ 4/5 `Config`
Set the event retention period in Realm Settings. Query via Admin Console or the REST API. For long-term retention beyond what the database holds, export events to Elasticsearch, Splunk, or any SIEM using a custom event listener SPI — a well-established integration pattern.

---

## 10. Email Notifications

### Welcome / Account Activation Email — ⭐⭐⭐⭐⭐ 5/5 `Config`
Enable "Verify Email" required action in the realm. Keycloak sends a welcome/activation email on registration. HTML template is fully customizable per realm theme and supports internationalization.

### Password Reset Email — ⭐⭐⭐⭐⭐ 5/5 `Native`
Built into the Forgot Password flow. Email template is customizable per realm. Supports i18n. Keycloak handles delivery via your configured SMTP server settings in Realm Settings > Email.

### Password Change Confirmation Email — ⭐⭐⭐ 3/5 `Extension`
Not sent by default after a password change. Requires adding a custom event listener SPI that handles the `UPDATE_PASSWORD` event and sends a confirmation email. The SPI pattern is well-documented and not complex to implement.

### Account Lockout Email — ⭐⭐⭐ 3/5 `Extension`
Not automatic. Requires a custom event listener that listens for `USER_DISABLED_BY_PERMANENT_LOCKOUT` and sends a notification email to the user. Same SPI pattern as above.

### New Device / Suspicious Login Alert Email — ⭐⭐ 2/5 `Custom Dev`
No built-in device fingerprinting or location detection. Requires a custom event listener that compares login IPs/user agents against known values per user and sends alert emails. Non-trivial to implement well without false positives.

### Password Expiry Warning Email — ⭐⭐ 2/5 `Custom Dev`
No built-in email scheduler. Requires an external cron job that queries the Admin REST API for user password ages, identifies users nearing expiry, and sends warning emails through your mail service. Infrastructure exists outside Keycloak.

---

## 11. Service-to-Service Authentication

### Per-Service Credentials — ⭐⭐⭐⭐⭐ 5/5 `Native`
Each service gets its own Keycloak client with a unique client ID and client secret. Full isolation between services. The OAuth2 Client Credentials grant is used for machine-to-machine authentication. Client secrets can be rotated from the Admin Console.

### Signed Role Context Propagation — ⭐⭐⭐⭐⭐ 5/5 `Native`
Service account tokens are RS256-signed JWTs containing the service's assigned realm and client roles. Downstream services validate the JWT signature and read roles from the token — no additional lookup or shared context needed.

### Service Account Management — ⭐⭐⭐⭐⭐ 5/5 `Native`
Enable "Service Accounts Enabled" on any Keycloak client. Assign roles directly to that service account. Manage, rotate, and audit credentials entirely from the Admin Console. REST API also available for automation.

---

## 12. External IdP Management

### Register New External IdP — ⭐⭐⭐⭐⭐ 5/5 `Native`
Admin Console > Identity Providers > Add Provider. Supports OIDC, SAML 2.0, Google, GitHub, Microsoft, Facebook, and custom providers. Full UI-driven configuration — no code required to add a new provider.

### Configure IdP Metadata and Credentials — ⭐⭐⭐⭐⭐ 5/5 `Native`
Full metadata URL import (auto-populate from OIDC discovery or SAML metadata URL) or manual field-by-field configuration. Set client ID, secret, scopes, attribute mappers, first-login flow, and token endpoint settings all from the UI.

### Enable / Disable IdP Without Deployment — ⭐⭐⭐⭐⭐ 5/5 `Native`
Toggle the "Enabled" switch on any identity provider in the Admin Console. The change takes effect immediately with no server restart, no code deployment, and no downtime. Critical for managing federation outages.

### Test IdP Connection from Admin Plane — ⭐⭐⭐ 3/5 `Config`
Keycloak validates metadata URLs on import and surfaces configuration errors in the UI. There is no dedicated "Test Connection" button. However, an admin can trigger a test authentication flow from the login page in a private browser to verify end-to-end IdP connectivity before enabling for all users.

---

## Decision Summary

### ✅ Use Keycloak if:
- You need a proven, open-source IdP with extensive enterprise features
- Your team has Java/SPI development capability for the gaps
- You want full control over your identity infrastructure without per-user licensing costs
- Service-to-service auth, token management, MFA, and RBAC are priorities
- You are comfortable running and operating Keycloak infrastructure (or using Keycloak-as-a-Service via Red Hat SSO / RHBK)

### ⚠️ Evaluate alternatives if:
- Soft-delete, approval workflows, and concurrent session limits are hard non-negotiables with no room for custom development
- You have no engineering capacity to build and maintain custom SPIs
- Built-in suspicious activity detection / adaptive auth is required without external SIEM integration
- You need turnkey SMS OTP and advanced email notifications without any custom code

### 🔧 Gaps requiring custom development:
| Gap | Effort |
|-----|--------|
| Soft-delete user account | Low — custom attribute + wrapper API |
| Approval workflow for provisioning | Medium — SPI + workflow integration |
| Inactivity-based account disable | Low — cron job + Admin REST API |
| IP whitelisting | Medium — custom authenticator SPI |
| Suspicious activity detection | High — SIEM integration or ML layer |
| Concurrent session limits | Medium — community SPI extension |
| Session expiry warning | Low — front-end only |
| New device / location alerts | High — fingerprinting + event listener |
| Password expiry warning email | Low — external cron + mailer |
| SMS OTP | Medium — gateway SPI integration |

---

*Evaluated against Keycloak 26.x (latest as of 2025). Scores reflect native capability; gaps are closeable with engineering effort.*
