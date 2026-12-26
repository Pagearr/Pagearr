import type { ReactNode } from 'react'
import { useEffect, useState } from 'react'
import { ArrowDown, ArrowUp, Check } from 'lucide-react'
import styles from './Page.module.css'

/** A page: optional toolbar on top (actions left, view options right), scrolling content below. */
export function Page({
  title,
  toolbar,
  toolbarRight,
  hero,
  children,
  hideTitle,
}: {
  title: string
  toolbar?: ReactNode
  toolbarRight?: ReactNode
  /** Full-width header of a detail page; it shows the title itself. */
  hero?: ReactNode
  /** For pages that show the title in their own header. */
  hideTitle?: boolean
  children: ReactNode
}) {
  useEffect(() => {
    document.title = `${title} - Pagearr`
  }, [title])

  return (
    <div className={styles.page}>
      {(toolbar || toolbarRight) && (
        <div className={styles.toolbar}>
          {toolbar}
          {toolbarRight && (
            <>
              <div className={styles.spacer} />
              {toolbarRight}
            </>
          )}
        </div>
      )}
      <div className={styles.scroller}>
        {hero}
        <div className={styles.content}>
          {!hideTitle && !hero && <h1 className={styles.title}>{title}</h1>}
          {children}
        </div>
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

export function ToolbarSeparator() {
  return <div className={styles.separator} />
}

type MenuOption<T extends string> = { value: T; label: string }

/** Sonarr's View, Sort and Filter menus. */
export function ToolbarMenu<T extends string>({
  icon,
  label,
  options,
  value,
  onSelect,
  descending,
  indicator,
}: {
  icon: ReactNode
  label: string
  options: MenuOption<T>[]
  value: T
  onSelect: (value: T) => void
  /** Set for sort menus: shows the direction instead of a check mark. */
  descending?: boolean
  indicator?: boolean
}) {
  const [open, setOpen] = useState(false)
  const mark =
    descending === undefined ? (
      <Check size={16} />
    ) : descending ? (
      <ArrowDown size={16} />
    ) : (
      <ArrowUp size={16} />
    )
  return (
    <div
      className={styles.menu}
      onBlur={(e) => {
        if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false)
      }}
      onKeyDown={(e) => {
        if (e.key === 'Escape') setOpen(false)
      }}
    >
      <button
        type="button"
        className={styles.toolbarButton}
        aria-haspopup="menu"
        aria-expanded={open}
        onClick={() => setOpen((o) => !o)}
      >
        <span className={styles.menuIcon}>
          {icon}
          {indicator && <span className={styles.indicator} />}
        </span>
        <span>{label}</span>
      </button>
      {open && (
        <div className={styles.menuContent} role="menu">
          {options.map((o) => (
            <button
              key={o.value}
              type="button"
              role="menuitemradio"
              aria-checked={o.value === value}
              className={styles.menuItem}
              onClick={() => {
                onSelect(o.value)
                setOpen(false)
              }}
            >
              {o.label}
              {o.value === value && mark}
            </button>
          ))}
        </div>
      )}
    </div>
  )
}

/** Sonarr's FieldSet: heading above a card. `plain` leaves out the card, for grids and tables. */
export function Section({
  legend,
  plain,
  children,
}: {
  legend?: string
  plain?: boolean
  children: ReactNode
}) {
  return (
    <section className={styles.section}>
      {legend && <h2 className={styles.legend}>{legend}</h2>}
      {plain ? children : <div className={styles.fieldSet}>{children}</div>}
    </section>
  )
}
