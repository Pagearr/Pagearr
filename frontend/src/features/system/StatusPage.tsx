import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '../../api/client'
import type { HealthCheck, SystemStatus } from '../../api/types'
import { Alert } from '../../components/Alert'
import { DescriptionList } from '../../components/Form'
import { Page, Section } from '../../components/Page'
import { formatUptime } from './uptime'

export function StatusPage() {
  const status = useQuery({
    queryKey: ['system', 'status'],
    queryFn: () => api<SystemStatus>('/system/status'),
  })
  const s = status.data
  const [now] = useState(() => new Date())
  const health = useQuery({ queryKey: ['health'], queryFn: () => api<HealthCheck[]>('/health') })

  return (
    <Page title="Status">
      <Section legend="Health">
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
