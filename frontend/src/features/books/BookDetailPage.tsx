import { useMutation, useQueryClient } from '@tanstack/react-query'
import {
  BellPlus,
  BookOpen,
  BookOpenCheck,
  Files,
  Folder,
  HardDrive,
  FolderPen,
  Headphones,
  Pencil,
  RefreshCw,
  Search,
  SlidersHorizontal,
  Trash2,
  UserSearch,
} from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { ApiError, del, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { confirmAction } from '../../components/confirmAction'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page, Section, ToolbarButton, ToolbarSeparator } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { TagInput } from '../../components/TagInput'
import { useCommand } from '../../app/useCommand'
import { formatBytes, formatDate } from '../../utils/format'
import { languageName, plainText } from '../../utils/text'
import { FollowModal } from '../authors/FollowModal'
import { seriesPath } from '../series/seriesUtils'
import { DetailHero, DetailOverview, HeroChip } from '../library/DetailHero'
import type { Book } from './bookTypes'
import { formatRuntime, mediaLabels } from './bookUtils'
import { BookDetailsModal } from './BookDetailsModal'
import { QueueStatus } from './BookQueueTable'
import { ManageFilesModal } from './ManageFilesModal'
import { RenameModal } from './RenameModal'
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
import { t, tn, tx } from '../../i18n'

export function BookDetailPage() {
  const id = Number(useParams().id)
  const book = useBook(id)
  const files = useBookFiles(id)
  const queue = useBookQueue('whileAny')
  const navigate = useNavigate()
  const client = useQueryClient()
  const search = useCommand('BookSearch', [booksKey])
  const rescan = useCommand('RescanBooks', [booksKey])
  const [renaming, setRenaming] = useState(false)
  const [managing, setManaging] = useState(false)
  const [following, setFollowing] = useState(false)
  const [editing, setEditing] = useState(false)
  const [correcting, setCorrecting] = useState(false)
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
      <Page title={t('Book')}>
        <Alert kind="danger">{book.error.message}</Alert>
      </Page>
    )
  const b = book.data
  if (!b) return null

  const { route } = mediaLabels[b.mediaType]
  const mine = queue.data?.filter((q) => q.bookId === b.id) ?? []
  const error = search.error ?? rescan.error ?? deleteFile.error ?? toggle.error

  return (
    <Page
      title={b.title}
      hero={
        <DetailHero
          title={b.title}
          subtitle={<Link to={`/authors/${b.authorId}`}>{b.authorName}</Link>}
          cover={bookCoverUrl(b)}
          icon={b.mediaType === 'audiobook' ? Headphones : BookOpen}
          monitored={b.monitored}
          onToggleMonitored={() => toggle.mutate(b)}
          busy={toggle.isPending}
          facts={[
            b.year,
            b.series && <Link to={seriesPath(b, b.series)}>{b.series}</Link>,
            b.narrators && t('Read by {names}', { names: b.narrators }),
            b.runtimeMinutes && formatRuntime(b.runtimeMinutes),
            languageName(b.language),
            b.isbn && `ISBN ${b.isbn}`,
          ]}
        >
          <HeroChip icon={Folder} title={t('Path')}>
            {b.path}
          </HeroChip>
          <HeroChip icon={HardDrive} title={t('Size on disk')}>
            {tn('{count} file', '{count} files', b.fileCount)}
            {b.sizeOnDisk > 0 && `, ${formatBytes(b.sizeOnDisk)}`}
          </HeroChip>
          <HeroChip icon={SlidersHorizontal} title={t('Quality profile')}>
            {profiles.data?.find((p) => p.id === b.qualityProfileId)?.name ?? '-'}
          </HeroChip>
        </DetailHero>
      }
      toolbar={
        <>
          <ToolbarButton
            icon={<RefreshCw size={20} />}
            label={t('Rescan')}
            onClick={() => rescan.run(b.id)}
            disabled={rescan.running}
          />
          <ToolbarButton
            icon={<Search size={20} />}
            label={t('Search')}
            onClick={() => search.run(b.id)}
            disabled={search.running}
          />
          <ToolbarButton
            icon={<UserSearch size={20} />}
            label={t('Manual Search')}
            onClick={() => setManual(true)}
          />
          {b.series && (
            <ToolbarButton
              icon={<BellPlus size={20} />}
              label={t('Follow Series')}
              onClick={() => setFollowing(true)}
            />
          )}
          <ToolbarSeparator />
          <ToolbarButton
            icon={<FolderPen size={20} />}
            label={t('Preview Rename')}
            onClick={() => setRenaming(true)}
            disabled={b.fileCount === 0}
          />
          <ToolbarButton
            icon={<Files size={20} />}
            label={t('Manage Files')}
            onClick={() => setManaging(true)}
            disabled={b.fileCount === 0}
          />
          <ToolbarSeparator />
          <ToolbarButton
            icon={<Pencil size={20} />}
            label={t('Edit')}
            onClick={() => setEditing(true)}
          />
          <ToolbarButton
            icon={<BookOpenCheck size={20} />}
            label={t('Correct Details')}
            onClick={() => setCorrecting(true)}
          />
          <ToolbarButton
            icon={<Trash2 size={20} />}
            label={t('Delete')}
            onClick={() => setDeleting(true)}
          />
        </>
      }
    >
      {error && <Alert kind="danger">{error.message}</Alert>}
      {search.running && <Alert kind="info">{t('Searching...')}</Alert>}

      <DetailOverview text={plainText(b.description)} />

      {mine.length > 0 && (
        <Section plain legend={t('Queue')}>
          <Table columns={[t('Release'), t('Client'), t('Status')]}>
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

      <Section plain legend={t('Files')}>
        {files.data?.length === 0 && <p className={styles.muted}>{t('No files.')}</p>}
        {!!files.data?.length && (
          <Table columns={[t('Path'), t('Format'), t('Size'), t('Added'), '']}>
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
                    title={t('Delete file')}
                    onClick={async () => {
                      const ok = await confirmAction({
                        title: t('Delete File'),
                        message: `${t('Delete this file from disk?')}\n\n${f.path}`,
                        confirmLabel: t('Delete'),
                        danger: true,
                      })
                      if (ok) deleteFile.mutate(f.id)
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
      {following && b.series && (
        <FollowModal
          kind="series"
          foreignId={b.series}
          name={b.series}
          initialMediaType={b.mediaType}
          onClose={() => setFollowing(false)}
        />
      )}
      {managing && <ManageFilesModal book={b} onClose={() => setManaging(false)} />}
      {renaming && <RenameModal book={b} onClose={() => setRenaming(false)} />}
      {editing && <EditBookModal book={b} onClose={() => setEditing(false)} />}
      {correcting && <BookDetailsModal book={b} onClose={() => setCorrecting(false)} />}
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
  const [tags, setTags] = useState(book.tags)
  const profiles = useBookProfiles(book.mediaType)
  const client = useQueryClient()
  const save = useMutation({
    mutationFn: () => put(`/book/${book.id}`, { monitored, qualityProfileId: profileId, tags }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: booksKey })
      onClose()
    },
  })

  return (
    <Modal
      title={t('Edit - {name}', { name: book.title })}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button variant="primary" busy={save.isPending} onClick={() => save.mutate()}>
            {t('Save')}
          </Button>
        </>
      }
    >
      {save.error && <Alert kind="danger">{save.error.message}</Alert>}
      <FormGroup label={t('Monitored')}>
        {(id) => (
          <CheckInput
            id={id}
            label={t('Download automatically')}
            checked={monitored}
            onChange={(e) => setMonitored(e.target.checked)}
          />
        )}
      </FormGroup>
      <FormGroup label={t('Quality Profile')}>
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
      <TagInput
        value={tags}
        onChange={setTags}
        help={t('Decides which indexers, clients, profiles and notifications are used.')}
      />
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
      title={t('Delete - {name}', { name: book.title })}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button variant="danger" busy={remove.isPending} onClick={() => remove.mutate()}>
            {t('Delete')}
          </Button>
        </>
      }
    >
      {remove.error && (
        <Alert kind="danger">
          {remove.error instanceof ApiError ? remove.error.message : t('Could not delete.')}
        </Alert>
      )}
      <p>{tx('Remove {name} from Pagearr?', { name: <strong>{book.title}</strong> })}</p>
      <CheckInput
        label={tn(
          'Also delete {count} file in {path}',
          'Also delete {count} files in {path}',
          book.fileCount,
          { path: book.path },
        )}
        checked={deleteFiles}
        onChange={(e) => setDeleteFiles(e.target.checked)}
      />
      {deleteFiles && (
        <Alert kind="warning">
          {t('The files are deleted permanently. This cannot be undone.')}
        </Alert>
      )}
    </Modal>
  )
}
