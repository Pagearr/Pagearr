import type { ReactNode, TdHTMLAttributes } from 'react'
import styles from './Table.module.css'

/** Arr-style table: header row, hoverable body rows. */
export function Table({ columns, children }: { columns: ReactNode[]; children: ReactNode }) {
  return (
    <div className={styles.wrapper}>
      <table className={styles.table}>
        <thead>
          <tr>
            {columns.map((c, i) => (
              <th key={i}>{c}</th>
            ))}
          </tr>
        </thead>
        <tbody>{children}</tbody>
      </table>
    </div>
  )
}

export function Cell({ className, ...props }: TdHTMLAttributes<HTMLTableCellElement>) {
  return <td className={[styles.cell, className].filter(Boolean).join(' ')} {...props} />
}

export function Label({
  kind = 'default',
  children,
}: {
  kind?: 'default' | 'primary' | 'success' | 'warning' | 'danger'
  children: ReactNode
}) {
  return <span className={`${styles.label} ${styles[kind]}`}>{children}</span>
}

export function IconButton({
  title,
  onClick,
  children,
  disabled,
}: {
  title: string
  onClick: () => void
  children: ReactNode
  disabled?: boolean
}) {
  return (
    <button
      type="button"
      className={styles.iconButton}
      title={title}
      aria-label={title}
      onClick={onClick}
      disabled={disabled}
    >
      {children}
    </button>
  )
}

export function ProgressBar({ value, max }: { value: number; max: number | null }) {
  const percent = max ? Math.min(100, (value / max) * 100) : 0
  return (
    <div className={styles.progress} role="progressbar" aria-valuenow={Math.round(percent)}>
      <div className={styles.progressBar} style={{ width: `${percent}%` }} />
    </div>
  )
}
