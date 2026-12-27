import { useMutation, useQuery } from '@tanstack/react-query'
import { BookCheck, Search } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { api, post } from '../../api/client'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { TextInput } from '../../components/Form'
import { Page, ToolbarButton } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { useCommand } from '../../app/useCommand'
import type { Book } from '../books/bookTypes'
import { mediaLabels } from '../books/bookUtils'
import { booksKey } from '../books/useBooks'
import { formatDateTime } from '../../utils/format'
import styles from '../activity/Activity.module.css'
import { isCutoffUnmet, type Profile } from './cutoff'
import { t, tn } from '../../i18n'

function useWantedData() {
  const books = useQuery({ queryKey: [...booksKey, 'all'], queryFn: () => api<Book[]>('/book') })
  const profiles = useQuery({
    queryKey: ['qualityprofiles'],
    queryFn: () => api<Profile[]>('/qualityprofile'),
  })
  return { books, profiles: new Map(profiles.data?.map((p) => [p.id, p])) }
}

function WantedTable({
  title,
  books,
  profiles,
  empty,
  error,
}: {
  title: string
  error: Error | null
  books: Book[] | undefined
  profiles: Map<number, Profile>
  empty: string
}) {
  const [filter, setFilter] = useState('')
  const [queued, setQueued] = useState<Set<number>>(new Set())
  const searchAll = useCommand('MissingBookSearch', [booksKey])
  const search = useMutation({
    mutationFn: (id: number) => post('/command', { name: 'BookSearch', itemId: id }),
    onSuccess: (_, id) => setQueued((q) => new Set(q).add(id)),
  })
  const term = filter.trim().toLowerCase()
  const shown = books?.filter(
    (b) => !term || `${b.title} ${b.authorName}`.toLowerCase().includes(term),
  )

  return (
    <Page
      title={title}
      toolbar={
        <ToolbarButton
          icon={<Search size={20} />}
          label={searchAll.running ? t('Searching…') : t('Search All')}
          disabled={searchAll.running || !books?.length}
          onClick={() => searchAll.run()}
        />
      }
    >
      {error && <Alert kind="danger">{error.message}</Alert>}
      {searchAll.error && <Alert kind="danger">{searchAll.error.message}</Alert>}
      {search.error && <Alert kind="danger">{search.error.message}</Alert>}
      {books?.length === 0 && <EmptyState icon={<BookCheck size={28} />} title={empty} />}
      {!!books?.length && (
        <>
          <div className={styles.filters}>
            <TextInput
              type="search"
              aria-label={t('Filter')}
              placeholder={t('Filter by title or author')}
              value={filter}
              onChange={(e) => setFilter(e.target.value)}
            />
            <span className={styles.muted}>
              {tn('{count} book', '{count} books', books.length)}
            </span>
          </div>
          <Table
            columns={[
              t('Title'),
              t('Author'),
              t('Type'),
              t('Profile'),
              t('Format'),
              t('Last Search'),
              '',
            ]}
          >
            {shown?.map((b) => (
              <tr key={b.id}>
                <Cell>
                  <Link className={styles.title} to={`${mediaLabels[b.mediaType].route}/${b.id}`}>
                    {b.title}
                  </Link>
                </Cell>
                <Cell>{b.authorName}</Cell>
                <Cell>{mediaLabels[b.mediaType].singular}</Cell>
                <Cell>{profiles.get(b.qualityProfileId)?.name ?? '-'}</Cell>
                <Cell>
                  {b.format ? (
                    <Label>{b.format.toUpperCase()}</Label>
                  ) : (
                    <Label kind="danger">{t('Missing')}</Label>
                  )}
                </Cell>
                <Cell className={styles.nowrap}>{formatDateTime(b.lastSearch)}</Cell>
                <Cell className={styles.actions}>
                  {queued.has(b.id) ? (
                    <span className={styles.muted}>{t('Search queued')}</span>
                  ) : (
                    <IconButton
                      title={t('Automatic search')}
                      disabled={search.isPending}
                      onClick={() => search.mutate(b.id)}
                    >
                      <Search size={16} />
                    </IconButton>
                  )}
                </Cell>
              </tr>
            ))}
          </Table>
        </>
      )}
    </Page>
  )
}

export function MissingPage() {
  const { books, profiles } = useWantedData()
  return (
    <WantedTable
      error={books.error}
      title={t('Missing')}
      empty={t('No missing books')}
      profiles={profiles}
      books={books.data?.filter((b) => b.monitored && b.fileCount === 0)}
    />
  )
}

export function CutoffUnmetPage() {
  const { books, profiles } = useWantedData()
  return (
    <WantedTable
      error={books.error}
      title={t('Cutoff Unmet')}
      empty={t('Every book meets its profile cutoff')}
      profiles={profiles}
      books={books.data?.filter((b) => isCutoffUnmet(b, profiles.get(b.qualityProfileId)))}
    />
  )
}
