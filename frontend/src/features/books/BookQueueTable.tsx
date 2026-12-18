import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Download, X } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { ApiError, del } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { CheckInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Cell, IconButton, Label, ProgressBar, Table } from '../../components/Table'
import type { BookQueueItem } from './bookTypes'
import { mediaLabels, queueStatus } from './bookUtils'
import { bookQueueKey, useBookQueue } from './useBooks'
import styles from './Books.module.css'

export function BookQueueTable() {
  const queue = useBookQueue(3000)
  const [removing, setRemoving] = useState<BookQueueItem | null>(null)

  return (
    <>
      {queue.error && <Alert kind="danger">{queue.error.message}</Alert>}
      {queue.data?.length === 0 && (
        <EmptyState icon={<Download size={28} />} title="No book downloads" />
      )}
      {!!queue.data?.length && (
        <Table columns={['Book', 'Release', 'Protocol', 'Client', 'Status', 'Progress', '']}>
          {queue.data.map((q) => (
            <tr key={q.id}>
              <Cell>
                <Link to={`${mediaLabels[q.mediaType].route}/${q.bookId}`}>{q.bookTitle}</Link>
                <div className={styles.muted}>{q.authorName}</div>
              </Cell>
              <Cell>{q.title}</Cell>
              <Cell>
                <Label>{q.protocol}</Label>
              </Cell>
              <Cell>{q.client}</Cell>
              <Cell>
                <QueueStatus item={q} />
              </Cell>
              <Cell>
                <ProgressBar value={q.size - q.remaining} max={q.size} />
              </Cell>
              <Cell className={styles.actions}>
                <IconButton title="Remove" onClick={() => setRemoving(q)}>
                  <X size={16} />
                </IconButton>
              </Cell>
            </tr>
          ))}
        </Table>
      )}
      {removing && <RemoveModal item={removing} onClose={() => setRemoving(null)} />}
    </>
  )
}

export function QueueStatus({ item }: { item: BookQueueItem }) {
  const [label, kind] = queueStatus[item.status]
  const showMessage = item.message && (kind === 'danger' || item.status === 'warning')
  return (
    <>
      <Label kind={kind}>{label}</Label>
      {showMessage && <div className={styles.errorText}>{item.message}</div>}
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
      title="Remove from queue"
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="danger" busy={remove.isPending} onClick={() => remove.mutate()}>
            Remove
          </Button>
        </>
      }
    >
      {remove.error && (
        <Alert kind="danger">
          {remove.error instanceof ApiError ? remove.error.message : 'Could not remove.'}
        </Alert>
      )}
      <p>
        Remove <strong>{item.title}</strong> from the queue?
      </p>
      <CheckInput
        label="Remove from download client"
        checked={removeFromClient}
        onChange={(e) => setRemoveFromClient(e.target.checked)}
      />
      <CheckInput
        label="Blocklist release"
        checked={blocklist}
        onChange={(e) => setBlocklist(e.target.checked)}
      />
    </Modal>
  )
}
