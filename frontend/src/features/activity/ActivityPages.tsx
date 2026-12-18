import { BookQueueTable } from '../books/BookQueueTable'
import { useQuery } from '@tanstack/react-query'
import { History as HistoryIcon, ListOrdered } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { api } from '../../api/client'
import type { HistoryEventType, HistoryPage as HistoryResult, QueueItem } from '../../api/types'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { Page } from '../../components/Page'
import { Cell, Label, ProgressBar, Table } from '../../components/Table'
import { formatBytes, formatDateTime } from '../../utils/format'

export function QueuePage() {
  const queue = useQuery({
    queryKey: ['queue'],
    queryFn: () => api<QueueItem[]>('/queue'),
    refetchInterval: 2000,
  })

  return (
    <Page title="Queue">
      <h2>Books and audiobooks</h2>
      <BookQueueTable />
      <h2 style={{ marginTop: 32 }}>Podcasts</h2>
      {queue.error && <Alert kind="danger">{queue.error.message}</Alert>}
      {queue.data?.length === 0 && (
        <EmptyState icon={<ListOrdered size={28} />} title="No podcast downloads">
          <p>Monitored episodes that are waiting or downloading show here.</p>
        </EmptyState>
      )}
      {!!queue.data?.length && (
        <Table columns={['Podcast', 'Episode', 'Status', 'Size', 'Progress']}>
          {queue.data.map((q) => (
            <tr key={q.episodeId}>
              <Cell>
                <Link to={`/podcasts/${q.podcastId}`}>{q.podcastTitle}</Link>
              </Cell>
              <Cell>{q.episodeTitle}</Cell>
              <Cell>
                {q.status === 'downloading' ? (
                  <Label kind="primary">Downloading</Label>
                ) : q.error ? (
                  <span title={q.error}>
                    <Label kind="warning">Retrying</Label>
                  </span>
                ) : (
                  <Label>Queued</Label>
                )}
              </Cell>
              <Cell>{formatBytes(q.size)}</Cell>
              <Cell>
                {q.status === 'downloading' && <ProgressBar value={q.downloaded} max={q.size} />}
              </Cell>
            </tr>
          ))}
        </Table>
      )}
    </Page>
  )
}

const events: Record<
  HistoryEventType,
  [string, 'default' | 'primary' | 'success' | 'warning' | 'danger']
> = {
  added: ['Added', 'default'],
  downloadStarted: ['Download started', 'primary'],
  imported: ['Imported', 'success'],
  downloadFailed: ['Download failed', 'danger'],
  fileDeleted: ['File deleted', 'warning'],
  refreshFailed: ['Refresh failed', 'warning'],
}

export function HistoryPage() {
  const [page, setPage] = useState(1)
  const history = useQuery({
    queryKey: ['history', page],
    queryFn: () => api<HistoryResult>(`/history?page=${page}&pageSize=50`),
  })
  const pages = history.data ? Math.max(1, Math.ceil(history.data.totalRecords / 50)) : 1

  return (
    <Page title="History">
      {history.error && <Alert kind="danger">{history.error.message}</Alert>}
      {history.data?.totalRecords === 0 && (
        <EmptyState icon={<HistoryIcon size={28} />} title="No history yet">
          <p>Additions, downloads, imports and failures are recorded here.</p>
        </EmptyState>
      )}
      {!!history.data?.records.length && (
        <>
          <Table columns={['Event', 'Title', 'Details', 'Date']}>
            {history.data.records.map((h) => (
              <tr key={h.id}>
                <Cell>
                  <Label kind={events[h.eventType][1]}>{events[h.eventType][0]}</Label>
                </Cell>
                <Cell>
                  {(h.parentId ?? h.itemId) ? (
                    <Link to={`/podcasts/${h.parentId ?? h.itemId}`}>{h.title}</Link>
                  ) : (
                    h.title
                  )}
                </Cell>
                <Cell>{h.message}</Cell>
                <Cell>{formatDateTime(h.date)}</Cell>
              </tr>
            ))}
          </Table>
          <div style={{ display: 'flex', gap: 8, alignItems: 'center', marginTop: 16 }}>
            <Button disabled={page <= 1} onClick={() => setPage(page - 1)}>
              Previous
            </Button>
            <span>
              Page {page} of {pages}
            </span>
            <Button disabled={page >= pages} onClick={() => setPage(page + 1)}>
              Next
            </Button>
          </div>
        </>
      )}
    </Page>
  )
}
