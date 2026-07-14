import { useEffect, useState } from 'react'
import { useAuth } from 'react-oidc-context'
import './App.css'

const apiUrl = import.meta.env.VITE_API_URL

function App() {
  const auth = useAuth()
  const [users, setUsers] = useState<unknown>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!auth.isAuthenticated || !auth.user?.access_token) return

    fetch(`${apiUrl}/api/admin/users`, {
      headers: { Authorization: `Bearer ${auth.user.access_token}` },
    })
      .then((r) => (r.ok ? r.json() : Promise.reject(new Error(`users: ${r.status}`))))
      .then(setUsers)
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
        <h1>Admin Portal</h1>
        <p>Sign in as an admin. First login enrolls TOTP MFA.</p>
        <button type="button" onClick={() => auth.signinRedirect()}>
          Log in with Keycloak
        </button>
      </section>
    )
  }

  return (
    <section id="center">
      <h1>Admin Portal</h1>
      <p>Welcome, {auth.user?.profile.preferred_username}</p>
      <button type="button" onClick={() => auth.signoutRedirect()}>
        Log out
      </button>

      <h2>Users (admin-api, admin role required)</h2>
      {error && <p style={{ color: 'red' }}>{error}</p>}
      <pre>{JSON.stringify(users, null, 2)}</pre>
    </section>
  )
}

export default App
