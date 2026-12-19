import type { Book } from '../books/bookTypes'

export type Profile = {
  id: number
  name: string
  formats: string
  cutoff: string
  upgradeAllowed: boolean
}

const rank = (p: Profile, format: string | null) => {
  const i = p.formats
    .split(',')
    .map((f) => f.trim().toLowerCase())
    .indexOf((format ?? '').toLowerCase())
  return i < 0 ? Number.MAX_SAFE_INTEGER : i
}

/** Monitored books whose file is below the profile cutoff and may still be upgraded. */
export function isCutoffUnmet(book: Book, profile: Profile | undefined): boolean {
  return (
    !!profile &&
    book.monitored &&
    book.fileCount > 0 &&
    profile.upgradeAllowed &&
    rank(profile, book.format) > rank(profile, profile.cutoff)
  )
}
