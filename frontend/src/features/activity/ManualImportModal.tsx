import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, ApiError, post } from '../../api/client'
import type { ImportFile } from '../../api/types'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { FormGroup, SelectInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Cell, Table } from '../../components/Table'
import type { BookMediaType } from '../books/bookTypes'
import { booksKey, useBooks } from '../books/useBooks'
import { formatBytes } from '../../utils/format'
import { defaultSelection } from './importSelection'
import { t, tn } from '../../i18n'

/**
 * Sonarr-style manual import: pick the book and the files when automatic import could not decide.
 * Used for blocked downloads in the queue and for unmatched items in watched folders.
 */
export function ManualImportModal({
  title,
  filesUrl,
  importUrl,
  mediaType,
  bookId,
  onClose,
  onImported,
}: {
  title: string
  /** Returns the files, either as a list or as { files }. */
  filesUrl: string
  importUrl: string
  mediaType: BookMediaType
  bookId: number | null
  onClose: () => void
  onImported: () => void
}) {
  const client = useQueryClient()
  const books = useBooks(mediaType)
  const [target, setTarget] = useState<number | null>(bookId)
  const [selected, setSelected] = useState<Set<string> | null>(null)
  const files = useQuery({
    queryKey: ['manual-import', filesUrl],
    queryFn: async () => {
      const result = await api<ImportFile[] | { files: ImportFile[] }>(filesUrl)
      return Array.isArray(result) ? result : result.files
    },
  })
  const chosen = selected ?? defaultSelection(files.data ?? [], mediaType)
  const save = useMutation({
    mutationFn: () => post(importUrl, { bookId: target, paths: [...chosen] }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: booksKey })
      onImported()
      onClose()
    },
  })

  const toggle = (path: string) => {
    const next = new Set(chosen)
    if (next.has(path)) next.delete(path)
    else next.add(path)
    setSelected(next)
  }

  return (
    <Modal
      title={title}
      wide
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button
            variant="primary"
            busy={save.isPending}
            disabled={!target || chosen.size === 0}
            onClick={() => save.mutate()}
          >
            {chosen.size > 0
              ? tn('Import {count} file', 'Import {count} files', chosen.size)
              : t('Import')}
          </Button>
        </>
      }
    >
      {(files.error ?? save.error) && (
        <Alert kind="danger">
          {(files.error ?? save.error) instanceof ApiError
            ? (files.error ?? save.error)!.message
            : t('Something went wrong.')}
        </Alert>
      )}
      <FormGroup
        label={mediaType === 'audiobook' ? t('Audiobook') : t('Book')}
        help={t(
          "The files are renamed and placed in this book's folder. Files already there are replaced.",
        )}
      >
        {(id) => (
          <SelectInput
            id={id}
            value={target ?? ''}
            onChange={(e) => setTarget(e.target.value ? Number(e.target.value) : null)}
          >
            <option value="">{t('Choose…')}</option>
            {books.data?.map((b) => (
              <option key={b.id} value={b.id}>
                {b.authorName} - {b.title}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      {files.data?.length === 0 && (
        <Alert kind="warning">
          {mediaType === 'audiobook' ? t('No audio files found.') : t('No ebook files found.')}
        </Alert>
      )}
      {!!files.data?.length && (
        <Table columns={['', t('File'), t('Format'), t('Size')]}>
          {files.data.map((f) => (
            <tr key={f.path}>
              <Cell>
                <input
                  type="checkbox"
                  aria-label={t('Import {name}', { name: f.relativePath })}
                  checked={chosen.has(f.path)}
                  onChange={() => toggle(f.path)}
                />
              </Cell>
              <Cell title={f.path}>{f.relativePath}</Cell>
              <Cell>{f.format.toUpperCase()}</Cell>
              <Cell>{formatBytes(f.size)}</Cell>
            </tr>
          ))}
        </Table>
      )}
      {mediaType === 'book' && chosen.size > 1 && (
        <p>{t('Only the largest of the chosen files is kept for an ebook.')}</p>
      )}
    </Modal>
  )
}
