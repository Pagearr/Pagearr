import { useEffect, useState } from 'react'
import { Button } from './Button'
import { setConfirmHost, type PendingConfirm } from './confirmAction'
import { Modal } from './Modal'
import styles from './Modal.module.css'
import { t } from '../i18n'

/** Shows the dialogs asked for with confirmAction; one per page. */
export function ConfirmHost() {
  const [pending, setPending] = useState<PendingConfirm | null>(null)
  useEffect(() => {
    setConfirmHost(setPending)
    return () => setConfirmHost(null)
  }, [])
  if (!pending) return null

  const answer = (ok: boolean) => {
    setPending(null)
    pending.resolve(ok)
  }
  return (
    <Modal
      title={pending.title}
      size="small"
      onClose={() => answer(false)}
      footer={
        <>
          <Button onClick={() => answer(false)}>{t('Cancel')}</Button>
          <Button variant={pending.danger ? 'danger' : 'primary'} onClick={() => answer(true)}>
            {pending.confirmLabel}
          </Button>
        </>
      }
    >
      <p className={styles.message}>{pending.message}</p>
    </Modal>
  )
}
