import type { ReactNode } from 'react'
import styles from './Alert.module.css'

export function Alert({
  kind = 'info',
  children,
}: {
  kind?: 'info' | 'warning' | 'danger' | 'success'
  children: ReactNode
}) {
  return (
    <div
      className={`${styles.alert} ${styles[kind]}`}
      role={kind === 'danger' ? 'alert' : 'status'}
    >
      {children}
    </div>
  )
}
