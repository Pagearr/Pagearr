import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { api } from '../../api/client'
import type { HealthCheck, RootFolder, SystemStatus, WatchFolder } from '../../api/types'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { DescriptionList } from '../../components/Form'
import { Page, Section } from '../../components/Page'
import { Cell, Label, ProgressBar, Table } from '../../components/Table'
import { copyText } from '../../utils/clipboard'
import { formatBytes, formatDateTime } from '../../utils/format'
import { mediaNames } from '../books/bookUtils'
import { formatUptime } from './uptime'
import { t, ts } from '../../i18n'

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
    <Page title={t('Status')}>
      <Section plain legend={t('Health')}>
        {health.data?.length === 0 && (
          <Alert kind="success">{t('No issues with your configuration.')}</Alert>
        )}
        {health.data?.map((h, i) => (
          <Alert
            key={i}
            kind={h.type === 'error' ? 'danger' : h.type === 'warning' ? 'warning' : 'info'}
          >
            {ts(h.message)}
            {h.hint && <div>{ts(h.hint)}</div>}
          </Alert>
        ))}
      </Section>
      <Section legend={t('Disk Space')}>
        {!!roots.data?.length && (
          <Table columns={[t('Location'), t('Type'), t('Free Space'), t('Total Space'), '']}>
            {roots.data.map((r) => (
              <tr key={r.id}>
                <Cell>
                  <code>{r.path}</code>
                </Cell>
                <Cell>{t('Root folder ({type})', { type: mediaNames[r.mediaType] })}</Cell>
                <Cell>
                  {r.accessible ? (
                    formatBytes(r.freeSpace)
                  ) : (
                    <Label kind="danger">{t('Missing')}</Label>
                  )}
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
                <Cell>{t('Watched folder ({type})', { type: mediaNames[w.mediaType] })}</Cell>
                <Cell>{w.accessible ? '-' : <Label kind="danger">{t('Missing')}</Label>}</Cell>
                <Cell>-</Cell>
                <Cell />
              </tr>
            ))}
          </Table>
        )}
        {roots.data?.length === 0 && <Alert kind="info">{t('No root folders yet.')}</Alert>}
      </Section>
      <Section legend={t('Download Clients')}>
        {clients.data?.length === 0 && <Alert kind="info">{t('No download clients yet.')}</Alert>}
        {!!clients.data?.length && (
          <Table columns={[t('Name'), t('Type'), t('Status'), t('Last Error')]}>
            {clients.data.map((c) => {
              const down = !!c.disabledUntil && new Date(c.disabledUntil) > now
              return (
                <tr key={c.id}>
                  <Cell>{c.name}</Cell>
                  <Cell>{c.implementationName}</Cell>
                  <Cell>
                    {!c.enabled ? (
                      <Label>{t('Disabled')}</Label>
                    ) : down ? (
                      <Label kind="danger">
                        {t('Unavailable until {time}', { time: formatDateTime(c.disabledUntil) })}
                      </Label>
                    ) : (
                      <Label kind="success">OK</Label>
                    )}
                  </Cell>
                  <Cell>{down && c.lastError ? ts(c.lastError) : '-'}</Cell>
                </tr>
              )
            })}
          </Table>
        )}
      </Section>
      <Section legend={t('About')}>
        {status.error && (
          <Alert kind="danger">
            {t('Could not load status: {error}', { error: status.error.message })}
          </Alert>
        )}
        {s && (
          <DescriptionList
            items={[
              [t('Version'), s.version],
              ['.NET', s.runtimeVersion],
              [t('Operating system'), `${s.osDescription} (${s.architecture})`],
              ['Docker', s.isDocker ? t('Yes') : t('No')],
              [t('Config folder'), <code key="c">{s.configFolder}</code>],
              [
                t('Database'),
                `${s.databaseType} ${s.databaseVersion} (${t('migration {number}', { number: s.migrationVersion })})`,
              ],
              [
                t('Started'),
                t('{time} (up {uptime})', {
                  time: formatDateTime(s.startTime),
                  uptime: formatUptime(new Date(s.startTime), now),
                }),
              ],
            ]}
          />
        )}
      </Section>
      <Section legend={t('Share Pagearr')}>
        <p>
          {t(
            'Pagearr is free and has no ads or tracking, so new users come from people who tell others. Know someone who listens to audiobooks or misses Readarr?',
          )}
        </p>
        <ShareButton />{' '}
        <a
          href="https://github.com/Pagearr/Pagearr"
          target="_blank"
          rel="noreferrer"
          style={{ marginLeft: 12 }}
        >
          {t('Star it on GitHub')}
        </a>
      </Section>
      <Section legend={t('More info')}>
        <DescriptionList
          items={[
            [
              t('Source'),
              <a key="s" href="https://github.com/Pagearr/Pagearr" target="_blank" rel="noreferrer">
                {'github.com/Pagearr/Pagearr'}
              </a>,
            ],
            [
              t('Support'),
              <a key="b" href="https://buymeacoffee.com/revdal" target="_blank" rel="noreferrer">
                {t('Buy me a coffee')}
              </a>,
            ],
          ]}
        />
      </Section>
    </Page>
  )
}

function ShareButton() {
  const [copied, setCopied] = useState(false)
  const text = `${t('Pagearr finds, downloads and organizes ebooks, audiobooks and podcasts, like Sonarr does for TV.')} https://github.com/Pagearr/Pagearr`
  return (
    <Button onClick={() => void copyText(text).then(setCopied)}>
      {copied ? t('Copied') : t('Copy Text and Link')}
    </Button>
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
