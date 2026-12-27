import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, ApiError, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { FormGroup, SelectInput, TextInput } from '../../components/Form'
import { authKey, useAuthAction, useAuthStatus } from '../auth/useAuth'
import { t } from '../../i18n'

type AuthSettings = {
  method: 'forms' | 'basic' | 'oidc' | 'external'
  required: 'enabled' | 'disabledForLocalAddresses'
  applicationUrl: string | null
  oidcAuthority: string | null
  oidcClientId: string | null
  oidcClientSecret: string | null
  oidcScopes: string | null
  oidcButtonLabel: string | null
}

/** Settings > General > Security: Sonarr's authentication method and requirement, plus OIDC. */
export function AuthSettingsSection() {
  const settings = useQuery({
    queryKey: ['config', 'auth'],
    queryFn: () => api<AuthSettings>('/config/auth'),
  })
  const status = useAuthStatus()
  return (
    <>
      {status.data?.hasUsers === false && <CreateUserForm />}
      {settings.data ? (
        <AuthForm initial={settings.data} />
      ) : settings.error ? (
        <Alert kind="danger">{settings.error.message}</Alert>
      ) : null}
    </>
  )
}

/** Shown after a password-free first run: the user that makes Pagearr usable from outside the local network. */
function CreateUserForm() {
  const action = useAuthAction('/auth/setup')
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [confirm, setConfirm] = useState('')
  const mismatch = confirm.length > 0 && password !== confirm
  const error = action.error instanceof ApiError ? action.error : null

  return (
    <>
      <Alert kind="warning">
        {t(
          'No user exists. Pagearr works without a password on your local network only. Add a user to sign in from other addresses or through a reverse proxy.',
        )}
      </Alert>
      {error && Object.keys(error.fieldErrors).length === 0 && (
        <Alert kind="danger">{error.message}</Alert>
      )}
      <FormGroup label={t('Username')} error={error?.fieldErrors.username?.[0]}>
        {(id) => (
          <TextInput
            id={id}
            autoComplete="username"
            value={username}
            onChange={(e) => setUsername(e.target.value)}
          />
        )}
      </FormGroup>
      <FormGroup label={t('Password')} error={error?.fieldErrors.password?.[0]}>
        {(id) => (
          <TextInput
            id={id}
            type="password"
            autoComplete="new-password"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
          />
        )}
      </FormGroup>
      <FormGroup
        label={t('Confirm Password')}
        error={mismatch ? t('The passwords do not match.') : undefined}
      >
        {(id) => (
          <TextInput
            id={id}
            type="password"
            autoComplete="new-password"
            value={confirm}
            onChange={(e) => setConfirm(e.target.value)}
          />
        )}
      </FormGroup>
      <Button
        variant="primary"
        busy={action.isPending}
        disabled={!username || !password || password !== confirm}
        onClick={() => action.mutate({ username, password })}
      >
        {t('Create User')}
      </Button>
    </>
  )
}

function AuthForm({ initial }: { initial: AuthSettings }) {
  const client = useQueryClient()
  const [form, setForm] = useState(initial)
  const [saved, setSaved] = useState(false)
  const save = useMutation({
    mutationFn: () => put<AuthSettings>('/config/auth', form),
    onSuccess: (data) => {
      client.setQueryData(['config', 'auth'], data)
      client.invalidateQueries({ queryKey: authKey })
      setForm(data)
      setSaved(true)
    },
  })
  const set = <K extends keyof AuthSettings>(key: K, value: AuthSettings[K]) => {
    setSaved(false)
    setForm({ ...form, [key]: value })
  }
  const error = (field: string) =>
    save.error instanceof ApiError ? save.error.fieldErrors[field]?.[0] : undefined
  const origin = (form.applicationUrl || window.location.origin).replace(/\/$/, '')

  return (
    <>
      <FormGroup
        label={t('Authentication Method')}
        help={t(
          "Forms shows a login page. Basic uses the browser's login popup. OIDC signs in through your identity provider (Authentik, Keycloak, Authelia …). External leaves login to your reverse proxy.",
        )}
      >
        {(id) => (
          <SelectInput
            id={id}
            value={form.method}
            onChange={(e) => set('method', e.target.value as AuthSettings['method'])}
          >
            <option value="forms">{t('Forms (Login Page)')}</option>
            <option value="basic">{t('Basic (Browser Popup)')}</option>
            <option value="oidc">{t('OIDC (Single Sign-On)')}</option>
            <option value="external">{t('External (Reverse Proxy)')}</option>
          </SelectInput>
        )}
      </FormGroup>
      {form.method === 'external' && (
        <Alert kind="warning">
          {t(
            'Pagearr will not ask for a login. Only use this when a reverse proxy (for example Authentik forward auth) protects every route, and Pagearr is not reachable any other way.',
          )}
        </Alert>
      )}
      <FormGroup
        label={t('Authentication Required')}
        help={t(
          'Change which requests authentication is required for. Do not change unless you understand the risks. Requests through a reverse proxy always count as remote.',
        )}
      >
        {(id) => (
          <SelectInput
            id={id}
            value={form.required}
            onChange={(e) => set('required', e.target.value as AuthSettings['required'])}
          >
            <option value="enabled">{t('Enabled')}</option>
            <option value="disabledForLocalAddresses">{t('Disabled for Local Addresses')}</option>
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup
        label={t('Application URL')}
        help={t(
          "This instance's external URL, e.g. https://pagearr.example.com. Needed for OIDC behind a reverse proxy.",
        )}
        error={error('applicationUrl')}
      >
        {(id) => (
          <TextInput
            id={id}
            value={form.applicationUrl ?? ''}
            placeholder={window.location.origin}
            onChange={(e) => set('applicationUrl', e.target.value)}
          />
        )}
      </FormGroup>
      {form.method === 'oidc' && (
        <>
          <FormGroup
            label={t('Issuer URL')}
            help={t(
              "The provider's issuer, e.g. https://auth.example.com/application/o/pagearr/ for Authentik.",
            )}
            error={error('oidcAuthority')}
          >
            {(id) => (
              <TextInput
                id={id}
                value={form.oidcAuthority ?? ''}
                onChange={(e) => set('oidcAuthority', e.target.value)}
              />
            )}
          </FormGroup>
          <FormGroup label={t('Client ID')} error={error('oidcClientId')}>
            {(id) => (
              <TextInput
                id={id}
                value={form.oidcClientId ?? ''}
                onChange={(e) => set('oidcClientId', e.target.value)}
              />
            )}
          </FormGroup>
          <FormGroup label={t('Client Secret')} error={error('oidcClientSecret')}>
            {(id) => (
              <TextInput
                id={id}
                type="password"
                autoComplete="new-password"
                value={form.oidcClientSecret ?? ''}
                onChange={(e) => set('oidcClientSecret', e.target.value)}
              />
            )}
          </FormGroup>
          <FormGroup
            label={t('Scopes')}
            help={t('Space-separated. Default: openid profile email.')}
          >
            {(id) => (
              <TextInput
                id={id}
                value={form.oidcScopes ?? ''}
                onChange={(e) => set('oidcScopes', e.target.value)}
              />
            )}
          </FormGroup>
          <FormGroup label={t('Button Label')} help={t('Text on the login page button.')}>
            {(id) => (
              <TextInput
                id={id}
                value={form.oidcButtonLabel ?? ''}
                placeholder={t('Sign in with SSO')}
                onChange={(e) => set('oidcButtonLabel', e.target.value)}
              />
            )}
          </FormGroup>
          <FormGroup
            label={t('Redirect URI')}
            help={t(
              'Add this as the redirect URI in your identity provider. Password login stays available as a fallback.',
            )}
          >
            {(id) => (
              <TextInput id={id} readOnly className="mono" value={`${origin}/signin-oidc`} />
            )}
          </FormGroup>
        </>
      )}
      {save.error &&
        !(save.error instanceof ApiError && Object.keys(save.error.fieldErrors).length) && (
          <Alert kind="danger">{save.error.message}</Alert>
        )}
      {saved && <Alert kind="success">{t('Saved. The new settings apply right away.')}</Alert>}
      <Button variant="primary" busy={save.isPending} onClick={() => save.mutate()}>
        {t('Save')}
      </Button>
    </>
  )
}
