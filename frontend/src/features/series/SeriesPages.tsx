import { useQuery, useQueryClient } from '@tanstack/react-query'
import { BellPlus, Library, Plus } from 'lucide-react'
import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { api } from '../../api/client'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { TextInput } from '../../components/Form'
import { Page, ToolbarButton } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { t } from '../../i18n'
import styles from '../activity/Activity.module.css'
import { FollowModal } from '../authors/FollowModal'
import { AddBookModal } from '../books/AddBookPage'
import type { Book } from '../books/bookTypes'
import { mediaLabels } from '../books/bookUtils'
import { booksKey, useBooks } from '../books/useBooks'
import { seriesPath, summarizeSeries } from './seriesUtils'

type SeriesBook = {
  foreignId: string
  title: string
  author: string
  year: number | null
  position: string | null
  bookId: number | null
}

type SeriesBooks = {
  name: string
  source: string | null
  error: string | null
  books: SeriesBook[]
}

export function SeriesPage() {
  const books = useQuery({ queryKey: [...booksKey, 'all'], queryFn: () => api<Book[]>('/book') })
  const [filter, setFilter] = useState('')
  const series = books.data ? summarizeSeries(books.data) : undefined
  const term = filter.trim().toLowerCase()

  return (
    <Page title={t('Series')}>
      {books.error && <Alert kind="danger">{books.error.message}</Alert>}
      {series?.length === 0 && (
        <EmptyState icon={<Library size={28} />} title={t('No series yet')}>
          <p>{t('Series appear when you add books that belong to one.')}</p>
        </EmptyState>
      )}
      {!!series?.length && (
        <>
          <div className={styles.filters}>
            <TextInput
              type="search"
              aria-label={t('Filter series')}
              placeholder={t('Filter by name')}
              value={filter}
              onChange={(e) => setFilter(e.target.value)}
            />
            <span className={styles.muted}>{t('Open a series to see the books you lack.')}</span>
          </div>
          <Table columns={[t('Series'), t('Author'), t('Type'), t('In Library'), t('On Disk')]}>
            {series
              .filter((s) => !term || s.name.toLowerCase().includes(term))
              .map((s) => (
                <tr key={`${s.mediaType}:${s.name}`}>
                  <Cell>
                    <Link className={styles.title} to={seriesPath(s, s.name)}>
                      {s.name}
                    </Link>
                  </Cell>
                  <Cell>{s.author}</Cell>
                  <Cell>{mediaLabels[s.mediaType].plural}</Cell>
                  <Cell>{s.books}</Cell>
                  <Cell>{s.onDisk}</Cell>
                </tr>
              ))}
          </Table>
        </>
      )}
    </Page>
  )
}

export function SeriesDetailPage() {
  const params = useParams()
  const name = params.name ?? ''
  const mediaType = params.mediaType === 'audiobook' ? 'audiobook' : 'book'
  const client = useQueryClient()
  const [adding, setAdding] = useState<SeriesBook | null>(null)
  const [following, setFollowing] = useState(false)
  // Not under booksKey: every change in the library would ask the metadata sources again.
  const seriesKey = ['series', mediaType, name]
  const series = useQuery({
    queryKey: seriesKey,
    queryFn: () =>
      api<SeriesBooks>(`/series?name=${encodeURIComponent(name)}&mediaType=${mediaType}`),
  })
  const library = useBooks(mediaType)
  const rows = series.data?.books.map((b) => ({
    ...b,
    own: library.data?.find((l) => l.id === b.bookId),
  }))

  return (
    <Page
      title={name}
      toolbar={
        <ToolbarButton
          icon={<BellPlus size={20} />}
          label={t('Follow Series')}
          onClick={() => setFollowing(true)}
        />
      }
    >
      {series.error && <Alert kind="danger">{series.error.message}</Alert>}
      {library.error && <Alert kind="danger">{library.error.message}</Alert>}
      {series.isPending && <p className={styles.muted}>{t('Loading…')}</p>}
      {series.data?.error && <Alert kind="warning">{series.data.error}</Alert>}
      {series.data && !series.data.source && !series.data.error && (
        <Alert kind="info">
          {t('No metadata source knows this series, so only the books in your library are shown.')}
        </Alert>
      )}
      {!!rows?.length && library.data && (
        <>
          <div className={styles.filters}>
            <span>
              {t('{count} of {total} on disk', {
                count: rows.filter((r) => r.own?.fileCount).length,
                total: rows.length,
              })}
            </span>
            {series.data?.source && (
              <span className={styles.muted}>
                {t('Books from {source}, which may not know all of them.', {
                  source: series.data.source,
                })}
              </span>
            )}
          </div>
          <Table columns={['#', t('Title'), t('Status'), t('Author'), t('Year'), '']}>
            {rows.map(({ own, ...b }) => (
              <tr key={b.foreignId}>
                <Cell>{b.position ?? '-'}</Cell>
                <Cell>
                  {own ? (
                    <Link className={styles.title} to={`${mediaLabels[mediaType].route}/${own.id}`}>
                      {own.title}
                    </Link>
                  ) : (
                    b.title
                  )}
                </Cell>
                <Cell>
                  {!own ? (
                    <Label kind="warning">{t('Not in library')}</Label>
                  ) : own.fileCount > 0 ? (
                    <Label kind="success">{(own.format ?? t('On disk')).toUpperCase()}</Label>
                  ) : own.monitored ? (
                    <Label kind="danger">{t('Missing')}</Label>
                  ) : (
                    <Label>{t('Unmonitored')}</Label>
                  )}
                </Cell>
                <Cell>{b.author}</Cell>
                <Cell>{b.year ?? '-'}</Cell>
                <Cell className={styles.actions}>
                  {!own && (
                    <IconButton
                      title={t('Add {name}', { name: b.title })}
                      onClick={() => setAdding(b)}
                    >
                      <Plus size={16} />
                    </IconButton>
                  )}
                </Cell>
              </tr>
            ))}
          </Table>
        </>
      )}
      {adding && (
        <AddBookModal
          result={adding}
          mediaType={mediaType}
          onClose={() => setAdding(null)}
          onAdded={() => {
            void client.invalidateQueries({ queryKey: seriesKey })
            setAdding(null)
          }}
        />
      )}
      {following && (
        <FollowModal
          kind="series"
          foreignId={name}
          name={name}
          initialMediaType={mediaType}
          onClose={() => setFollowing(false)}
        />
      )}
    </Page>
  )
}
