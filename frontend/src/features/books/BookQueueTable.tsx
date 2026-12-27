import { useMutation, useQueryClient } from '@tanstack/react-query'
import { FolderInput, Pause, Play, RotateCcw, X } from 'lucide-react'
import { useState } from 'react'
import { ApiError, del, post } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { IconButton, Label } from '../../components/Table'
import { ManualImportModal } from '../activity/ManualImportModal'
import type { BookQueueItem } from './bookTypes'
import { queueStatus } from './bookUtils'
import { bookQueueKey } from './useBooks'
import styles from './Books.module.css'
import { t, ts, tx } from '../../i18n'

export function QueueStatus({ item }: { item: BookQueueItem }) {
  const [label, kind] = queueStatus[item.status]
  const showMessage = item.message && (kind === 'danger' || item.status === 'warning')
  return (
    <>
      <Label kind={kind}>{label}</Label>
      {showMessage && <div className={styles.errorText}>{ts(item.message!)}</div>}
    </>
  )
}

/** Pause/resume, retry, manual import and remove, like the actions column of Sonarr's queue. */
export function BookQueueActions({ item }: { item: BookQueueItem }) {
  const client = useQueryClient()
  const [removing, setRemoving] = useState(false)
  const [importing, setImporting] = useState(false)
  const refresh = () => void client.invalidateQueries({ queryKey: bookQueueKey })
  const action = useMutation({
    mutationFn: (name: 'pause' | 'resume' | 'retry') => post(`/queue/book/${item.id}/${name}`),
    onSettled: refresh,
  })
  const paused = item.status === 'paused'
  const blocked = item.status === 'importBlocked'

  return (
    <>
      {item.canPause && (
        <IconButton
          title={paused ? t('Resume') : t('Pause')}
          disabled={action.isPending}
          onClick={() => action.mutate(paused ? 'resume' : 'pause')}
        >
          {paused ? <Play size={16} /> : <Pause size={16} />}
        </IconButton>
      )}
      {blocked && (
        <IconButton
          title={t('Retry import')}
          disabled={action.isPending}
          onClick={() => action.mutate('retry')}
        >
          <RotateCcw size={16} />
        </IconButton>
      )}
      {(blocked || item.status === 'completed') && (
        <IconButton title={t('Manual import')} onClick={() => setImporting(true)}>
          <FolderInput size={16} />
        </IconButton>
      )}
      <IconButton title={t('Remove')} onClick={() => setRemoving(true)}>
        <X size={16} />
      </IconButton>
      {action.error && (
        <div className={styles.errorText}>
          {action.error instanceof ApiError ? action.error.message : t('Action failed.')}
        </div>
      )}
      {removing && <RemoveModal item={item} onClose={() => setRemoving(false)} />}
      {importing && (
        <ManualImportModal
          title={t('Manual import - {name}', { name: item.title })}
          filesUrl={`/queue/book/${item.id}/import`}
          importUrl={`/queue/book/${item.id}/import`}
          mediaType={item.mediaType}
          bookId={item.bookId}
          onClose={() => setImporting(false)}
          onImported={refresh}
        />
      )}
    </>
  )
}

function RemoveModal({ item, onClose }: { item: BookQueueItem; onClose: () => void }) {
  const [removeFromClient, setRemoveFromClient] = useState(true)
  const [blocklist, setBlocklist] = useState(false)
  const client = useQueryClient()
  const remove = useMutation({
    mutationFn: () =>
      del(`/queue/book/${item.id}?removeFromClient=${removeFromClient}&blocklist=${blocklist}`),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: bookQueueKey })
      onClose()
    },
  })

  return (
    <Modal
      title={t('Remove from queue')}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button variant="danger" busy={remove.isPending} onClick={() => remove.mutate()}>
            {t('Remove')}
          </Button>
        </>
      }
    >
      {remove.error && (
        <Alert kind="danger">
          {remove.error instanceof ApiError ? remove.error.message : t('Could not remove.')}
        </Alert>
      )}
      <p>{tx('Remove {name} from the queue?', { name: <strong>{item.title}</strong> })}</p>
      <CheckInput
        label={t('Remove from download client')}
        checked={removeFromClient}
        onChange={(e) => setRemoveFromClient(e.target.checked)}
      />
      <CheckInput
        label={t('Blocklist release')}
        checked={blocklist}
        onChange={(e) => setBlocklist(e.target.checked)}
      />
    </Modal>
  )
}
