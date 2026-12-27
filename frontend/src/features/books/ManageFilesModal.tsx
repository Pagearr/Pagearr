import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { del, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { confirmAction } from '../../components/confirmAction'
import { CheckInput, FormGroup, SelectInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Cell, Table } from '../../components/Table'
import { formatBytes } from '../../utils/format'
import type { Book } from './bookTypes'
import { booksKey, useBookFiles, useBooks } from './useBooks'
import { t, tn } from '../../i18n'

/** Deletes several files at once, or moves them to the book they really belong to (Sonarr: Manage Episodes). */
export function ManageFilesModal({ book, onClose }: { book: Book; onClose: () => void }) {
  const files = useBookFiles(book.id)
  const books = useBooks(book.mediaType)
  const client = useQueryClient()
  const [selected, setSelected] = useState<ReadonlySet<number>>(new Set())
  const [target, setTarget] = useState('')
  // Files can disappear while the dialog is open.
  const ids = files.data?.filter((f) => selected.has(f.id)).map((f) => f.id) ?? []
  const all = !!files.data?.length && ids.length === files.data.length
  const options = {
    onSuccess: () => setSelected(new Set()),
    onSettled: () => client.invalidateQueries({ queryKey: booksKey }),
  }
  const remove = useMutation({
    mutationFn: async () => {
      for (const id of ids) await del(`/bookfile/${id}`)
    },
    ...options,
  })
  const move = useMutation({
    mutationFn: () =>
      put('/bookfile/move', {
        fromBookId: book.id,
        toBookId: Number(target),
        bookFileIds: ids,
      }),
    ...options,
  })
  const busy = remove.isPending || move.isPending
  const error = files.error ?? books.error ?? remove.error ?? move.error
  const label = ids.length === 1 ? '1 file' : tn('{count} file', '{count} files', ids.length)

  return (
    <Modal
      title={t('Manage Files - {name}', { name: book.title })}
      wide
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Close')}</Button>
          <Button
            variant="danger"
            disabled={!ids.length || busy}
            busy={remove.isPending}
            onClick={async () => {
              const ok = await confirmAction({
                title: t('Delete Files'),
                message: t('Delete {name} from disk?', { name: label }),
                confirmLabel: t('Delete'),
                danger: true,
              })
              if (ok) remove.mutate()
            }}
          >
            {t('Delete Selected')}
          </Button>
          <Button
            variant="primary"
            disabled={!ids.length || !target || busy}
            busy={move.isPending}
            onClick={() => move.mutate()}
          >
            {t('Move Selected')}
          </Button>
        </>
      }
    >
      {error && <Alert kind="danger">{error.message}</Alert>}
      {files.data?.length === 0 && <Alert kind="info">{t('This book has no files.')}</Alert>}
      {!!files.data?.length && (
        <>
          <CheckInput
            label={ids.length ? t('{name} selected', { name: label }) : t('Select all')}
            checked={all}
            onChange={() => setSelected(new Set(all ? [] : files.data.map((f) => f.id)))}
          />
          <Table columns={['', t('File'), t('Format'), t('Size')]}>
            {files.data.map((f) => {
              const name = f.path.startsWith(book.path)
                ? f.path.slice(book.path.length + 1)
                : f.path
              return (
                <tr key={f.id}>
                  <Cell>
                    <input
                      type="checkbox"
                      aria-label={t('Select {name}', { name })}
                      checked={selected.has(f.id)}
                      onChange={() => {
                        const next = new Set(selected)
                        if (!next.delete(f.id)) next.add(f.id)
                        setSelected(next)
                      }}
                    />
                  </Cell>
                  <Cell>{name}</Cell>
                  <Cell>{f.format?.toUpperCase() ?? '-'}</Cell>
                  <Cell>{formatBytes(f.size)}</Cell>
                </tr>
              )
            })}
          </Table>
          <FormGroup
            label={t('Move To')}
            help={t('The files are moved to the folder of this book and follow its naming.')}
          >
            {(id) => (
              <SelectInput id={id} value={target} onChange={(e) => setTarget(e.target.value)}>
                <option value="">{t('Choose a book')}</option>
                {books.data
                  ?.filter((b) => b.id !== book.id)
                  .map((b) => (
                    <option key={b.id} value={b.id}>
                      {b.authorName} - {b.title}
                    </option>
                  ))}
              </SelectInput>
            )}
          </FormGroup>
        </>
      )}
    </Modal>
  )
}
