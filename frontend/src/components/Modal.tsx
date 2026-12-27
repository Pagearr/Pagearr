import type { ReactNode } from 'react'
import { useEffect, useRef } from 'react'
import { X } from 'lucide-react'
import styles from './Modal.module.css'
import { t } from '../i18n'

/** Arr-style modal on the native dialog element (focus trap and Escape for free). */
export function Modal({
  title,
  onClose,
  children,
  footer,
  wide,
  size,
}: {
  title: string
  onClose: () => void
  children: ReactNode
  footer?: ReactNode
  wide?: boolean
  size?: 'small'
}) {
  const ref = useRef<HTMLDialogElement>(null)

  useEffect(() => {
    const dialog = ref.current
    if (dialog && !dialog.open) dialog.showModal?.()
  }, [])

  return (
    <dialog
      ref={ref}
      className={`${styles.modal} ${wide ? styles.wide : ''} ${size ? styles[size] : ''}`}
      onClose={onClose}
      onCancel={onClose}
      aria-label={title}
    >
      <div className={styles.header}>
        <h2>{title}</h2>
        <button type="button" className={styles.close} onClick={onClose} aria-label={t('Close')}>
          <X size={18} />
        </button>
      </div>
      <div className={styles.body}>{children}</div>
      {footer && <div className={styles.footer}>{footer}</div>}
    </dialog>
  )
}
