import { useQuery } from '@tanstack/react-query'
import { RefreshCw } from 'lucide-react'
import { useState } from 'react'
import { api } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Page, Section, ToolbarButton } from '../../components/Page'
import { Cell, Label, Table } from '../../components/Table'
import { formatDate } from '../../utils/format'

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
      title="Updates"
      toolbar={
        <ToolbarButton
          icon={<RefreshCw size={20} />}
          label="Check for Updates"
          onClick={() => (force ? void status.refetch() : setForce(true))}
        />
      }
    >
      {status.error && <Alert kind="danger">{status.error.message}</Alert>}
      {s?.error && <Alert kind="warning">{s.error}</Alert>}
      {s && !s.error && (
        <Alert kind={s.updateAvailable ? 'info' : 'success'}>
          {s.updateAvailable
            ? `Version ${s.latestVersion} is available. You run ${s.currentVersion}.`
            : `You run the latest version (${s.currentVersion}).`}
        </Alert>
      )}
      <Section legend="How to update">
        <p>
          Pagearr does not update itself. Pull the new image and recreate the container, for example{' '}
          <code>docker compose pull &amp;&amp; docker compose up -d</code>. On Unraid, use{' '}
          <em>Check for Updates</em> on the Docker tab. Settings and the database in{' '}
          <code>/config</code> are kept and migrated on start.
        </p>
      </Section>
      {!!s?.releases.length && (
        <Section legend="Published versions">
          <Table columns={['Version', 'Published', '']}>
            {s.releases.map((r) => (
              <tr key={r.version}>
                <Cell>{r.version}</Cell>
                <Cell>{formatDate(r.published)}</Cell>
                <Cell>
                  {r.version === s.currentVersion && <Label kind="success">Installed</Label>}{' '}
                  {r.preRelease && <Label kind="warning">Beta</Label>}
                </Cell>
              </tr>
            ))}
          </Table>
        </Section>
      )}
    </Page>
  )
}
