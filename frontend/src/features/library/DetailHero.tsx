import { Bookmark, type LucideIcon } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { LibraryCover } from './LibraryPage'
import styles from './DetailHero.module.css'
import { t } from '../../i18n'

/** Sonarr's series header: poster, title and facts on a darkened backdrop. */
export function DetailHero({
  title,
  subtitle,
  cover,
  icon,
  square,
  monitored,
  onToggleMonitored,
  busy,
  facts,
  children,
}: {
  title: string
  subtitle?: ReactNode
  cover: string
  icon: LucideIcon
  square?: boolean
  monitored: boolean
  onToggleMonitored: () => void
  busy?: boolean
  facts: (string | number | null | undefined | false)[]
  /** HeroChip elements. */
  children: ReactNode
}) {
  const toggleTitle = monitored
    ? t('Monitored, click to unmonitor')
    : t('Unmonitored, click to monitor')
  return (
    <div className={styles.hero}>
      <div className={styles.backdrop} style={{ backgroundImage: `url("${cover}")` }} />
      <div className={styles.overlay} />
      <div className={styles.content}>
        <div className={styles.poster}>
          <LibraryCover src={cover} title={title} icon={icon} square={square} />
        </div>
        <div className={styles.info}>
          <div className={styles.titleRow}>
            <button
              type="button"
              className={styles.monitor}
              onClick={onToggleMonitored}
              disabled={busy}
              title={toggleTitle}
              aria-label={toggleTitle}
            >
              <Bookmark size={32} fill={monitored ? 'currentColor' : 'none'} />
            </button>
            <h1>{title}</h1>
          </div>
          {subtitle && <div className={styles.subtitle}>{subtitle}</div>}
          <div className={styles.facts}>
            {facts.filter(Boolean).map((f) => (
              <span key={String(f)}>{f}</span>
            ))}
          </div>
          <div className={styles.chips}>{children}</div>
        </div>
      </div>
    </div>
  )
}

export function HeroChip({
  icon: Icon,
  title,
  children,
}: {
  icon: LucideIcon
  title: string
  children: ReactNode
}) {
  return (
    <span className={styles.chip} title={title}>
      <Icon size={14} aria-label={title} />
      <span>{children}</span>
    </span>
  )
}

/** Long descriptions are cut after a few lines until opened. */
export function DetailOverview({ text }: { text: string }) {
  const [open, setOpen] = useState(false)
  if (!text) return null
  const long = text.length > 420
  return (
    <section className={styles.overview}>
      <h2>{t('Overview')}</h2>
      <p className={long && !open ? styles.clamped : undefined}>{text}</p>
      {long && (
        <button type="button" onClick={() => setOpen((o) => !o)}>
          {open ? t('Show less') : t('Show more')}
        </button>
      )}
    </section>
  )
}
