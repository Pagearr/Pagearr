import { expect, it } from 'vitest'
import { arrange, bookState, jumpLetter, matchesRule, type LibraryItem } from './libraryItems'
import type { Book } from '../books/bookTypes'

const item = (title: string, rest: Partial<LibraryItem> = {}): LibraryItem => ({
  id: 0,
  title,
  author: '',
  year: null,
  meta: '',
  overview: '',
  cover: '',
  monitored: true,
  state: 'missing',
  badge: '',
  have: 0,
  total: 1,
  size: 0,
  added: '',
  ...rest,
})
const titles = (items: LibraryItem[]) => items.map((i) => i.title)

it('sorts by title without the leading article', () => {
  const items = [item('The Hobbit'), item('Dune'), item('A Game of Thrones')]
  expect(titles(arrange(items, 'title', false, 'all'))).toEqual([
    'Dune',
    'A Game of Thrones',
    'The Hobbit',
  ])
  expect(titles(arrange(items, 'title', true, 'all'))[0]).toBe('The Hobbit')
})

it('breaks ties by title and filters', () => {
  const items = [item('B', { size: 1 }), item('A', { size: 1 }), item('C', { monitored: false })]
  expect(titles(arrange(items, 'size', true, 'all'))).toEqual(['A', 'B', 'C'])
  expect(titles(arrange(items, 'title', false, 'unmonitored'))).toEqual(['C'])
})

it('applies custom filters', () => {
  const dune = item('Dune', { year: 1965, tags: 'scifi,kids', author: 'Frank Herbert' })
  const items = [dune, item('Emma', { year: 1815, tags: '' }), item('No year')]
  const filter = {
    name: 'Old',
    rules: [{ field: 'year', test: 'max', value: '1900' } as const],
  }
  expect(titles(arrange(items, 'title', false, filter))).toEqual(['Emma'])
  expect(matchesRule(dune, { field: 'tags', test: 'is', value: 'Kids' })).toBe(true)
  expect(matchesRule(dune, { field: 'tags', test: 'is', value: 'kid' })).toBe(false)
  expect(matchesRule(dune, { field: 'author', test: 'notContains', value: 'herbert' })).toBe(false)
})

it('finds the jump bar letter', () => {
  expect(jumpLetter('The Hobbit')).toBe('H')
  expect(jumpLetter('1984')).toBe('#')
  expect(jumpLetter('Ørneredet')).toBe('Ø')
})

it('gives a book one state', () => {
  const book = { fileCount: 0, monitored: true } as Book
  expect(bookState(book, false)).toBe('missing')
  expect(bookState(book, true)).toBe('downloading')
  expect(bookState({ ...book, monitored: false }, false)).toBe('unmonitored')
  expect(bookState({ ...book, fileCount: 1 }, false)).toBe('downloaded')
})
