import { useQuery } from '@tanstack/react-query'
import { CalendarDays, ChevronLeft, ChevronRight } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { api } from '../../api/client'
import type { Episode } from '../../api/types'
import { Alert } from '../../components/Alert'
import { Page, ToolbarButton } from '../../components/Page'
import { usePodcasts } from '../podcasts/usePodcasts'
import styles from './Calendar.module.css'
import { monthGrid } from './calendar'

const dayKey = (d: Date) => `${d.getFullYear()}-${d.getMonth()}-${d.getDate()}`

export function CalendarPage() {
  const [cursor, setCursor] = useState(() => {
    const now = new Date()
    return new Date(now.getFullYear(), now.getMonth(), 1)
  })
  const [today] = useState(() => dayKey(new Date()))
  const days = monthGrid(cursor.getFullYear(), cursor.getMonth())
  const start = days[0]
  const end = new Date(days[days.length - 1])
  end.setDate(end.getDate() + 1)
  const episodes = useQuery({
    queryKey: ['calendar', start.toISOString()],
    queryFn: () =>
      api<Episode[]>(`/calendar?start=${start.toISOString()}&end=${end.toISOString()}`),
  })
  const podcasts = usePodcasts()
  const titles = new Map(podcasts.data?.map((p) => [p.id, p.title]))
  const byDay = new Map<string, Episode[]>()
  episodes.data?.forEach((e) => {
    const key = dayKey(new Date(e.publishDate!))
    byDay.set(key, [...(byDay.get(key) ?? []), e])
  })
  const move = (months: number) =>
    setCursor(new Date(cursor.getFullYear(), cursor.getMonth() + months, 1))

  return (
    <Page
      title="Calendar"
      hideTitle
      toolbar={
        <>
          <ToolbarButton
            icon={<ChevronLeft size={20} />}
            label="Previous"
            onClick={() => move(-1)}
          />
          <ToolbarButton
            icon={<CalendarDays size={20} />}
            label="Today"
            onClick={() => {
              const now = new Date()
              setCursor(new Date(now.getFullYear(), now.getMonth(), 1))
            }}
          />
          <ToolbarButton icon={<ChevronRight size={20} />} label="Next" onClick={() => move(1)} />
        </>
      }
    >
      <h1 className={styles.month}>
        {cursor.toLocaleDateString(undefined, { month: 'long', year: 'numeric' })}
      </h1>
      {episodes.error && <Alert kind="danger">{episodes.error.message}</Alert>}
      <p className={styles.legend}>
        Podcast episodes by release date. <span className={styles.downloaded}>Downloaded</span>{' '}
        <span className={styles.missing}>Monitored, not downloaded</span>{' '}
        <span className={styles.unmonitored}>Unmonitored</span>. Books have no reliable release
        dates in Open Library, so they are not shown here.
      </p>
      <div className={styles.grid}>
        {['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].map((d) => (
          <div key={d} className={styles.weekday}>
            {d}
          </div>
        ))}
        {days.map((d) => (
          <div
            key={dayKey(d)}
            className={styles.day}
            data-outside={d.getMonth() !== cursor.getMonth() || undefined}
            data-today={dayKey(d) === today || undefined}
          >
            <div className={styles.date}>{d.getDate()}</div>
            {byDay.get(dayKey(d))?.map((e) => (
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
