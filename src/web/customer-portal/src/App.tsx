import { useEffect, useState } from 'react'
import { useAuth } from 'react-oidc-context'
import './App.css'

const apiUrl = import.meta.env.VITE_API_URL

function App() {
  const auth = useAuth()
  const [profile, setProfile] = useState<unknown>(null)
  const [orders, setOrders] = useState<unknown>(null)
  const [error, setError] = useState<string | null>(null)

  // Okta's "Initiate Login URI" points here. Per the OIDC third-party-initiated-login
  // pattern, Okta redirects the browser to this URL when a user clicks the app tile on
  // their Okta dashboard; landing here immediately kicks off a normal SP-initiated
  // Authorization Code + PKCE request back through Keycloak's Okta broker - the same
  // request the "Log in with Okta" button below triggers, just automated. See docs/OKTA-SETUP.md.
  useEffect(() => {
    if (window.location.pathname !== '/sso/okta') return
    if (auth.isLoading || auth.isAuthenticated) return
    auth.signinRedirect({ extraQueryParams: { kc_idp_hint: 'okta' } })
  }, [auth])

  useEffect(() => {
    if (!auth.isAuthenticated || !auth.user?.access_token) return

    const headers = { Authorization: `Bearer ${auth.user.access_token}` }

    fetch(`${apiUrl}/api/profile`, { headers })
      .then((r) => r.json())
      .then(setProfile)
      .catch((e) => setError(String(e)))

    fetch(`${apiUrl}/api/orders`, { headers })
      .then((r) => (r.ok ? r.json() : Promise.reject(new Error(`orders: ${r.status}`))))
      .then(setOrders)
      .catch((e) => setError(String(e)))
  }, [auth.isAuthenticated, auth.user])

  if (auth.isLoading) {
    return <p>Loading...</p>
  }

  if (auth.error) {
    return <p>Authentication error: {auth.error.message}</p>
  }

  if (!auth.isAuthenticated) {
    return (
      <section id="center">
        <h1>Customer Portal</h1>
        <p>Sign in to view your orders.</p>
        <button type="button" onClick={() => auth.signinRedirect()}>
          Log in with Keycloak
        </button>
        <button
          type="button"
          onClick={() =>
            auth.signinRedirect({ extraQueryParams: { kc_idp_hint: 'okta' } })
          }
        >
          Log in with Okta
        </button>
        <button
          type="button"
          onClick={() =>
            auth.signinRedirect({ extraQueryParams: { kc_idp_hint: 'okta-saml' } })
          }
        >
          Log in with Okta (SAML)
        </button>
      </section>
    )
  }

  return (
    <section id="center">
      <h1>Customer Portal</h1>
      <p>Welcome, {auth.user?.profile.preferred_username}</p>
      <button type="button" onClick={() => auth.signoutRedirect()}>
        Log out
      </button>

      <h2>Profile (from customer-api)</h2>
      <pre>{JSON.stringify(profile, null, 2)}</pre>

      <h2>Orders (manager/admin only)</h2>
      {error && <p style={{ color: 'red' }}>{error}</p>}
      <pre>{JSON.stringify(orders, null, 2)}</pre>
    </section>
  )
}

export default App
