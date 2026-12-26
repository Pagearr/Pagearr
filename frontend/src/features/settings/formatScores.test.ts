import { expect, test } from 'vitest'
import { formatScores, parseScores } from './formatScores'

test('scores survive a round trip and zero is left out', () => {
  expect(parseScores('')).toEqual({})
  expect(parseScores('3:100,5:-50')).toEqual({ 3: 100, 5: -50 })
  expect(formatScores({ 3: 100, 4: 0, 5: -50 })).toBe('3:100,5:-50')
})
