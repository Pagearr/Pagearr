import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { BellPlus, RefreshCw, Users, X } from 'lucide-react'
import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { api, del } from '../../api/client'
import { useCommand } from '../../app/useCommand'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { TextInput } from '../../components/Form'
import { Page, Section, ToolbarButton } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import type { Book } from '../books/bookTypes'
import { mediaLabels } from '../books/bookUtils'
import { booksKey } from '../books/useBooks'
import { seriesPath } from '../series/seriesUtils'
import { formatBytes, formatDate } from '../../utils/format'
import styles from '../activity/Activity.module.css'
import { summarizeAuthors } from './authorUtils'
import { FollowModal } from './FollowModal'
import { followsKey, useFollows } from './useFollows'
import { t, tn, ts } from '../../i18n'

const useAllBooks = () =>
  useQuery({ queryKey: [...booksKey, 'all'], queryFn: () => api<Book[]>('/book') })

/** Followed authors and series, or the import lists. */
export function FollowingSection({ lists = false }: { lists?: boolean }) {
  const follows = useFollows()
  const client = useQueryClient()
  const remove = useMutation({
    mutationFn: (id: number) => del(`/follow/${id}`),
    onSettled: () => client.invalidateQueries({ queryKey: followsKey }),
  })
  if (follows.error) return <Alert kind="danger">{follows.error.message}</Alert>
  const shown = follows.data?.filter((f) => (f.kind === 'list') === lists)
  if (!shown?.length) return null

  return (
    <Section plain legend={lists ? t('Lists') : t('Following')}>
      {remove.error && <Alert kind="danger">{remove.error.message}</Alert>}
      <Table columns={[t('Name'), t('Type'), t('Adds'), t('Last Refresh'), '']}>
        {shown.map((f) => (
          <tr key={f.id}>
            <Cell>
              {f.name}
              {f.lastError && <div className={styles.muted}>{ts(f.lastError)}</div>}
            </Cell>
            <Cell>
              {f.kind === 'author'
                ? t('Author')
                : f.kind === 'series'
                  ? t('Series')
                  : f.foreignId.includes('apple.com')
                    ? 'Apple Books'
                    : f.foreignId.includes('hardcover.app')
                      ? 'Hardcover'
                      : 'Open Library'}
            </Cell>
            <Cell>
              {f.newOnly ? t('New') : t('All')} {mediaLabels[f.mediaType].plural.toLowerCase()}
            </Cell>
            <Cell className={styles.nowrap}>{f.lastRefresh ? formatDate(f.lastRefresh) : '-'}</Cell>
            <Cell>
              <IconButton
                title={t('Stop following {name}', { name: f.name })}
                onClick={() => remove.mutate(f.id)}
              >
                <X size={16} />
              </IconButton>
            </Cell>
          </tr>
        ))}
      </Table>
    </Section>
  )
}

export function AuthorsPage() {
  const refresh = useCommand('RefreshAuthors', [followsKey, booksKey])
  const books = useAllBooks()
  const [filter, setFilter] = useState('')
  const authors = books.data ? summarizeAuthors(books.data) : undefined
  const term = filter.trim().toLowerCase()

  return (
    <Page
      title={t('Authors')}
      toolbar={
        <ToolbarButton
          icon={<RefreshCw size={20} />}
          label={refresh.running ? t('Refreshing…') : t('Refresh Followed')}
          disabled={refresh.running}
          onClick={() => refresh.run()}
        />
      }
    >
      {refresh.error && <Alert kind="danger">{refresh.error.message}</Alert>}
      <FollowingSection />
      {books.error && <Alert kind="danger">{books.error.message}</Alert>}
      {authors?.length === 0 && (
        <EmptyState icon={<Users size={28} />} title={t('No authors yet')}>
          <p>{t('Authors appear when you add books or audiobooks.')}</p>
        </EmptyState>
      )}
      {!!authors?.length && (
        <>
          <div className={styles.filters}>
            <TextInput
              type="search"
              aria-label={t('Filter authors')}
              placeholder={t('Filter by name')}
              value={filter}
              onChange={(e) => setFilter(e.target.value)}
            />
            <span className={styles.muted}>
              {tn('{count} author', '{count} authors', authors.length)}
            </span>
          </div>
          <Table
            columns={[
              t('Author'),
              t('Books'),
              t('Audiobooks'),
              t('On Disk'),
              t('Missing'),
              t('Size'),
            ]}
          >
            {authors
              .filter((a) => !term || a.name.toLowerCase().includes(term))
              .map((a) => (
                <tr key={a.id}>
                  <Cell>
                    <Link className={styles.title} to={`/authors/${a.id}`}>
                      {a.name}
                    </Link>
                  </Cell>
                  <Cell>{a.books}</Cell>
                  <Cell>{a.audiobooks}</Cell>
                  <Cell>{a.onDisk}</Cell>
                  <Cell>{a.missing > 0 ? <Label kind="danger">{a.missing}</Label> : 0}</Cell>
                  <Cell className={styles.nowrap}>{formatBytes(a.size)}</Cell>
                </tr>
              ))}
          </Table>
        </>
      )}
    </Page>
  )
}

export function AuthorDetailPage() {
  const id = Number(useParams().id)
  const books = useAllBooks()
  const own = books.data?.filter((b) => b.authorId === id)
  const first = own?.[0]
  const name = first?.authorName ?? t('Author')
  const [following, setFollowing] = useState(false)

  return (
    <Page
      title={name}
      toolbar={
        first?.authorForeignId && (
          <ToolbarButton
            icon={<BellPlus size={20} />}
            label={t('Follow')}
            onClick={() => setFollowing(true)}
          />
        )
      }
    >
      {following && first?.authorForeignId && (
        <FollowModal
          kind="author"
          foreignId={first.authorForeignId}
          name={name}
          initialMediaType={first.mediaType}
          onClose={() => setFollowing(false)}
        />
      )}
      {books.error && <Alert kind="danger">{books.error.message}</Alert>}
      {own?.length === 0 && (
        <Alert kind="warning">{t('This author has no books in the library.')}</Alert>
      )}
      {!!own?.length && (
        <Table columns={[t('Title'), t('Type'), t('Year'), t('Series'), t('Status'), t('Size')]}>
          {own.map((b) => (
            <tr key={b.id}>
              <Cell>
                <Link className={styles.title} to={`${mediaLabels[b.mediaType].route}/${b.id}`}>
                  {b.title}
                </Link>
              </Cell>
              <Cell>{mediaLabels[b.mediaType].singular}</Cell>
              <Cell>{b.year ?? '-'}</Cell>
              <Cell>{b.series ? <Link to={seriesPath(b, b.series)}>{b.series}</Link> : '-'}</Cell>
              <Cell>
                {b.fileCount > 0 ? (
                  <Label kind="success">{(b.format ?? t('On disk')).toUpperCase()}</Label>
                ) : b.monitored ? (
                  <Label kind="danger">{t('Missing')}</Label>
                ) : (
                  <Label>{t('Unmonitored')}</Label>
                )}
              </Cell>
              <Cell className={styles.nowrap}>{formatBytes(b.sizeOnDisk)}</Cell>
            </tr>
          ))}
        </Table>
      )}
    </Page>
  )
}
