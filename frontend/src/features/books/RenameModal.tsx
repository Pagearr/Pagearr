import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef } from 'react'
import { api } from '../../api/client'
import { useCommand } from '../../app/useCommand'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { Modal } from '../../components/Modal'
import type { Book } from './bookTypes'
import { booksKey } from './useBooks'
import styles from './Books.module.css'
import { t } from '../../i18n'

type RenamePreview = { bookFileId: number; existingPath: string; newPath: string }

/** Path below the book's own folder. */
const short = (path: string, folder: string) =>
  path.startsWith(folder) ? path.slice(folder.length + 1) : path

/** Shows old and new names before anything is renamed (Sonarr: Organize & Rename). */
export function RenameModal({ book, onClose }: { book: Book; onClose: () => void }) {
  const preview = useQuery({
    queryKey: [...booksKey, 'rename', book.id],
    queryFn: () => api<RenamePreview[]>(`/rename?bookId=${book.id}`),
    gcTime: 0,
  })
  const rename = useCommand('RenameFiles', [booksKey])
  const started = useRef(false)

  useEffect(() => {
    if (started.current && !rename.running && !rename.error) onClose()
    started.current = rename.running
  }, [rename.running, rename.error, onClose])

  return (
    <Modal
      title={t('Preview Rename - {name}', { name: book.title })}
      wide
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button
            variant="primary"
            disabled={!preview.data?.length}
            busy={rename.running}
            onClick={() => rename.run(book.id)}
          >
            {t('Rename')}
          </Button>
        </>
      }
    >
      {(preview.error ?? rename.error) && (
        <Alert kind="danger">{(preview.error ?? rename.error)?.message}</Alert>
      )}
      {preview.data?.length === 0 && (
        <Alert kind="info">
          {t(
            'Nothing to rename: the files already follow the naming format, or renaming is off under Settings > Media Management.',
          )}
        </Alert>
      )}
      {preview.data?.map((p) => (
        <div key={p.bookFileId} className={styles.rename}>
          <del>{short(p.existingPath, book.path)}</del>
          <ins>{short(p.newPath, book.path)}</ins>
        </div>
      ))}
    </Modal>
  )
}
