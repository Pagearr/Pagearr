import { useQuery } from '@tanstack/react-query'
import { CalendarDays, ChevronLeft, ChevronRight } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { api } from '../../api/client'
import type { Episode } from '../../api/types'
import { Alert } from '../../components/Alert'
import { Page, ToolbarButton } from '../../components/Page'
import type { Book } from '../books/bookTypes'
import { mediaLabels } from '../books/bookUtils'
import { usePodcasts } from '../podcasts/usePodcasts'
import styles from './Calendar.module.css'
import { isoDay, monthGrid } from './calendar'
import { language, t } from '../../i18n'

export function CalendarPage() {
  const [cursor, setCursor] = useState(() => {
    const now = new Date()
    return new Date(now.getFullYear(), now.getMonth(), 1)
  })
  const [today] = useState(() => isoDay(new Date()))
  const days = monthGrid(cursor.getFullYear(), cursor.getMonth())
  const start = days[0]
  const end = new Date(days[days.length - 1])
  end.setDate(end.getDate() + 1)
  const episodes = useQuery({
    queryKey: ['calendar', start.toISOString()],
    queryFn: () =>
      api<Episode[]>(`/calendar?start=${start.toISOString()}&end=${end.toISOString()}`),
  })
  const books = useQuery({
    queryKey: ['calendar', 'book', isoDay(start)],
    queryFn: () => api<Book[]>(`/calendar/book?start=${isoDay(start)}&end=${isoDay(end)}`),
  })
  const podcasts = usePodcasts()
  const titles = new Map(podcasts.data?.map((p) => [p.id, p.title]))
  const byDay = new Map<string, Episode[]>()
  episodes.data?.forEach((e) => {
    const key = isoDay(new Date(e.publishDate!))
    byDay.set(key, [...(byDay.get(key) ?? []), e])
  })
  const move = (months: number) =>
    setCursor(new Date(cursor.getFullYear(), cursor.getMonth() + months, 1))

  return (
    <Page
      title={t('Calendar')}
      hideTitle
      toolbar={
        <>
          <ToolbarButton
            icon={<ChevronLeft size={20} />}
            label={t('Previous')}
            onClick={() => move(-1)}
          />
          <ToolbarButton
            icon={<CalendarDays size={20} />}
            label={t('Today')}
            onClick={() => {
              const now = new Date()
              setCursor(new Date(now.getFullYear(), now.getMonth(), 1))
            }}
          />
          <ToolbarButton
            icon={<ChevronRight size={20} />}
            label={t('Next')}
            onClick={() => move(1)}
          />
        </>
      }
    >
      <h1 className={styles.month}>
        {cursor.toLocaleDateString(language, { month: 'long', year: 'numeric' })}
      </h1>
      {(episodes.error ?? books.error) && (
        <Alert kind="danger">{(episodes.error ?? books.error)?.message}</Alert>
      )}
      <p className={styles.legend}>
        {t('Books and podcast episodes by release date.')}{' '}
        <span className={styles.downloaded}>{t('Downloaded')}</span>{' '}
        <span className={styles.missing}>{t('Monitored, not downloaded')}</span>{' '}
        <span className={styles.unmonitored}>{t('Unmonitored')}</span>.{' '}
        {t('Books only show when the exact release day is known, not just the year.')}
      </p>
      <div className={styles.grid}>
        {days.slice(0, 7).map((d) => (
          <div key={d.getDay()} className={styles.weekday}>
            {' '}
            {d.toLocaleDateString(language, { weekday: 'short' })}
          </div>
        ))}
        {days.map((d) => (
          <div
            key={isoDay(d)}
            className={styles.day}
            data-outside={d.getMonth() !== cursor.getMonth() || undefined}
            data-today={isoDay(d) === today || undefined}
          >
            <div className={styles.date}>{d.getDate()}</div>
            {books.data
              ?.filter((b) => b.releaseDate === isoDay(d))
              .map((b) => (
                <Link
                  key={`book-${b.id}`}
                  to={`${mediaLabels[b.mediaType].route}/${b.id}`}
                  className={
                    b.fileCount > 0
                      ? styles.downloaded
                      : b.monitored
                        ? styles.missing
                        : styles.unmonitored
                  }
                  title={`${b.authorName}: ${b.title}`}
                >
                  <strong>{b.authorName}</strong> {b.title}
                </Link>
              ))}
            {byDay.get(isoDay(d))?.map((e) => (
              <Link
                key={e.id}
                to={`/podcasts/${e.podcastId}`}
                className={
                  e.filePath ? styles.downloaded : e.monitored ? styles.missing : styles.unmonitored
                }
                title={`${titles.get(e.podcastId) ?? ''}: ${e.title}`}
              >
                <strong>{titles.get(e.podcastId)}</strong> {e.title}
              </Link>
            ))}
          </div>
        ))}
      </div>
    </Page>
  )
}
