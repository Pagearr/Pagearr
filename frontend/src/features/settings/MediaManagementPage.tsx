import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Folder, FolderUp, Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api, del, post, put } from '../../api/client'
import type { MediaType, RootFolder, WatchFolder } from '../../api/types'
import { Alert } from '../../components/Alert'
import { confirmAction } from '../../components/confirmAction'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page, Section } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { formatBytes } from '../../utils/format'
import { useRootFolders } from '../podcasts/usePodcasts'
import { BookNamingSection } from './BookNamingSection'
import styles from './Settings.module.css'
import { t, tx } from '../../i18n'

type MediaManagement = {
  minimumFreeSpaceMb: number
  recycleBin: string
  recycleBinCleanupDays: number
  upgradePropers: boolean
  extraFileExtensions: string
  writeMetadata: boolean
  chmodFolder: string
}
type FileSystem = { parent: string | null; directories: { name: string; path: string }[] }

const mediaLabels: Record<MediaType, string> = {
  book: t('Books'),
  audiobook: t('Audiobooks'),
  podcast: t('Podcasts'),
}

export function MediaManagementPage() {
  const folders = useRootFolders()
  const client = useQueryClient()
  const [adding, setAdding] = useState(false)
  const [addingWatch, setAddingWatch] = useState(false)

  const remove = useMutation({
    mutationFn: (id: number) => del(`/rootfolder/${id}`),
    onSettled: () => client.invalidateQueries({ queryKey: ['rootfolders'] }),
  })

  return (
    <Page title={t('Media Management')}>
      <Section legend={t('Root Folders')}>
        <p className={styles.intro}>
          {tx(
            'Folders where Pagearr stores your library. In Docker, use the path inside the container (for example {example}), not the path on the host.',
            { example: <code>/data/media/books</code> },
          )}
        </p>
        {remove.error && <Alert kind="danger">{remove.error.message}</Alert>}
        <Table columns={[t('Path'), t('Media'), t('Free Space'), t('Total Space'), '']}>
          {folders.data?.map((f: RootFolder) => (
            <tr key={f.id}>
              <Cell>
                {f.path} {!f.accessible && <Label kind="danger">{t('Missing')}</Label>}
              </Cell>
              <Cell>{mediaLabels[f.mediaType]}</Cell>
              <Cell>{formatBytes(f.freeSpace)}</Cell>
              <Cell>{formatBytes(f.totalSpace)}</Cell>
              <Cell>
                <IconButton
                  title={t('Remove root folder')}
                  onClick={async () => {
                    const ok = await confirmAction({
                      title: t('Remove Root Folder'),
                      message: t('Remove {path} from Pagearr? Files are not deleted.', {
                        path: f.path,
                      }),
                      confirmLabel: t('Remove'),
                      danger: true,
                    })
                    if (ok) remove.mutate(f.id)
                  }}
                >
                  <Trash2 size={16} />
                </IconButton>
              </Cell>
            </tr>
          ))}
        </Table>
        <div className={styles.buttons}>
          <Button icon={<Plus size={16} />} onClick={() => setAdding(true)}>
            {t('Add Root Folder')}
          </Button>
        </div>
      </Section>
      <WatchFoldersSection onAdd={() => setAddingWatch(true)} />
      <BookNamingSection />
      <FileManagementSection />
      {adding && (
        <AddFolderModal
          title={t('Add Root Folder')}
          endpoint="/rootfolder"
          queryKey="rootfolders"
          types={['book', 'audiobook', 'podcast']}
          onClose={() => setAdding(false)}
        />
      )}
      {addingWatch && (
        <AddFolderModal
          title={t('Add Watched Folder')}
          endpoint="/watchfolder"
          queryKey="watchfolders"
          types={['book', 'audiobook']}
          placeholder="/data/downloads/"
          onClose={() => setAddingWatch(false)}
        />
      )}
    </Page>
  )
}

function WatchFoldersSection({ onAdd }: { onAdd: () => void }) {
  const client = useQueryClient()
  const folders = useQuery({
    queryKey: ['watchfolders'],
    queryFn: () => api<WatchFolder[]>('/watchfolder'),
  })
  const remove = useMutation({
    mutationFn: (id: number) => del(`/watchfolder/${id}`),
    onSettled: () => client.invalidateQueries({ queryKey: ['watchfolders'] }),
  })

  return (
    <Section legend={t('Watched Folders')}>
      <p className={styles.intro}>
        {tx(
          'Pagearr imports books and audiobooks that appear here, for example from a browser download or another tool. Each file or folder is matched against your library by name ({example1} or {example2}); files are hardlinked or copied, never moved. Items it cannot match wait under Activity > Queue. Downloads are only touched once nothing in them changed for a minute.',
          {
            example1: <code>{t('Author - Title')}</code>,
            example2: <code>{t('Author/Title')}</code>,
          },
        )}
      </p>
      {remove.error && <Alert kind="danger">{remove.error.message}</Alert>}
      {folders.error && <Alert kind="danger">{folders.error.message}</Alert>}
      {!!folders.data?.length && (
        <Table columns={[t('Path'), t('Media'), '']}>
          {folders.data.map((f) => (
            <tr key={f.id}>
              <Cell>
                {f.path} {!f.accessible && <Label kind="danger">{t('Missing')}</Label>}
              </Cell>
              <Cell>{mediaLabels[f.mediaType]}</Cell>
              <Cell>
                <IconButton
                  title={t('Stop watching')}
                  onClick={async () => {
                    const ok = await confirmAction({
                      title: t('Remove Watched Folder'),
                      message: t('Stop watching {path}? Files are not deleted.', { path: f.path }),
                      confirmLabel: t('Remove'),
                      danger: true,
                    })
                    if (ok) remove.mutate(f.id)
                  }}
                >
                  <Trash2 size={16} />
                </IconButton>
              </Cell>
            </tr>
          ))}
        </Table>
      )}
      <div className={styles.buttons}>
        <Button icon={<Plus size={16} />} onClick={onAdd}>
          {t('Add Watched Folder')}
        </Button>
      </div>
    </Section>
  )
}

function FileManagementSection() {
  const config = useQuery({
    queryKey: ['config', 'mediamanagement'],
    queryFn: () => api<MediaManagement>('/config/mediamanagement'),
  })
  const [draft, setDraft] = useState<MediaManagement | null>(null)
  const client = useQueryClient()
  const save = useMutation({
    mutationFn: () => put<MediaManagement>('/config/mediamanagement', draft),
    onSuccess: (data) => {
      client.setQueryData(['config', 'mediamanagement'], data)
      setDraft(null)
    },
  })
  const current = draft ?? config.data
  if (config.error) return <Alert kind="danger">{config.error.message}</Alert>
  if (!current) return null
  const number = (value: string) => Math.max(0, Number(value))

  return (
    <Section legend={t('File Management')}>
      {save.error && <Alert kind="danger">{save.error.message}</Alert>}
      <FormGroup
        label={t('Minimum Free Space')}
        help={t(
          'Prevent downloads and imports if they would leave less than this amount of disk space available (MB).',
        )}
      >
        {(id) => (
          <TextInput
            id={id}
            type="number"
            min={0}
            value={current.minimumFreeSpaceMb}
            onChange={(e) => setDraft({ ...current, minimumFreeSpaceMb: number(e.target.value) })}
          />
        )}
      </FormGroup>
      <FormGroup
        label={t('Recycling Bin')}
        help={t(
          'Files go here when deleted or replaced instead of being permanently deleted. Leave empty to delete them. The folder must exist and be outside your library.',
        )}
      >
        {(id) => (
          <TextInput
            id={id}
            value={current.recycleBin}
            placeholder="/data/recycle"
            onChange={(e) => setDraft({ ...current, recycleBin: e.target.value })}
          />
        )}
      </FormGroup>
      <FormGroup
        label={t('Recycling Bin Cleanup')}
        help={t(
          'Files in the recycle bin older than the selected number of days will be cleaned up automatically. Set to 0 to disable automatic cleanup.',
        )}
      >
        {(id) => (
          <TextInput
            id={id}
            type="number"
            min={0}
            value={current.recycleBinCleanupDays}
            onChange={(e) =>
              setDraft({ ...current, recycleBinCleanupDays: number(e.target.value) })
            }
          />
        )}
      </FormGroup>
      <FormGroup
        label={t('Propers and Repacks')}
        help={t(
          'Replaces a book from the last seven days when a corrected version (PROPER, REPACK) of the same format appears. The profile must allow upgrades.',
        )}
      >
        {() => (
          <CheckInput
            label={t('Upgrade automatically')}
            checked={current.upgradePropers}
            onChange={(e) => setDraft({ ...current, upgradePropers: e.target.checked })}
          />
        )}
      </FormGroup>
      <FormGroup
        label={t('Import Extra Files')}
        help={t(
          'File types to import together with a book, separated by commas. Leave empty to import none. Extra files stay on disk when the book is deleted.',
        )}
      >
        {(id) => (
          <TextInput
            id={id}
            value={current.extraFileExtensions}
            placeholder="cue, pdf, jpg"
            onChange={(e) => setDraft({ ...current, extraFileExtensions: e.target.value })}
          />
        )}
      </FormGroup>
      <FormGroup
        label={t('Metadata Files')}
        help={t(
          'For Audiobookshelf, Calibre and other readers. Books you already have get theirs at the next disk scan. Files that Pagearr did not write are never changed.',
        )}
      >
        {() => (
          <CheckInput
            label={t('Write metadata.opf and cover next to the files')}
            checked={current.writeMetadata}
            onChange={(e) => setDraft({ ...current, writeMetadata: e.target.checked })}
          />
        )}
      </FormGroup>
      <FormGroup
        label={t('Folder Permissions')}
        help={t(
          'Linux only. Set on folders and files Pagearr creates, for example 775. Files get the same without execute (664). Leave empty to use the default. Hardlinked files change in the download folder too.',
        )}
      >
        {(id) => (
          <TextInput
            id={id}
            value={current.chmodFolder}
            placeholder="775"
            onChange={(e) => setDraft({ ...current, chmodFolder: e.target.value })}
          />
        )}
      </FormGroup>
      <div className={styles.buttons}>
        <Button
          variant="primary"
          disabled={!draft}
          busy={save.isPending}
          onClick={() => save.mutate()}
        >
          {t('Save Changes')}
        </Button>
      </div>
    </Section>
  )
}

function AddFolderModal({
  title,
  endpoint,
  queryKey,
  types,
  placeholder = '/data/media/',
  onClose,
}: {
  title: string
  endpoint: string
  queryKey: string
  types: MediaType[]
  placeholder?: string
  onClose: () => void
}) {
  const [path, setPath] = useState('')
  const [mediaType, setMediaType] = useState<MediaType>('book')
  const client = useQueryClient()
  const listing = useQuery({
    queryKey: ['filesystem', path],
    queryFn: () => api<FileSystem>(`/filesystem?path=${encodeURIComponent(path)}`),
    retry: false,
  })
  const add = useMutation({
    mutationFn: () => post(endpoint, { path, mediaType }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: [queryKey] })
      onClose()
    },
  })

  return (
    <Modal
      title={title}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button
            variant="primary"
            disabled={!path}
            busy={add.isPending}
            onClick={() => add.mutate()}
          >
            {t('Add')}
          </Button>
        </>
      }
    >
      {add.error && <Alert kind="danger">{add.error.message}</Alert>}
      <FormGroup label={t('Media')}>
        {(id) => (
          <SelectInput
            id={id}
            value={mediaType}
            onChange={(e) => setMediaType(e.target.value as MediaType)}
          >
            {types.map((type) => (
              <option key={type} value={type}>
                {mediaLabels[type]}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label={t('Path')}>
        {(id) => (
          <TextInput
            id={id}
            value={path}
            placeholder={`${placeholder}${mediaType === 'book' ? 'books' : mediaType === 'audiobook' ? 'audiobooks' : 'podcasts'}`}
            onChange={(e) => setPath(e.target.value)}
          />
        )}
      </FormGroup>
      <div className={styles.browser}>
        {listing.data?.parent != null && (
          <button type="button" onClick={() => setPath(listing.data?.parent ?? '')}>
            <FolderUp size={16} /> ..
          </button>
        )}
        {listing.data?.directories.map((d) => (
          <button key={d.path} type="button" onClick={() => setPath(d.path)}>
            <Folder size={16} /> {d.name}
          </button>
        ))}
        {listing.error && (
          <div className={styles.browserHint}>{t('Type a folder path, or pick one above.')}</div>
        )}
      </div>
    </Modal>
  )
}
