import { describe, expect, it } from 'vitest'
import { buildInput, moveItem, toggleFormat } from './providerHelpers'
import type { FieldSchema } from './providerTypes'

const field = (name: string, value: unknown): FieldSchema => ({
  order: 0,
  name,
  label: name,
  type: 'textbox',
  value,
  helpText: null,
  advanced: false,
  required: false,
  selectOptions: null,
  placeholder: null,
})

describe('provider helpers', () => {
  it('builds input from schema defaults overridden by values', () => {
    const input = buildInput(
      { implementation: 'X', fields: [field('a', 1), field('b', 'x')] },
      'n',
      true,
      25,
      { b: 'y' },
    )
    expect(input.fields).toEqual({ a: 1, b: 'y' })
  })

  it('passes extras through', () => {
    const input = buildInput(
      { implementation: 'X', fields: [] },
      'n',
      true,
      25,
      {},
      {
        downloadClientId: 3,
        enableAutomaticSearch: false,
      },
    )
    expect(input).toMatchObject({ downloadClientId: 3, enableAutomaticSearch: false })
  })

  it('reorders and clamps', () => {
    expect(moveItem(['a', 'b', 'c'], 2, -1)).toEqual(['a', 'c', 'b'])
    expect(moveItem(['a', 'b'], 0, -1)).toEqual(['a', 'b'])
  })

  it('toggles formats', () => {
    expect(toggleFormat(['a'], 'b')).toEqual(['a', 'b'])
    expect(toggleFormat(['a', 'b'], 'a')).toEqual(['b'])
  })
})
