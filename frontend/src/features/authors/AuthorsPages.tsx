import { useQuery } from '@tanstack/react-query'
import { Users } from 'lucide-react'
import { useState } from 'react'
import { Link, useParams } from 'react-router'
import { api } from '../../api/client'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { TextInput } from '../../components/Form'
import { Page } from '../../components/Page'
import { Cell, Label, Table } from '../../components/Table'
import type { Book } from '../books/bookTypes'
import { mediaLabels } from '../books/bookUtils'
import { booksKey } from '../books/useBooks'
import { formatBytes } from '../../utils/format'
import styles from '../activity/Activity.module.css'
import { summarizeAuthors } from './authorUtils'

const useAllBooks = () =>
  useQuery({ queryKey: [...booksKey, 'all'], queryFn: () => api<Book[]>('/book') })

export function AuthorsPage() {
  const books = useAllBooks()
  const [filter, setFilter] = useState('')
  const authors = books.data ? summarizeAuthors(books.data) : undefined
  const term = filter.trim().toLowerCase()

  return (
    <Page title="Authors">
      {books.error && <Alert kind="danger">{books.error.message}</Alert>}
      {authors?.length === 0 && (
        <EmptyState icon={<Users size={28} />} title="No authors yet">
          <p>Authors appear when you add books or audiobooks.</p>
        </EmptyState>
      )}
      {!!authors?.length && (
        <>
          <div className={styles.filters}>
            <TextInput
              type="search"
              aria-label="Filter authors"
              placeholder="Filter by name"
              value={filter}
              onChange={(e) => setFilter(e.target.value)}
            />
            <span className={styles.muted}>{authors.length} authors</span>
          </div>
          <Table columns={['Author', 'Books', 'Audiobooks', 'On Disk', 'Missing', 'Size']}>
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
  const name = own?.[0]?.authorName ?? 'Author'

  return (
    <Page title={name}>
      {books.error && <Alert kind="danger">{books.error.message}</Alert>}
      {own?.length === 0 && <Alert kind="warning">This author has no books in the library.</Alert>}
      {!!own?.length && (
        <Table columns={['Title', 'Type', 'Year', 'Series', 'Status', 'Size']}>
          {own.map((b) => (
            <tr key={b.id}>
              <Cell>
                <Link className={styles.title} to={`${mediaLabels[b.mediaType].route}/${b.id}`}>
                  {b.title}
                </Link>
              </Cell>
              <Cell>{mediaLabels[b.mediaType].singular}</Cell>
              <Cell>{b.year ?? '-'}</Cell>
              <Cell>{b.series ?? '-'}</Cell>
              <Cell>
                {b.fileCount > 0 ? (
                  <Label kind="success">{(b.format ?? 'On disk').toUpperCase()}</Label>
                ) : b.monitored ? (
                  <Label kind="danger">Missing</Label>
                ) : (
                  <Label>Unmonitored</Label>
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
