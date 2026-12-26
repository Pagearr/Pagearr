import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '../../api/client'
import type { HealthCheck, RootFolder, SystemStatus, WatchFolder } from '../../api/types'
import { Alert } from '../../components/Alert'
import { DescriptionList } from '../../components/Form'
import { Page, Section } from '../../components/Page'
import { Cell, Label, ProgressBar, Table } from '../../components/Table'
import { formatBytes, formatDateTime } from '../../utils/format'
import { formatUptime } from './uptime'

export function StatusPage() {
  const status = useQuery({
    queryKey: ['system', 'status'],
    queryFn: () => api<SystemStatus>('/system/status'),
  })
  const s = status.data
  const [now] = useState(() => new Date())
  const health = useQuery({ queryKey: ['health'], queryFn: () => api<HealthCheck[]>('/health') })
  const roots = useQuery({
    queryKey: ['rootfolders'],
    queryFn: () => api<RootFolder[]>('/rootfolder'),
  })
  const watched = useQuery({
    queryKey: ['watchfolders'],
    queryFn: () => api<WatchFolder[]>('/watchfolder'),
  })
  const clients = useQuery({
    queryKey: ['provider', 'downloadclient'],
    queryFn: () => api<ClientStatus[]>('/downloadclient'),
  })

  return (
    <Page title="Status">
      <Section plain legend="Health">
        {health.data?.length === 0 && (
          <Alert kind="success">No issues with your configuration.</Alert>
        )}
        {health.data?.map((h, i) => (
          <Alert
            key={i}
            kind={h.type === 'error' ? 'danger' : h.type === 'warning' ? 'warning' : 'info'}
          >
            {h.message}
            {h.hint && <div>{h.hint}</div>}
          </Alert>
        ))}
      </Section>
      <Section legend="Disk Space">
        {!!roots.data?.length && (
          <Table columns={['Location', 'Type', 'Free Space', 'Total Space', '']}>
            {roots.data.map((r) => (
              <tr key={r.id}>
                <Cell>
                  <code>{r.path}</code>
                </Cell>
                <Cell>Root folder ({r.mediaType})</Cell>
                <Cell>
                  {r.accessible ? formatBytes(r.freeSpace) : <Label kind="danger">Missing</Label>}
                </Cell>
                <Cell>{formatBytes(r.totalSpace)}</Cell>
                <Cell>
                  {r.totalSpace ? (
                    <ProgressBar value={r.totalSpace - (r.freeSpace ?? 0)} max={r.totalSpace} />
                  ) : null}
                </Cell>
              </tr>
            ))}
            {watched.data?.map((w) => (
              <tr key={`w${w.id}`}>
                <Cell>
                  <code>{w.path}</code>
                </Cell>
                <Cell>Watched folder ({w.mediaType})</Cell>
                <Cell>{w.accessible ? '-' : <Label kind="danger">Missing</Label>}</Cell>
                <Cell>-</Cell>
                <Cell />
              </tr>
            ))}
          </Table>
        )}
        {roots.data?.length === 0 && <Alert kind="info">No root folders yet.</Alert>}
      </Section>
      <Section legend="Download Clients">
        {clients.data?.length === 0 && <Alert kind="info">No download clients yet.</Alert>}
        {!!clients.data?.length && (
          <Table columns={['Name', 'Type', 'Status', 'Last Error']}>
            {clients.data.map((c) => {
              const down = !!c.disabledUntil && new Date(c.disabledUntil) > now
              return (
                <tr key={c.id}>
                  <Cell>{c.name}</Cell>
                  <Cell>{c.implementationName}</Cell>
                  <Cell>
                    {!c.enabled ? (
                      <Label>Disabled</Label>
                    ) : down ? (
                      <Label kind="danger">
                        Unavailable until {formatDateTime(c.disabledUntil)}
                      </Label>
                    ) : (
                      <Label kind="success">OK</Label>
                    )}
                  </Cell>
                  <Cell>{down ? c.lastError : '-'}</Cell>
                </tr>
              )
            })}
          </Table>
        )}
      </Section>
      <Section legend="About">
        {status.error && <Alert kind="danger">Could not load status: {status.error.message}</Alert>}
        {s && (
          <DescriptionList
            items={[
              ['Version', s.version],
              ['.NET', s.runtimeVersion],
              ['Operating system', `${s.osDescription} (${s.architecture})`],
              ['Docker', s.isDocker ? 'Yes' : 'No'],
              ['Config folder', <code key="c">{s.configFolder}</code>],
              [
                'Database',
                `${s.databaseType} ${s.databaseVersion} (migration ${s.migrationVersion})`,
              ],
              [
                'Started',
                `${new Date(s.startTime).toLocaleString()} (up ${formatUptime(new Date(s.startTime), now)})`,
              ],
            ]}
          />
        )}
      </Section>
      <Section legend="More info">
        <DescriptionList
          items={[
            [
              'Source',
              <a key="s" href="https://github.com/Pagearr/Pagearr" target="_blank" rel="noreferrer">
                github.com/Pagearr/Pagearr
              </a>,
            ],
            [
              'Support',
              <a key="b" href="https://buymeacoffee.com/revdal" target="_blank" rel="noreferrer">
                Buy me a coffee
              </a>,
            ],
          ]}
        />
      </Section>
    </Page>
  )
}

type ClientStatus = {
  id: number
  name: string
  implementationName: string
  enabled: boolean
  lastError: string | null
  disabledUntil: string | null
}
