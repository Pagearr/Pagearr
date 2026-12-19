import { describe, expect, it } from 'vitest'
import { atLeast, parseLog } from './logParser'

describe('parseLog', () => {
  it('groups stack traces with their entry, newest first', () => {
    const text = [
      '2026-12-19 10:00:00.0|Info|TaskManager|Started',
      '2026-12-19 10:00:01.0|Error|DownloadTracker|Import failed | disk full',
      '    System.IO.IOException: disk full',
      '       at X.Y()',
      '',
    ].join('\n')
    const entries = parseLog(text)
    expect(entries).toHaveLength(2)
    expect(entries[0]).toMatchObject({
      level: 'Error',
      component: 'DownloadTracker',
      message: 'Import failed | disk full',
      details: 'System.IO.IOException: disk full\n   at X.Y()',
    })
    expect(entries[1].details).toBe('')
  })

  it('compares levels', () => {
    expect(atLeast('Error', 'Warn')).toBe(true)
    expect(atLeast('Info', 'Warn')).toBe(false)
  })
})
