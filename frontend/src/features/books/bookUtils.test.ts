import { describe, expect, it } from 'vitest'
import { formatAge, queueStatus } from './bookUtils'

describe('bookUtils', () => {
  const now = new Date('2026-01-10T12:00:00Z').getTime()

  it('formats age', () => {
    expect(formatAge(null, now)).toBe('-')
    expect(formatAge('2026-01-10T11:30:00Z', now)).toBe('<1h')
    expect(formatAge('2026-01-10T07:00:00Z', now)).toBe('5h')
    expect(formatAge('2026-01-05T12:00:00Z', now)).toBe('5d')
    expect(formatAge('2023-01-10T12:00:00Z', now)).toBe('3.0y')
  })

  it('marks blocked imports red', () => {
    expect(queueStatus.importBlocked).toEqual(['Import blocked', 'danger'])
  })
})
