export type FormatConditionType = 'releaseTitle' | 'language' | 'indexer' | 'size' | 'protocol'

export type FormatCondition = {
  type: FormatConditionType
  value: string
  negate: boolean
  required: boolean
}

export type CustomFormat = { id: number; name: string; conditions: FormatCondition[] }

/** "3:100,5:-50" as the API stores it. */
export const parseScores = (scores: string): Record<number, number> =>
  Object.fromEntries(
    scores
      .split(',')
      .filter(Boolean)
      .map((s) => s.split(':').map(Number) as [number, number]),
  )

export const formatScores = (scores: Record<number, number>) =>
  Object.entries(scores)
    .filter(([, score]) => score)
    .map(([id, score]) => `${id}:${score}`)
    .join(',')
