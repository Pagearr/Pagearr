import { describe, expect, it } from 'vitest'
import { defaultSelection } from './importSelection'

const file = (path: string, format: string, size = 1) => ({
  path,
  relativePath: path,
  format,
  size,
})

describe('defaultSelection', () => {
  it('takes every file of the most common audio format', () => {
    const files = [file('a.mp3', 'mp3'), file('b.mp3', 'mp3'), file('c.m4b', 'm4b')]
    expect([...defaultSelection(files, 'audiobook')]).toEqual(['a.mp3', 'b.mp3'])
  })

  it('takes the largest ebook file', () => {
    const files = [file('a.epub', 'epub', 5), file('b.pdf', 'pdf', 9)]
    expect([...defaultSelection(files, 'book')]).toEqual(['b.pdf'])
    expect(defaultSelection([], 'book').size).toBe(0)
  })
})
