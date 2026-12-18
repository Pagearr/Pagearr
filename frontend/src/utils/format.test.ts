import { describe, expect, it } from 'vitest'
import { formatBytes, formatDuration, formatInterval } from './format'

describe('format', () => {
  it('formats bytes', () => {
    expect(formatBytes(null)).toBe('-')
    expect(formatBytes(512)).toBe('512 B')
    expect(formatBytes(1536)).toBe('1.5 KB')
    expect(formatBytes(5 * 1024 ** 3)).toBe('5.0 GB')
  })

  it('formats durations and intervals', () => {
    expect(formatDuration(3723)).toBe('1h 2m')
    expect(formatDuration(125)).toBe('2m')
    expect(formatInterval(15)).toBe('15 minutes')
    expect(formatInterval(60)).toBe('1 hour')
    expect(formatInterval(10080)).toBe('7 days')
  })
})
