import { beforeEach, describe, expect, it } from 'vitest'
import { formatBytes, formatDate, formatDateTime, formatDuration, formatInterval } from './format'
import { saveUiPrefs } from './uiPrefs'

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

describe('ui date preferences', () => {
  beforeEach(() => localStorage.clear())

  it('formats dates with the chosen short date and time format', () => {
    const value = new Date(2026, 11, 3, 17, 5).toISOString()
    saveUiPrefs({ shortDate: 'DD/MM/YYYY', timeFormat: '24' })
    expect(formatDate(value)).toBe('03/12/2026')
    expect(formatDateTime(value)).toBe('03/12/2026, 17:05')
    saveUiPrefs({ shortDate: 'YYYY-MM-DD', timeFormat: '12' })
    expect(formatDate(value)).toBe('2026-12-03')
    expect(formatDateTime(value)).toMatch(/^2026-12-03, 0?5:05\s?PM$/i)
  })
})
