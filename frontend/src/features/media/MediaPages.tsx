import { BookOpen, CalendarDays, Headphones, ShieldBan } from 'lucide-react'
import { EmptyState } from '../../components/EmptyState'
import { Page } from '../../components/Page'

export function BooksPage() {
  return (
    <Page title="Books">
      <EmptyState icon={<BookOpen size={28} />} title="No books yet">
        <p>
          Searching for and adding books needs metadata providers, which are the next thing being
          built.
        </p>
      </EmptyState>
    </Page>
  )
}

export function AudiobooksPage() {
  return (
    <Page title="Audiobooks">
      <EmptyState icon={<Headphones size={28} />} title="No audiobooks yet">
        <p>
          Audiobooks share authors and series with books and are added once metadata providers are
          in place.
        </p>
      </EmptyState>
    </Page>
  )
}

export function CalendarPage() {
  return (
    <Page title="Calendar">
      <EmptyState icon={<CalendarDays size={28} />} title="Nothing scheduled">
        <p>
          Upcoming book and audiobook releases will show here when books are supported. Podcasts
          publish without a schedule.
        </p>
      </EmptyState>
    </Page>
  )
}

export function BlocklistPage() {
  return (
    <Page title="Blocklist">
      <EmptyState icon={<ShieldBan size={28} />} title="Blocklist is empty">
        <p>
          Releases that failed or were rejected will be listed here so they are not grabbed again.
        </p>
      </EmptyState>
    </Page>
  )
}
