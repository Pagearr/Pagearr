import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Folder, FolderUp, Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api, del, post, put } from '../../api/client'
import type { MediaType, RootFolder, WatchFolder } from '../../api/types'
import { Alert } from '../../components/Alert'
import { confirmAction } from '../../components/confirmAction'
import { Button } from '../../components/Button'
import { FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page, Section } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { formatBytes } from '../../utils/format'
import { useRootFolders } from '../podcasts/usePodcasts'
import styles from './Settings.module.css'

type MediaManagement = { minimumFreeSpaceMb: number }
type FileSystem = { parent: string | null; directories: { name: string; path: string }[] }

const mediaLabels: Record<MediaType, string> = {
  book: 'Books',
  audiobook: 'Audiobooks',
  podcast: 'Podcasts',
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
    <Page title="Media Management">
      <Section legend="Root Folders">
        <p className={styles.intro}>
          Folders where Pagearr stores your library. In Docker, use the path inside the container
          (for example <code>/data/media/books</code>), not the path on the host.
        </p>
        {remove.error && <Alert kind="danger">{remove.error.message}</Alert>}
        <Table columns={['Path', 'Media', 'Free Space', 'Total Space', '']}>
          {folders.data?.map((f: RootFolder) => (
            <tr key={f.id}>
              <Cell>
                {f.path} {!f.accessible && <Label kind="danger">Missing</Label>}
              </Cell>
              <Cell>{mediaLabels[f.mediaType]}</Cell>
              <Cell>{formatBytes(f.freeSpace)}</Cell>
              <Cell>{formatBytes(f.totalSpace)}</Cell>
              <Cell>
                <IconButton
                  title="Remove root folder"
                  onClick={async () => {
                    const ok = await confirmAction({
                      title: 'Remove Root Folder',
                      message: `Remove ${f.path} from Pagearr? Files are not deleted.`,
                      confirmLabel: 'Remove',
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
            Add Root Folder
          </Button>
        </div>
      </Section>
      <WatchFoldersSection onAdd={() => setAddingWatch(true)} />
      <FileManagementSection />
      {adding && (
        <AddFolderModal
          title="Add Root Folder"
          endpoint="/rootfolder"
          queryKey="rootfolders"
          types={['book', 'audiobook', 'podcast']}
          onClose={() => setAdding(false)}
        />
      )}
      {addingWatch && (
        <AddFolderModal
          title="Add Watched Folder"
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
    <Section legend="Watched Folders">
      <p className={styles.intro}>
        Pagearr imports books and audiobooks that appear here, for example from a browser download
        or another tool. Each file or folder is matched against your library by name (
        <code>Author - Title</code> or <code>Author/Title</code>); files are hardlinked or copied,
        never moved. Items it cannot match wait under Activity &gt; Queue. Downloads are only
        touched once nothing in them changed for a minute.
      </p>
      {remove.error && <Alert kind="danger">{remove.error.message}</Alert>}
      {folders.error && <Alert kind="danger">{folders.error.message}</Alert>}
      {!!folders.data?.length && (
        <Table columns={['Path', 'Media', '']}>
          {folders.data.map((f) => (
            <tr key={f.id}>
              <Cell>
                {f.path} {!f.accessible && <Label kind="danger">Missing</Label>}
              </Cell>
              <Cell>{mediaLabels[f.mediaType]}</Cell>
              <Cell>
                <IconButton
                  title="Stop watching"
                  onClick={async () => {
                    const ok = await confirmAction({
                      title: 'Remove Watched Folder',
                      message: `Stop watching ${f.path}? Files are not deleted.`,
                      confirmLabel: 'Remove',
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
          Add Watched Folder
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
  const [value, setValue] = useState<number | null>(null)
  const client = useQueryClient()
  const save = useMutation({
    mutationFn: () => put('/config/mediamanagement', { minimumFreeSpaceMb: value }),
    onSuccess: () => {
      setValue(null)
      void client.invalidateQueries({ queryKey: ['config', 'mediamanagement'] })
    },
  })
  const current = value ?? config.data?.minimumFreeSpaceMb ?? ''

  return (
    <Section legend="File Management">
      {save.error && <Alert kind="danger">{save.error.message}</Alert>}
      <FormGroup
        label="Minimum Free Space"
        help="Downloads stop when a root folder would have less free space than this (MB)."
      >
        {(id) => (
          <TextInput
            id={id}
            type="number"
            min={0}
            value={current}
            onChange={(e) => setValue(Math.max(0, Number(e.target.value)))}
          />
        )}
      </FormGroup>
      <div className={styles.buttons}>
        <Button
          variant="primary"
          disabled={value === null}
          busy={save.isPending}
          onClick={() => save.mutate()}
        >
          Save Changes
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
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            disabled={!path}
            busy={add.isPending}
            onClick={() => add.mutate()}
          >
            Add
          </Button>
        </>
      }
    >
      {add.error && <Alert kind="danger">{add.error.message}</Alert>}
      <FormGroup label="Media">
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
      <FormGroup label="Path">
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
          <div className={styles.browserHint}>Type a folder path, or pick one above.</div>
        )}
      </div>
    </Modal>
  )
}
