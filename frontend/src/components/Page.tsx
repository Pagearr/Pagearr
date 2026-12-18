import type { ReactNode } from 'react'
import { useEffect } from 'react'
import styles from './Page.module.css'

/** A page: optional Arr-style toolbar on top, scrolling content below. */
export function Page({
  title,
  toolbar,
  children,
  hideTitle,
}: {
  title: string
  toolbar?: ReactNode
  /** For pages that show the title in their own header. */
  hideTitle?: boolean
  children: ReactNode
}) {
  useEffect(() => {
    document.title = `${title} - Pagearr`
  }, [title])

  return (
    <div className={styles.page}>
      {toolbar && <div className={styles.toolbar}>{toolbar}</div>}
      <div className={styles.content}>
        {!hideTitle && <h1 className={styles.title}>{title}</h1>}
        {children}
      </div>
    </div>
  )
}

export function ToolbarButton({
  icon,
  label,
  onClick,
  disabled,
}: {
  icon: ReactNode
  label: string
  onClick?: () => void
  disabled?: boolean
}) {
  return (
    <button type="button" className={styles.toolbarButton} onClick={onClick} disabled={disabled}>
      {icon}
      <span>{label}</span>
    </button>
  )
}

export function Section({ legend, children }: { legend: string; children: ReactNode }) {
  return (
    <section className={styles.section}>
      <h2 className={styles.legend}>{legend}</h2>
      {children}
    </section>
  )
}
