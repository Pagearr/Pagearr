import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Copy, RefreshCw } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { api, post } from '../../api/client'
import type { HostConfig } from '../../api/types'
import { Alert } from '../../components/Alert'
import { confirmAction } from '../../components/confirmAction'
import { Button } from '../../components/Button'
import { FormGroup, TextInput } from '../../components/Form'
import { Page, Section } from '../../components/Page'
import { AuthSettingsSection } from './AuthSettings'
import { BackupOptionsSection } from './OptionsSections'
import styles from './Settings.module.css'
import { copyText } from '../../utils/clipboard'
import { settingsSections } from './settingsSections'
import { t } from '../../i18n'

export function SettingsIndexPage() {
  return (
    <Page title={t('Settings')}>
      <div className={styles.index}>
        {settingsSections.map((s) => (
          <Link key={s.to} to={s.to} className={styles.indexItem}>
            <span className={styles.indexTitle}>
              {s.title}
              {!s.ready && <span className={styles.badge}>{t('Coming later')}</span>}
            </span>
            <span className={styles.indexText}>{s.text}</span>
          </Link>
        ))}
      </div>
    </Page>
  )
}

export function GeneralSettingsPage() {
  const client = useQueryClient()
  const host = useQuery({
    queryKey: ['config', 'host'],
    queryFn: () => api<HostConfig>('/config/host'),
  })
  const reset = useMutation({
    mutationFn: () => post<HostConfig>('/config/host/apikey/reset'),
    onSuccess: (data) => client.setQueryData(['config', 'host'], data),
  })
  const [copied, setCopied] = useState(false)

  const copy = async () => {
    if (!host.data) return
    if (!(await copyText(host.data.apiKey))) return
    setCopied(true)
    setTimeout(() => setCopied(false), 1500)
  }

  const confirmReset = async () => {
    const ok = await confirmAction({
      title: t('Reset API Key'),
      message: t(
        'Generate a new API key? Apps and scripts using the old key will stop working until you update them.',
      ),
      confirmLabel: t('Reset'),
      danger: true,
    })
    if (ok) reset.mutate()
  }

  return (
    <Page title={t('General')}>
      <Section legend={t('Security')}>
        {host.error && (
          <Alert kind="danger">
            {t('Could not load settings: {error}', { error: host.error.message })}
          </Alert>
        )}
        <FormGroup
          label={t('API Key')}
          help={t(
            'Used by indexer managers, dashboards and scripts. Arr-compatible programs use this server with /arr at the end of the address.',
          )}
          error={reset.error?.message}
        >
          {(id) => (
            <div className={styles.inline}>
              <TextInput
                id={id}
                readOnly
                className="mono"
                value={host.data?.apiKey ?? ''}
                placeholder={t('Loading…')}
              />
              <Button
                icon={<Copy size={16} />}
                onClick={copy}
                disabled={!host.data}
                title={t('Copy API key')}
              >
                {copied ? t('Copied') : t('Copy')}
              </Button>
              <Button
                variant="danger"
                icon={<RefreshCw size={16} />}
                onClick={confirmReset}
                busy={reset.isPending}
                title={t('Generate a new API key')}
              >
                {t('Reset')}
              </Button>
            </div>
          )}
        </FormGroup>
        <AuthSettingsSection />
      </Section>
      <BackupOptionsSection />
    </Page>
  )
}
