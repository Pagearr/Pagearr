import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Pencil, Search, Trash2, UserSearch } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { ApiError, del, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page, Section, ToolbarButton } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { useCommand } from '../../app/useCommand'
import { formatBytes, formatDate } from '../../utils/format'
import { BookCover } from './BookCover'
import type { Book } from './bookTypes'
import { mediaLabels } from './bookUtils'
import { QueueStatus } from './BookQueueTable'
import { ReleaseSearchModal } from './ReleaseSearchModal'
import {
  bookCoverUrl,
  booksKey,
  useBook,
  useBookFiles,
  useBookProfiles,
  useBookQueue,
} from './useBooks'
import styles from './Books.module.css'

export function BookDetailPage() {
  const id = Number(useParams().id)
  const book = useBook(id)
  const files = useBookFiles(id)
  const queue = useBookQueue('whileAny')
  const navigate = useNavigate()
  const client = useQueryClient()
  const search = useCommand('BookSearch', [booksKey])
  const [editing, setEditing] = useState(false)
  const [deleting, setDeleting] = useState(false)
  const [manual, setManual] = useState(false)

  // When a download for this book leaves the queue (imported or failed), reload the book and its files.
  const active = queue.data?.filter((q) => q.bookId === id).length ?? 0
  const previous = useRef(active)
  useEffect(() => {
    if (active < previous.current) void client.invalidateQueries({ queryKey: booksKey })
    previous.current = active
  }, [active, client])

  const deleteFile = useMutation({
    mutationFn: (fileId: number) => del(`/bookfile/${fileId}`),
    onSettled: () => client.invalidateQueries({ queryKey: booksKey }),
  })
  const toggle = useMutation({
    mutationFn: (b: Book) =>
      put(`/book/${b.id}`, { monitored: !b.monitored, qualityProfileId: b.qualityProfileId }),
    onSettled: () => client.invalidateQueries({ queryKey: booksKey }),
  })
  const profiles = useBookProfiles(book.data?.mediaType ?? 'book')

  if (book.error)
    return (
      <Page title="Book">
        <Alert kind="danger">{book.error.message}</Alert>
      </Page>
    )
  const b = book.data
  if (!b) return null

  const { route } = mediaLabels[b.mediaType]
  const mine = queue.data?.filter((q) => q.bookId === b.id) ?? []
  const error = search.error ?? deleteFile.error ?? toggle.error

  return (
    <Page
      title={b.title}
      hideTitle
      toolbar={
        <>
          <ToolbarButton
            icon={<Search size={20} />}
            label="Search"
            onClick={() => search.run(b.id)}
            disabled={search.running}
          />
          <ToolbarButton
            icon={<UserSearch size={20} />}
            label="Manual Search"
            onClick={() => setManual(true)}
          />
          <ToolbarButton
            icon={<Pencil size={20} />}
            label="Edit"
            onClick={() => setEditing(true)}
          />
          <ToolbarButton
            icon={<Trash2 size={20} />}
            label="Delete"
            onClick={() => setDeleting(true)}
          />
        </>
      }
    >
      <div className={styles.header}>
        <BookCover
          src={bookCoverUrl(b.mediaType, b.id, b.added)}
          title={b.title}
          size={160}
          mediaType={b.mediaType}
        />
        <div className={styles.headerText}>
          <h1>{b.title}</h1>
          <div className={styles.muted}>{b.authorName}</div>
          <div className={styles.details}>
            <label className={styles.check}>
              <input
                type="checkbox"
                checked={b.monitored}
                disabled={toggle.isPending}
                onChange={() => toggle.mutate(b)}
              />
              Monitored
            </label>
            {b.year && <Label>{b.year}</Label>}
            {b.series && <Label>{b.series}</Label>}
            {b.language && <Label>{b.language}</Label>}
            {b.isbn && <Label>ISBN {b.isbn}</Label>}
            {b.sizeOnDisk > 0 && <Label>{formatBytes(b.sizeOnDisk)}</Label>}
            <Label>{profiles.data?.find((p) => p.id === b.qualityProfileId)?.name ?? '-'}</Label>
            <span className={styles.pathLabel} title={b.path}>
              <Label>{b.path}</Label>
            </span>
          </div>
          {b.description && <p className={styles.description}>{b.description}</p>}
        </div>
      </div>

      {error && <Alert kind="danger">{error.message}</Alert>}
      {search.running && <Alert kind="info">Searching...</Alert>}

      {mine.length > 0 && (
        <Section legend="Queue">
          <Table columns={['Release', 'Client', 'Status']}>
            {mine.map((q) => (
              <tr key={q.id}>
                <Cell>{q.title}</Cell>
                <Cell>{q.client}</Cell>
                <Cell>
                  <QueueStatus item={q} />
                </Cell>
              </tr>
            ))}
          </Table>
        </Section>
      )}

      <Section legend="Files">
        {files.data?.length === 0 && <p className={styles.muted}>No files.</p>}
        {!!files.data?.length && (
          <Table columns={['Path', 'Format', 'Size', 'Added', '']}>
            {files.data.map((f) => (
              <tr key={f.id}>
                <Cell>{f.path}</Cell>
                <Cell>
                  {f.format ? <Label kind="success">{f.format.toUpperCase()}</Label> : '-'}
                </Cell>
                <Cell>{formatBytes(f.size)}</Cell>
                <Cell>{formatDate(f.dateAdded)}</Cell>
                <Cell className={styles.actions}>
                  <IconButton
                    title="Delete file"
                    onClick={() => {
                      if (confirm(`Delete ${f.path}?`)) deleteFile.mutate(f.id)
                    }}
                  >
                    <Trash2 size={16} />
                  </IconButton>
                </Cell>
              </tr>
            ))}
          </Table>
        )}
      </Section>

      {manual && <ReleaseSearchModal book={b} onClose={() => setManual(false)} />}
      {editing && <EditBookModal book={b} onClose={() => setEditing(false)} />}
      {deleting && (
        <DeleteBookModal
          book={b}
          onClose={() => setDeleting(false)}
          onDeleted={() => navigate(route)}
        />
      )}
    </Page>
  )
}

function EditBookModal({ book, onClose }: { book: Book; onClose: () => void }) {
  const [monitored, setMonitored] = useState(book.monitored)
  const [profileId, setProfileId] = useState(book.qualityProfileId)
  const profiles = useBookProfiles(book.mediaType)
  const client = useQueryClient()
  const save = useMutation({
    mutationFn: () => put(`/book/${book.id}`, { monitored, qualityProfileId: profileId }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: booksKey })
      onClose()
    },
  })

  return (
    <Modal
      title={`Edit - ${book.title}`}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" busy={save.isPending} onClick={() => save.mutate()}>
            Save
          </Button>
        </>
      }
    >
      {save.error && <Alert kind="danger">{save.error.message}</Alert>}
      <FormGroup label="Monitored">
        {(id) => (
          <CheckInput
            id={id}
            label="Download automatically"
            checked={monitored}
            onChange={(e) => setMonitored(e.target.checked)}
          />
        )}
      </FormGroup>
      <FormGroup label="Quality Profile">
        {(id) => (
          <SelectInput
            id={id}
            value={profileId}
            onChange={(e) => setProfileId(Number(e.target.value))}
          >
            {profiles.data?.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
    </Modal>
  )
}

function DeleteBookModal({
  book,
  onClose,
  onDeleted,
}: {
  book: Book
  onClose: () => void
  onDeleted: () => void
}) {
  const [deleteFiles, setDeleteFiles] = useState(false)
  const client = useQueryClient()
  const remove = useMutation({
    mutationFn: () => del(`/book/${book.id}?deleteFiles=${deleteFiles}`),
    onSuccess: () => {
      client.removeQueries({ queryKey: [...booksKey, book.id] })
      void client.invalidateQueries({ queryKey: booksKey })
      onDeleted()
    },
  })

  return (
    <Modal
      title={`Delete - ${book.title}`}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="danger" busy={remove.isPending} onClick={() => remove.mutate()}>
            Delete
          </Button>
        </>
      }
    >
      {remove.error && (
        <Alert kind="danger">
          {remove.error instanceof ApiError ? remove.error.message : 'Could not delete.'}
        </Alert>
      )}
      <p>
        Remove <strong>{book.title}</strong> from Pagearr?
      </p>
      <CheckInput
        label={`Also delete ${book.fileCount} file(s) in ${book.path}`}
        checked={deleteFiles}
        onChange={(e) => setDeleteFiles(e.target.checked)}
      />
      {deleteFiles && (
        <Alert kind="warning">The files are deleted permanently. This cannot be undone.</Alert>
      )}
    </Modal>
  )
}
