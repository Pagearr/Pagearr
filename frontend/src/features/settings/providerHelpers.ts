import type { FieldSchema, ProviderExtras, ProviderInput, ProviderResource } from './providerTypes'

export function buildInput(
  p: Pick<ProviderResource, 'implementation' | 'fields'>,
  name: string,
  enabled: boolean,
  priority: number,
  values: Record<string, unknown>,
  extras: ProviderExtras = {},
): ProviderInput {
  const fields: Record<string, unknown> = {}
  for (const f of p.fields) fields[f.name] = values[f.name] ?? f.value
  return { name, implementation: p.implementation, enabled, priority, fields, ...extras }
}

export const initialValues = (fields: FieldSchema[]) =>
  Object.fromEntries(fields.map((f) => [f.name, f.value]))

/** Moves item at index by delta, clamped; returns a new list. */
export function moveItem<T>(list: T[], index: number, delta: number): T[] {
  const to = index + delta
  if (to < 0 || to >= list.length) return list
  const copy = [...list]
  copy.splice(to, 0, ...copy.splice(index, 1))
  return copy
}

/** Checked formats keep their order; newly checked ones go last. */
export const toggleFormat = (list: string[], format: string): string[] =>
  list.includes(format) ? list.filter((f) => f !== format) : [...list, format]
