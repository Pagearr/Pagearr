export type SearchItem = { title: string; detail: string; cover: string; to: string }

const fold = (s: string) =>
  s
    .toLowerCase()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .replaceAll('ø', 'o')
    .replaceAll('æ', 'ae')

/** Every word must match title or author; titles starting with the term come first. */
export function searchLibrary(items: SearchItem[], term: string, limit = 8): SearchItem[] {
  const folded = fold(term.trim())
  if (!folded) return []
  const words = folded.split(/\s+/)
  const rank = (i: SearchItem) => {
    const title = fold(i.title)
    return title.startsWith(folded) ? 0 : title.includes(folded) ? 1 : 2
  }
  return items
    .filter((i) => {
      const text = fold(`${i.title} ${i.detail}`)
      return words.every((w) => text.includes(w))
    })
    .sort((a, b) => rank(a) - rank(b) || a.title.localeCompare(b.title))
    .slice(0, limit)
}
