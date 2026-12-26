import { expect, it } from 'vitest'
import { searchLibrary } from './searchLibrary'

const item = (title: string, detail = '') => ({ title, detail, cover: '', to: title })
const titles = (term: string) =>
  searchLibrary([item('Children of Dune'), item('Dune'), item('Snømannen', 'Jo Nesbø')], term).map(
    (i) => i.title,
  )

it('puts titles that start with the term first', () => {
  expect(titles('dune')).toEqual(['Dune', 'Children of Dune'])
})

it('ignores accents and matches the author', () => {
  expect(titles('snomannen')).toEqual(['Snømannen'])
  expect(titles('nesbo sno')).toEqual(['Snømannen'])
  expect(titles(' ')).toEqual([])
})
