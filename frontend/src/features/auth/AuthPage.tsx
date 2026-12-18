import { useEffect, useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { TextInput } from '../../components/Form'
import { LogoMark } from '../../components/Logo'
import { useAuthAction } from './useAuth'
import styles from './AuthPage.module.css'

/** Login, or first-run setup of the admin account when no user exists yet. */
export function AuthPage({ mode }: { mode: 'login' | 'setup' }) {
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

  const error = action.error instanceof ApiError ? action.error : null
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
