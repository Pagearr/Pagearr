import { useEffect, useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { TextInput } from '../../components/Form'
import { LogoMark } from '../../components/Logo'
import type { AuthStatus } from '../../api/types'
import { useAuthAction } from './useAuth'
import styles from './AuthPage.module.css'

/** Login, or first-run setup of the admin account when no user exists yet. */
export function AuthPage({ mode, status }: { mode: 'login' | 'setup'; status?: AuthStatus }) {
  const action = useAuthAction(mode === 'setup' ? '/auth/setup' : '/auth/login')
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [localError, setLocalError] = useState<string | null>(null)

  useEffect(() => {
    document.title = mode === 'setup' ? 'Setup - Pagearr' : 'Sign in - Pagearr'
  }, [mode])

  const submit = (event: FormEvent) => {
    event.preventDefault()
    setLocalError(null)
    if (mode === 'setup' && password !== confirm) {
      setLocalError('The passwords do not match.')
      return
    }
    action.mutate({ username, password })
  }

  const oidcError = new URLSearchParams(window.location.search).get('oidcError')
  const error = action.error instanceof ApiError ? action.error : null

  // Basic: the browser asks for the password in its own popup.
  if (mode === 'login' && status?.method === 'basic') {
    return (
      <main className={styles.wrap}>
        <div className={styles.card}>
          <div className={styles.brand}>
            <LogoMark size={48} />
            <span>Pagearr</span>
          </div>
          <p className={styles.lead}>Your browser will ask for the username and password.</p>
          <a className={styles.sso} href="/api/v1/auth/basic">
            Sign in
          </a>
        </div>
      </main>
    )
  }
  const fieldError = (name: string) => error?.fieldErrors[name]?.[0]

  return (
    <main className={styles.wrap}>
      <form className={styles.card} onSubmit={submit} noValidate>
        <div className={styles.brand}>
          <LogoMark size={48} />
          <span>Pagearr</span>
        </div>
        {mode === 'setup' ? (
          <p className={styles.lead}>Welcome. Create the account you will use to sign in.</p>
        ) : (
          <p className={styles.lead}>Sign in to continue.</p>
        )}

        {mode === 'login' && oidcError && (
          <Alert kind="danger">Single sign-on failed: {oidcError}</Alert>
        )}
        {mode === 'login' && status?.oidcEnabled && (
          <>
            <a className={styles.sso} href="/api/v1/auth/oidc/login">
              {status.oidcButtonLabel ?? 'Sign in with SSO'}
            </a>
            <p className={styles.or}>or sign in with your password</p>
          </>
        )}

        {(localError || (error && Object.keys(error.fieldErrors).length === 0)) && (
          <Alert kind="danger">{localError ?? error?.message}</Alert>
        )}

        <label className={styles.field}>
          <span>Username</span>
          <TextInput
            autoComplete="username"
            value={username}
            onChange={(e) => setUsername(e.target.value)}
            required
            autoFocus
          />
          {fieldError('username') && (
            <small className={styles.error}>{fieldError('username')}</small>
          )}
        </label>
        <label className={styles.field}>
          <span>Password</span>
          <TextInput
            type="password"
            autoComplete={mode === 'setup' ? 'new-password' : 'current-password'}
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            required
          />
          {fieldError('password') && (
            <small className={styles.error}>{fieldError('password')}</small>
          )}
        </label>
        {mode === 'setup' && (
          <label className={styles.field}>
            <span>Confirm password</span>
            <TextInput
              type="password"
              autoComplete="new-password"
              value={confirm}
              onChange={(e) => setConfirm(e.target.value)}
              required
            />
          </label>
        )}

        <Button type="submit" variant="primary" busy={action.isPending} className={styles.submit}>
          {mode === 'setup' ? 'Create account' : 'Sign in'}
        </Button>
      </form>
    </main>
  )
}
