import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Folder, FolderUp, Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { api, del, post, put } from '../../api/client'
import type { MediaType, RootFolder } from '../../api/types'
import { Alert } from '../../components/Alert'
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
                  onClick={() => {
                    if (confirm(`Remove ${f.path} from Pagearr? Files are not deleted.`))
                      remove.mutate(f.id)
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
      <FileManagementSection />
      {adding && <AddRootFolderModal onClose={() => setAdding(false)} />}
    </Page>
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

function AddRootFolderModal({ onClose }: { onClose: () => void }) {
  const [path, setPath] = useState('')
  const [mediaType, setMediaType] = useState<MediaType>('book')
  const client = useQueryClient()
  const listing = useQuery({
    queryKey: ['filesystem', path],
    queryFn: () => api<FileSystem>(`/filesystem?path=${encodeURIComponent(path)}`),
    retry: false,
  })
  const add = useMutation({
    mutationFn: () => post('/rootfolder', { path, mediaType }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ['rootfolders'] })
      onClose()
    },
  })

  return (
    <Modal
      title="Add Root Folder"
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
            {(Object.keys(mediaLabels) as MediaType[]).map((type) => (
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
            placeholder={`/data/media/${mediaType === 'book' ? 'books' : mediaType === 'audiobook' ? 'audiobooks' : 'podcasts'}`}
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
