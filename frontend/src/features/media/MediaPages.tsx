import { CalendarDays } from 'lucide-react'
import { EmptyState } from '../../components/EmptyState'
import { Page } from '../../components/Page'

export function CalendarPage() {
  return (
    <Page title="Calendar">
      <EmptyState icon={<CalendarDays size={28} />} title="Nothing scheduled">
        <p>
          Open Library has no release dates for upcoming books, so the calendar stays empty for now.
          Podcasts publish without a schedule.
        </p>
      </EmptyState>
    </Page>
  )
}
