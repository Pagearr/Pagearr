import { BookOpen, FolderInput, Headphones, Plus } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { TextInput } from '../../components/Form'
import { Page, ToolbarButton } from '../../components/Page'
import { BookCover } from './BookCover'
import type { Book, BookMediaType } from './bookTypes'
import { mediaLabels } from './bookUtils'
import { bookCoverUrl, useBooks } from './useBooks'
import styles from './Books.module.css'

function BookStatus({ book }: { book: Book }) {
  if (book.fileCount > 0)
    return <span className={styles.ok}>{(book.format ?? 'On disk').toUpperCase()}</span>
  if (book.monitored) return <span className={styles.errorText}>Missing</span>
  return <span className={styles.muted}>Unmonitored</span>
}

export function BooksLibraryPage({ mediaType }: { mediaType: BookMediaType }) {
  const { plural, route } = mediaLabels[mediaType]
  const books = useBooks(mediaType)
  const navigate = useNavigate()
  const [filter, setFilter] = useState('')
  const Icon = mediaType === 'audiobook' ? Headphones : BookOpen
  const term = filter.trim().toLowerCase()
  const shown = books.data?.filter(
    (b) => !term || `${b.title} ${b.authorName}`.toLowerCase().includes(term),
  )

  return (
    <Page
      title={plural}
      toolbar={
        <>
          <ToolbarButton
            icon={<Plus size={20} />}
            label="Add New"
            onClick={() => navigate(`${route}/add`)}
          />
          <ToolbarButton
            icon={<FolderInput size={20} />}
            label="Library Import"
            onClick={() => navigate(`${route}/import`)}
          />
        </>
      }
    >
      {books.error && <Alert kind="danger">{books.error.message}</Alert>}
      {!!books.data?.length && (
        <div className={styles.searchRow}>
          <TextInput
            aria-label={`Filter ${plural.toLowerCase()}`}
            placeholder="Filter by title or author"
            value={filter}
            onChange={(e) => setFilter(e.target.value)}
          />
        </div>
      )}
      {books.data?.length === 0 && (
        <EmptyState icon={<Icon size={28} />} title={`No ${plural.toLowerCase()} yet`}>
          <p>
            Add a root folder under{' '}
            <Link to="/settings/mediamanagement">Settings → Media Management</Link>, then set up an
            indexer and a download client, and add your {plural.toLowerCase()}.
          </p>
          <Button
            variant="primary"
            icon={<Plus size={16} />}
            onClick={() => navigate(`${route}/add`)}
          >
            Add {mediaLabels[mediaType].singular}
          </Button>{' '}
          <Button icon={<FolderInput size={16} />} onClick={() => navigate(`${route}/import`)}>
            Import existing {plural.toLowerCase()}
          </Button>
        </EmptyState>
      )}
      <div className={styles.grid}>
        {shown?.map((b) => (
          <Link key={b.id} to={`${route}/${b.id}`} className={styles.poster}>
            <BookCover
              src={bookCoverUrl(mediaType, b.id, b.added)}
              title={b.title}
              size={170}
              mediaType={mediaType}
            />
            <div className={styles.posterTitle}>{b.title}</div>
            <div className={styles.posterMeta}>
              {[b.authorName, b.year].filter(Boolean).join(' · ')}
            </div>
            <div className={styles.posterMeta}>
              <BookStatus book={b} />
            </div>
          </Link>
        ))}
      </div>
    </Page>
  )
}
