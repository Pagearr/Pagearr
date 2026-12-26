import { expect, it } from 'vitest'
import { languageName, plainText } from './text'

it('turns Markdown descriptions into plain text', () => {
  expect(plainText('**Dune** is a *great* book, see [part 2](https://x.y/z).')).toBe(
    'Dune is a great book, see part 2.',
  )
  expect(plainText('Text\r\n\r\n----------\r\n[Source][1]\r\n\r\n  [1]: https://x.y')).toBe(
    'Text\n\nSource',
  )
})

it('leaves plain text alone', () => {
  expect(plainText('5 * 3 * 2 and snake_case_name')).toBe('5 * 3 * 2 and snake_case_name')
  expect(plainText(null)).toBe('')
})

it('names languages from two and three letter codes', () => {
  expect(languageName('eng')).toBe('English')
  expect(languageName('en')).toBe('English')
  expect(languageName('not a code')).toBe('not a code')
  expect(languageName(null)).toBeNull()
})
