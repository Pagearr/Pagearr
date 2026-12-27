import { useEffect, useState, type FormEvent } from 'react'
import { apiUrl, ApiError } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { TextInput } from '../../components/Form'
import { LogoMark } from '../../components/Logo'
import type { AuthStatus } from '../../api/types'
import { useAuthAction, useSkipSetup } from './useAuth'
import styles from './AuthPage.module.css'
import { t, ts } from '../../i18n'

/** Login, or first-run setup of the admin account when no user exists yet. */
export function AuthPage({ mode, status }: { mode: 'login' | 'setup'; status?: AuthStatus }) {
  const action = useAuthAction(mode === 'setup' ? '/auth/setup' : '/auth/login')
  const skip = useSkipSetup()
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const [localError, setLocalError] = useState<string | null>(null)

  useEffect(() => {
    document.title = mode === 'setup' ? t('Setup - Pagearr') : t('Sign in - Pagearr')
  }, [mode])

  const submit = (event: FormEvent) => {
    event.preventDefault()
    setLocalError(null)
    if (mode === 'setup' && password !== confirm) {
      setLocalError(t('The passwords do not match.'))
      return
    }
    action.mutate({ username, password })
  }

  const oidcError = new URLSearchParams(window.location.search).get('oidcError')
  const error = action.error instanceof ApiError ? action.error : null

  // Password-free install opened from outside the local network: there is nobody to sign in as.
  if (mode === 'login' && status?.localOnly) {
    return (
      <main className={styles.wrap}>
        <div className={styles.card}>
          <div className={styles.brand}>
            <LogoMark size={48} />
            <span>Pagearr</span>
          </div>
          <p className={styles.lead}>
            {t(
              'Pagearr runs without a password on the local network only. Open it by its local address and add a user under Settings > General to use it from here.',
            )}
          </p>
        </div>
      </main>
    )
  }

  // Basic: the browser asks for the password in its own popup.
  if (mode === 'login' && status?.method === 'basic') {
    return (
      <main className={styles.wrap}>
        <div className={styles.card}>
          <div className={styles.brand}>
            <LogoMark size={48} />
            <span>Pagearr</span>
          </div>
          <p className={styles.lead}>{t('Your browser will ask for the username and password.')}</p>
          <a className={styles.sso} href={apiUrl('/auth/basic')}>
            {t('Sign in')}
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
          <p className={styles.lead}>{t('Welcome. Create the account you will use to sign in.')}</p>
        ) : (
          <p className={styles.lead}>{t('Sign in to continue.')}</p>
        )}

        {mode === 'login' && oidcError && (
          <Alert kind="danger">
            {t('Single sign-on failed: {error}', { error: ts(oidcError) })}
          </Alert>
        )}
        {mode === 'login' && status?.oidcEnabled && (
          <>
            <a className={styles.sso} href={apiUrl('/auth/oidc/login')}>
              {status.oidcButtonLabel ?? t('Sign in with SSO')}
            </a>
            <p className={styles.or}>{t('or sign in with your password')}</p>
          </>
        )}

        {(localError || (error && Object.keys(error.fieldErrors).length === 0)) && (
          <Alert kind="danger">{localError ?? error?.message}</Alert>
        )}

        <label className={styles.field}>
          <span>{t('Username')}</span>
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
          <span>{t('Password')}</span>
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
            <span>{t('Confirm password')}</span>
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
          {mode === 'setup' ? t('Create account') : t('Sign in')}
        </Button>
        {mode === 'setup' && (
          <>
            <p className={styles.or}>{t('or')}</p>
            {skip.error && (
              <Alert kind="danger">
                {skip.error instanceof ApiError ? skip.error.message : t('Could not continue.')}
              </Alert>
            )}
            <Button busy={skip.isPending} className={styles.submit} onClick={() => skip.mutate()}>
              {t('Continue without a password')}
            </Button>
            <p className={styles.hint}>
              {t(
                'No login on your local network. Pagearr stays closed to other addresses (and reverse proxies) until you add a user under Settings > General.',
              )}
            </p>
          </>
        )}
      </form>
    </main>
  )
}
