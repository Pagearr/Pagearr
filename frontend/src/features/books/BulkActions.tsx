import { useMutation, useQueryClient } from '@tanstack/react-query'
import { FolderPen, Pencil, Search, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { post, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { confirmAction } from '../../components/confirmAction'
import { CheckInput, FormGroup, SelectInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { TagInput } from '../../components/TagInput'
import { tagsKey } from '../../components/useTags'
import type { BookMediaType } from './bookTypes'

import { booksKey, useBookProfiles } from './useBooks'
import { t, tn } from '../../i18n'

type Props = { mediaType: BookMediaType; ids: number[]; onDone: () => void }

const count = (n: number, mediaType: BookMediaType) =>
  mediaType === 'book'
    ? tn('{count} book', '{count} books', n)
    : tn('{count} audiobook', '{count} audiobooks', n)

/** Edit, rename, search and delete for the books selected in the library (Sonarr's series editor). */
export function BulkActions({ mediaType, ids, onDone }: Props) {
  const [dialog, setDialog] = useState<'edit' | 'delete' | null>(null)
  const client = useQueryClient()
  const run = useMutation({
    mutationFn: async (name: 'BookSearch' | 'RenameFiles') => {
      for (const itemId of ids) await post('/command', { name, itemId })
    },
    onSuccess: onDone,
    onSettled: () => client.invalidateQueries({ queryKey: booksKey }),
  })
  const none = ids.length === 0

  return (
    <>
      <Button icon={<Pencil size={14} />} disabled={none} onClick={() => setDialog('edit')}>
        {t('Edit')}
      </Button>
      <Button
        icon={<FolderPen size={14} />}
        disabled={none || run.isPending}
        onClick={async () => {
          const ok = await confirmAction({
            title: t('Rename Files'),
            message: t(
              'Rename the files of {items} to the naming format under Settings > Media Management?',
              { items: count(ids.length, mediaType) },
            ),
            confirmLabel: t('Rename'),
          })
          if (ok) run.mutate('RenameFiles')
        }}
      >
        {t('Rename Files')}
      </Button>
      <Button
        icon={<Search size={14} />}
        disabled={none || run.isPending}
        onClick={() => run.mutate('BookSearch')}
      >
        {t('Search')}
      </Button>
      <Button
        variant="danger"
        icon={<Trash2 size={14} />}
        disabled={none}
        onClick={() => setDialog('delete')}
      >
        {t('Delete')}
      </Button>
      {run.error && <Alert kind="danger">{run.error.message}</Alert>}
      {dialog === 'edit' && (
        <EditModal
          mediaType={mediaType}
          ids={ids}
          onDone={onDone}
          onClose={() => setDialog(null)}
        />
      )}
      {dialog === 'delete' && (
        <DeleteModal
          mediaType={mediaType}
          ids={ids}
          onDone={onDone}
          onClose={() => setDialog(null)}
        />
      )}
    </>
  )
}

function EditModal({ mediaType, ids, onDone, onClose }: Props & { onClose: () => void }) {
  const profiles = useBookProfiles(mediaType)
  const client = useQueryClient()
  const [monitored, setMonitored] = useState('')
  const [profile, setProfile] = useState('')
  const [tags, setTags] = useState('')
  const [applyTags, setApplyTags] = useState('add')
  const save = useMutation({
    mutationFn: () =>
      put('/book/editor', {
        bookIds: ids,
        monitored: monitored === '' ? null : monitored === 'yes',
        qualityProfileId: profile === '' ? null : Number(profile),
        tags: tags.trim() || applyTags === 'replace' ? tags : null,
        applyTags,
      }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: booksKey })
      void client.invalidateQueries({ queryKey: tagsKey })
      onDone()
    },
  })

  return (
    <Modal
      title={t('Edit {name}', { name: count(ids.length, mediaType) })}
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
          <SelectInput id={id} value={monitored} onChange={(e) => setMonitored(e.target.value)}>
            <option value="">{t('No Change')}</option>
            <option value="yes">{t('Monitored')}</option>
            <option value="no">{t('Unmonitored')}</option>
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label={t('Quality Profile')}>
        {(id) => (
          <SelectInput id={id} value={profile} onChange={(e) => setProfile(e.target.value)}>
            <option value="">{t('No Change')}</option>
            {profiles.data?.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <TagInput value={tags} onChange={setTags} help={t('Used as chosen below.')} />
      <FormGroup label={t('Apply Tags')}>
        {(id) => (
          <SelectInput id={id} value={applyTags} onChange={(e) => setApplyTags(e.target.value)}>
            <option value="add">{t('Add')}</option>
            <option value="remove">{t('Remove')}</option>
            <option value="replace">{t('Replace')}</option>
          </SelectInput>
        )}
      </FormGroup>
    </Modal>
  )
}

function DeleteModal({ mediaType, ids, onDone, onClose }: Props & { onClose: () => void }) {
  const client = useQueryClient()
  const [deleteFiles, setDeleteFiles] = useState(false)
  const remove = useMutation({
    mutationFn: () => post('/book/editor/delete', { bookIds: ids, deleteFiles }),
    onSuccess: onDone,
    onSettled: () => client.invalidateQueries({ queryKey: booksKey }),
  })

  return (
    <Modal
      title={t('Delete {name}', { name: count(ids.length, mediaType) })}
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
      {remove.error && <Alert kind="danger">{remove.error.message}</Alert>}
      <p>
        {deleteFiles
          ? t(
              'They are removed from Pagearr and their files are deleted from disk, or moved to the recycle bin if you use one.',
            )
          : t('They are removed from Pagearr. The files stay on disk.')}
      </p>
      <CheckInput
        label={t('Delete the files too')}
        checked={deleteFiles}
        onChange={(e) => setDeleteFiles(e.target.checked)}
      />
    </Modal>
  )
}
