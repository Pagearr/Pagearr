import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  X,
  BookOpen,
  EyeOff,
  FolderInput,
  Headphones,
  History as HistoryIcon,
  ListOrdered,
  Podcast,
  RefreshCw,
} from 'lucide-react'
import { Fragment, useState } from 'react'
import { Link } from 'react-router'
import { api, del } from '../../api/client'
import type {
  HistoryEventType,
  HistoryItem,
  HistoryPage as HistoryResult,
  QueueItem,
  WatchedItem,
} from '../../api/types'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { SelectInput, TextInput } from '../../components/Form'
import { Page, Section, ToolbarButton } from '../../components/Page'
import { Cell, IconButton, Label, ProgressBar, Table } from '../../components/Table'
import { BookQueueActions, QueueStatus } from '../books/BookQueueTable'
import { mediaLabels, mediaNames } from '../books/bookUtils'
import { useBookQueue } from '../books/useBooks'
import { formatBytes, formatDateTime, formatSpeed, formatTimeLeft } from '../../utils/format'
import { ManualImportModal } from './ManualImportModal'
import styles from './Activity.module.css'
import { t, ts } from '../../i18n'

const mediaIcons = { book: BookOpen, audiobook: Headphones, podcast: Podcast }

function MediaIcon({ type }: { type: keyof typeof mediaIcons }) {
  const Icon = mediaIcons[type]
  return <Icon size={16} aria-label={mediaNames[type]} />
}

type DelayedRelease = {
  id: number
  title: string
  added: string
  indexer: string
  protocol: string
}

/** Books, audiobooks and podcast episodes in one live table, like Sonarr's Activity > Queue. */
export function QueuePage() {
  const books = useBookQueue(2000)
  const podcasts = useQuery({
    queryKey: ['queue'],
    queryFn: () => api<QueueItem[]>('/queue'),
    refetchInterval: 2000,
  })
  const pending = usePendingImports()
  const delayed = useQuery({
    queryKey: ['queue', 'pending'],
    queryFn: () => api<DelayedRelease[]>('/queue/pending'),
    refetchInterval: 30_000,
  })
  const cancelDelayed = useMutation({
    mutationFn: (id: number) => del(`/queue/pending/${id}`),
    onSettled: () => delayed.refetch(),
  })
  const empty = !delayed.data?.length && books.data?.length === 0 && podcasts.data?.length === 0

  return (
    <Page
      title={t('Queue')}
      toolbar={
        <ToolbarButton
          icon={<RefreshCw size={20} />}
          label={t('Refresh')}
          onClick={() => {
            void books.refetch()
            void podcasts.refetch()
            void pending.refetch()
          }}
        />
      }
    >
      {(books.error ?? podcasts.error) && (
        <Alert kind="danger">{(books.error ?? podcasts.error)!.message}</Alert>
      )}
      {!!delayed.data?.length && (
        <Section plain legend={t('Waiting for the Delay Profile')}>
          {cancelDelayed.error && <Alert kind="danger">{cancelDelayed.error.message}</Alert>}
          <Table columns={[t('Release'), t('Indexer'), t('Protocol'), t('Found'), '']}>
            {delayed.data.map((d) => (
              <tr key={d.id}>
                <Cell>{d.title}</Cell>
                <Cell>{d.indexer}</Cell>
                <Cell>{d.protocol}</Cell>
                <Cell>{formatDateTime(d.added)}</Cell>
                <Cell>
                  <IconButton title={t('Remove')} onClick={() => cancelDelayed.mutate(d.id)}>
                    <X size={16} />
                  </IconButton>
                </Cell>
              </tr>
            ))}
          </Table>
        </Section>
      )}
      {empty && (
        <EmptyState icon={<ListOrdered size={28} />} title={t('Queue is empty')}>
          <p>
            {t('Grabbed books, audiobooks and podcast episodes show here while they download.')}
          </p>
        </EmptyState>
      )}
      {!empty && (books.data || podcasts.data) && (
        <Table
          columns={[
            '',
            t('Title'),
            t('Author'),
            t('Client'),
            t('Status'),
            t('Size'),
            t('Speed'),
            t('Time Left'),
            t('Progress'),
            '',
          ]}
        >
          {books.data?.map((q) => (
            <tr key={`b${q.id}`}>
              <Cell className={styles.media}>
                <MediaIcon type={q.mediaType} />
              </Cell>
              <Cell>
                <Link className={styles.title} to={`${mediaLabels[q.mediaType].route}/${q.bookId}`}>
                  {q.bookTitle}
                </Link>
                <div className={styles.muted} title={q.indexer ?? undefined}>
                  {q.title}
                </div>
              </Cell>
              <Cell>{q.authorName}</Cell>
              <Cell>
                {q.client}
                <div className={styles.muted}>{q.protocol}</div>
              </Cell>
              <Cell>
                <QueueStatus item={q} />
              </Cell>
              <Cell className={styles.nowrap}>{formatBytes(q.size)}</Cell>
              <Cell className={styles.nowrap}>{formatSpeed(q.bytesPerSecond)}</Cell>
              <Cell className={styles.nowrap}>{formatTimeLeft(q.etaSeconds)}</Cell>
              <Cell>
                <ProgressBar value={q.size - q.remaining} max={q.size} />
              </Cell>
              <Cell className={styles.actions}>
                <BookQueueActions item={q} />
              </Cell>
            </tr>
          ))}
          {podcasts.data?.map((q) => (
            <tr key={`p${q.episodeId}`}>
              <Cell className={styles.media}>
                <MediaIcon type="podcast" />
              </Cell>
              <Cell>
                <span className={styles.title}>{q.episodeTitle}</span>
              </Cell>
              <Cell>
                <Link to={`/podcasts/${q.podcastId}`}>{q.podcastTitle}</Link>
              </Cell>
              <Cell>{t('Direct')}</Cell>
              <Cell>
                {q.status === 'downloading' ? (
                  <Label kind="primary">{t('Downloading')}</Label>
                ) : q.error ? (
                  <>
                    <Label kind="warning">{t('Retrying')}</Label>
                    <div className={styles.errorText}>{ts(q.error)}</div>
                  </>
                ) : (
                  <Label>{t('Queued')}</Label>
                )}
              </Cell>
              <Cell className={styles.nowrap}>{formatBytes(q.size)}</Cell>
              <Cell>-</Cell>
              <Cell>-</Cell>
              <Cell>
                {q.status === 'downloading' && <ProgressBar value={q.downloaded} max={q.size} />}
              </Cell>
              <Cell />
            </tr>
          ))}
        </Table>
      )}
      <PendingImports query={pending} />
    </Page>
  )
}

const usePendingImports = () =>
  useQuery({
    queryKey: ['watchfolder', 'pending'],
    queryFn: () => api<WatchedItem[]>('/watchfolder/pending'),
    refetchInterval: 10000,
  })

/** Files in watched folders that need a decision: no match, several matches or a failed import. */
function PendingImports({ query }: { query: ReturnType<typeof usePendingImports> }) {
  const client = useQueryClient()
  const [importing, setImporting] = useState<WatchedItem | null>(null)
  const refresh = () => void client.invalidateQueries({ queryKey: ['watchfolder', 'pending'] })
  const ignore = useMutation({
    mutationFn: (id: number) => del(`/watchfolder/pending/${id}`),
    onSuccess: refresh,
  })
  if (!query.data?.length) return null

  return (
    <>
      <h2 className={styles.sectionTitle}>{t('Waiting for Manual Import')}</h2>
      <p className={styles.muted}>
        {t('Found in watched folders, but Pagearr could not decide which book they belong to.')}
      </p>
      <Table columns={['', t('Name'), t('Reason'), t('Found'), '']}>
        {query.data.map((item) => (
          <tr key={item.id}>
            <Cell className={styles.media}>
              <MediaIcon type={item.mediaType} />
            </Cell>
            <Cell title={item.path}>{item.name}</Cell>
            <Cell>{item.message && ts(item.message)}</Cell>
            <Cell className={styles.nowrap}>{formatDateTime(item.date)}</Cell>
            <Cell className={styles.actions}>
              <IconButton title={t('Manual import')} onClick={() => setImporting(item)}>
                <FolderInput size={16} />
              </IconButton>
              <IconButton
                title={t('Ignore')}
                disabled={ignore.isPending}
                onClick={() => ignore.mutate(item.id)}
              >
                <EyeOff size={16} />
              </IconButton>
            </Cell>
          </tr>
        ))}
      </Table>
      {importing && (
        <ManualImportModal
          title={t('Manual import - {name}', { name: importing.name })}
          filesUrl={`/watchfolder/pending/${importing.id}/files`}
          importUrl={`/watchfolder/pending/${importing.id}/import`}
          mediaType={importing.mediaType}
          bookId={importing.bookId}
          onClose={() => setImporting(null)}
          onImported={refresh}
        />
      )}
    </>
  )
}

type Kind = 'default' | 'primary' | 'success' | 'warning' | 'danger'

const historyEvents: Record<HistoryEventType, [string, Kind]> = {
  added: [t('Added'), 'default'],
  downloadStarted: [t('Grabbed'), 'primary'],
  imported: [t('Imported'), 'success'],
  manuallyImported: [t('Manually imported'), 'success'],
  downloadFailed: [t('Download failed'), 'danger'],
  importFailed: [t('Import failed'), 'danger'],
  importUnmatched: [t('Unmatched'), 'warning'],
  downloadRemoved: [t('Removed'), 'warning'],
  fileDeleted: [t('File deleted'), 'warning'],
  fileRenamed: [t('File renamed'), 'default'],
  refreshFailed: [t('Refresh failed'), 'warning'],
}

const eventFilters: [string, string][] = [
  ['', t('All events')],
  ['downloadStarted', t('Grabbed')],
  ['imported,manuallyImported', t('Imported')],
  ['manuallyImported', t('Manual imports')],
  ['downloadFailed,importFailed', t('Failed')],
  ['importUnmatched', t('Unmatched')],
  ['downloadRemoved,fileDeleted', t('Removed and deleted')],
  ['fileRenamed', t('Renamed')],
  ['added', t('Added')],
]

function historyLink(h: HistoryItem): string | null {
  if (h.mediaType === 'podcast') {
    const id = h.parentId ?? h.itemId
    return id ? `/podcasts/${id}` : null
  }
  return h.itemId ? `${mediaLabels[h.mediaType].route}/${h.itemId}` : null
}

const pageSize = 50

export function HistoryPage() {
  const [page, setPage] = useState(1)
  const [eventType, setEventType] = useState('')
  const [mediaType, setMediaType] = useState('')
  const [search, setSearch] = useState('')
  const [open, setOpen] = useState<number | null>(null)
  const query = new URLSearchParams({ page: String(page), pageSize: String(pageSize) })
  if (eventType) query.set('eventType', eventType)
  if (mediaType) query.set('mediaType', mediaType)
  if (search.trim()) query.set('search', search.trim())
  const history = useQuery({
    queryKey: ['history', query.toString()],
    queryFn: () => api<HistoryResult>(`/history?${query}`),
    placeholderData: (previous) => previous,
  })
  const pages = history.data ? Math.max(1, Math.ceil(history.data.totalRecords / pageSize)) : 1
  const filter = (set: (v: string) => void) => (v: string) => {
    set(v)
    setPage(1)
  }

  return (
    <Page
      title={t('History')}
      toolbar={
        <ToolbarButton
          icon={<RefreshCw size={20} />}
          label={t('Refresh')}
          onClick={() => void history.refetch()}
        />
      }
    >
      <div className={styles.filters}>
        <SelectInput
          aria-label={t('Event')}
          value={eventType}
          onChange={(e) => filter(setEventType)(e.target.value)}
        >
          {eventFilters.map(([value, label]) => (
            <option key={label} value={value}>
              {label}
            </option>
          ))}
        </SelectInput>
        <SelectInput
          aria-label={t('Media type')}
          value={mediaType}
          onChange={(e) => filter(setMediaType)(e.target.value)}
        >
          <option value="">{t('All media')}</option>
          <option value="book">{t('Books')}</option>
          <option value="audiobook">{t('Audiobooks')}</option>
          <option value="podcast">{t('Podcasts')}</option>
        </SelectInput>
        <TextInput
          type="search"
          aria-label={t('Search history')}
          placeholder={t('Search title or details')}
          value={search}
          onChange={(e) => filter(setSearch)(e.target.value)}
        />
      </div>
      {history.error && <Alert kind="danger">{history.error.message}</Alert>}
      {history.data?.totalRecords === 0 && (
        <EmptyState icon={<HistoryIcon size={28} />} title={t('No history')}>
          <p>{t('Grabs, imports, failures and removals are recorded here.')}</p>
        </EmptyState>
      )}
      {!!history.data?.records.length && (
        <>
          <Table columns={['', t('Event'), t('Title'), t('Details'), t('Date')]}>
            {history.data.records.map((h) => {
              const link = historyLink(h)
              // Often "release title: reason".
              const message = ts(h.message ?? '').replace(
                /: ([^]+)$/,
                (_, reason: string) => `: ${ts(reason)}`,
              )
              const [label, kind] = historyEvents[h.eventType] ?? [h.eventType, 'default']
              return (
                <Fragment key={h.id}>
                  <tr
                    className={styles.expand}
                    onClick={() => setOpen(open === h.id ? null : h.id)}
                    aria-expanded={open === h.id}
                  >
                    <Cell className={styles.media}>
                      <MediaIcon type={h.mediaType} />
                    </Cell>
                    <Cell className={styles.nowrap}>
                      <Label kind={kind}>{label}</Label>
                    </Cell>
                    <Cell>
                      {link ? (
                        <Link to={link} onClick={(e) => e.stopPropagation()}>
                          {h.title}
                        </Link>
                      ) : (
                        h.title
                      )}
                    </Cell>
                    <Cell className={styles.muted}>
                      {message.length > 120 ? `${message.slice(0, 120)}…` : message}
                    </Cell>
                    <Cell className={styles.nowrap}>{formatDateTime(h.date)}</Cell>
                  </tr>
                  {open === h.id && (
                    <tr className={styles.details}>
                      <td colSpan={5}>
                        {label} · {mediaNames[h.mediaType]} · {formatDateTime(h.date)}
                        {'\n'}
                        {message || t('No details.')}
                      </td>
                    </tr>
                  )}
                </Fragment>
              )
            })}
          </Table>
          <div className={styles.pager}>
            <Button disabled={page <= 1} onClick={() => setPage(page - 1)}>
              {t('Previous')}
            </Button>
            <span>
              {t('Page {page} of {pages} · {count} events', {
                page,
                pages,
                count: history.data.totalRecords,
              })}
            </span>
            <Button disabled={page >= pages} onClick={() => setPage(page + 1)}>
              {t('Next')}
            </Button>
          </div>
        </>
      )}
    </Page>
  )
}
