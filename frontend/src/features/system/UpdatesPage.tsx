import { useQuery } from '@tanstack/react-query'
import { RefreshCw } from 'lucide-react'
import { useState } from 'react'
import { api } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Page, Section, ToolbarButton } from '../../components/Page'
import { Cell, Label, Table } from '../../components/Table'
import { formatDate } from '../../utils/format'
import { t, ts, tx } from '../../i18n'

type UpdateStatus = {
  currentVersion: string
  latestVersion: string | null
  updateAvailable: boolean
  releases: { version: string; published: string | null; preRelease: boolean }[]
  error: string | null
  checked: string
}

/** Pagearr runs as a container: it shows newer images; updating means pulling the new image. */
export function UpdatesPage() {
  const [force, setForce] = useState(false)
  const status = useQuery({
    queryKey: ['system', 'update', force],
    queryFn: () => api<UpdateStatus>(`/system/update${force ? '?force=true' : ''}`),
  })
  const s = status.data

  return (
    <Page
      title={t('Updates')}
      toolbar={
        <ToolbarButton
          icon={<RefreshCw size={20} />}
          label="Check for Updates"
          onClick={() => (force ? void status.refetch() : setForce(true))}
        />
      }
    >
      {status.error && <Alert kind="danger">{status.error.message}</Alert>}
      {s?.error && <Alert kind="warning">{ts(s.error)}</Alert>}
      {s && !s.error && (
        <Alert kind={s.updateAvailable ? 'info' : 'success'}>
          {s.updateAvailable
            ? t('Version {latest} is available. You run {current}.', {
                latest: s.latestVersion ?? '',
                current: s.currentVersion,
              })
            : t('You run the latest version ({current}).', { current: s.currentVersion })}
        </Alert>
      )}
      <Section legend={t('How to update')}>
        <p>
          {tx(
            'Pagearr does not update itself. Pull the new image and recreate the container, for example {command}. On Unraid, use {button} on the Docker tab. Settings and the database in {folder} are kept and migrated on start.',
            {
              command: <code>{'docker compose pull && docker compose up -d'}</code>,
              button: <em>Check for Updates</em>,
              folder: <code>/config</code>,
            },
          )}
        </p>
      </Section>
      {!!s?.releases.length && (
        <Section legend={t('Published versions')}>
          <Table columns={[t('Version'), t('Published'), '']}>
            {s.releases.map((r) => (
              <tr key={r.version}>
                <Cell>{r.version}</Cell>
                <Cell>{formatDate(r.published)}</Cell>
                <Cell>
                  {r.version === s.currentVersion && <Label kind="success">{t('Installed')}</Label>}{' '}
                  {r.preRelease && <Label kind="warning">{t('Beta')}</Label>}
                </Cell>
              </tr>
            ))}
          </Table>
        </Section>
      )}
    </Page>
  )
}
