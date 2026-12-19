import { describe, expect, it } from 'vitest'
import { monthGrid } from './calendar'

describe('monthGrid', () => {
  it('starts on Monday and covers whole weeks', () => {
    const days = monthGrid(2026, 11) // December 2026 starts on a Tuesday
    expect(days).toHaveLength(35)
    expect(days[0].getDay()).toBe(1)
    expect(days[0].getDate()).toBe(30)
    expect(days[1].getDate()).toBe(1)
  })

  it('uses six weeks when the month needs them', () => {
    expect(monthGrid(2026, 7)).toHaveLength(42) // August 2026 starts on a Saturday
  })
})
