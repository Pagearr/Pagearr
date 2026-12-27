import { afterEach, describe, expect, it } from 'vitest'
import { type Dictionary, pickLanguage, setDictionary, t, tn, ts } from './index'

const frontend = Object.values(
  import.meta.glob<string>(['../**/*.{ts,tsx}', '!./*', '!../**/*.test.*'], {
    query: '?raw',
    import: 'default',
    eager: true,
  }),
)
const backend = Object.values(
  import.meta.glob<string>(['../../../src/**/*.cs', '!**/obj/**', '!**/bin/**'], {
    query: '?raw',
    import: 'default',
    eager: true,
  }),
)

const unescape = (s: string) => s.replace(/\\(.)/g, '$1')
const literal = `'(?:[^'\\\\]|\\\\.)*'|"(?:[^"\\\\]|\\\\.)*"`

/** The texts given to t, tn (the plural) and tx. A choice between two texts counts as both. */
function uiTexts() {
  const code = frontend.join('\n')
  const texts = [
    ...code.matchAll(new RegExp(`\\btx?\\(\\s*(${literal})`, 'g')),
    ...code.matchAll(new RegExp(`\\bt\\([^()'"]*\\?\\s*(${literal})\\s*:\\s*(${literal})`, 'g')),
    ...code.matchAll(new RegExp(`\\btn\\(\\s*(?:${literal}),\\s*(${literal})`, 'g')),
  ].flatMap((m) => m.slice(1))
  return new Set(texts.map((s) => unescape(s.slice(1, -1))))
}

/** Every string in the backend, with {} for the values put into it. */
function serverTexts() {
  const texts = new Set<string>()
  for (const code of backend) {
    const joined = code.replace(/"\s*\+\s*\$?"/g, '')
    for (let i = 0; i < joined.length; i++) {
      if (joined[i] !== '"') continue
      const interpolated = joined[i - 1] === '$'
      let text = ''
      let depth = 0
      for (i++; i < joined.length && joined[i] !== '\n'; i++) {
        const c = joined[i]
        if (depth === 0 && c === '"') break
        if (interpolated && c === '{') {
          if (depth++ === 0) text += '{}'
        } else if (interpolated && c === '}') depth--
        else if (depth === 0) text += c === '\\' ? joined[++i] : c
        else if (c === '"') {
          const start = i + 1
          while (joined[++i] !== '"' && i < joined.length);
          texts.add(joined.slice(start, i).replace(/\{\w+\}/g, '{}'))
        }
      }
      texts.add(text)
    }
  }
  return texts
}

/** Labels, help and choices of the provider settings, and the names of the tasks. */
function fieldTexts() {
  const texts: string[] = []
  const strings = (s: string) => [...s.matchAll(/"((?:[^"\\]|\\.)*)"/g)].map((m) => unescape(m[1]))
  for (const code of backend) {
    for (const [, field] of code.matchAll(/\[Field\((.*?)\)\]\s*public/gs)) {
      const options = /SelectOptions\s*=\s*\[(.*?)\]/s.exec(field)
      texts.push(strings(field)[0])
      texts.push(...(options ? strings(options[1]).map((o) => o.slice(o.indexOf(':') + 1)) : []))
      const help = /HelpText\s*=\s*((?:"(?:[^"\\]|\\.)*"\s*\+?\s*)+)/.exec(field)
      if (help) texts.push(strings(help[1]).join(''))
    }
    texts.push(...[...code.matchAll(/public string DisplayName => "([^"]+)"/g)].map((m) => m[1]))
  }
  return texts
}

const placeholders = (s: string) => [...new Set(s.match(/\{\w+\}/g))].sort()
const dictionaries = Object.entries(
  import.meta.glob<Dictionary>('./*.json', { import: 'default', eager: true }),
)

afterEach(() => setDictionary('en', { ui: {}, server: {} }))

describe.each(dictionaries)('%s', (_, { ui, server }) => {
  it('has every text of the interface and no old ones', () => {
    expect(Object.keys(ui).sort()).toEqual([...uiTexts()].sort())
  })

  it('has every provider field and task', () => {
    expect(fieldTexts().length).toBeGreaterThan(300)
    expect(fieldTexts().filter((s) => !(s in server) && !(s in ui))).toEqual([])
  })

  it('has no backend texts that were changed or removed', () => {
    const known = serverTexts()
    for (const s of ['Request failed ({})', ...fieldTexts()]) known.add(s)
    // {client} and {source} stand for a name that is written out in the backend.
    const old = Object.keys(server).filter(
      (s) => !known.has(s.replace(/\{\w+\}/g, '{}')) && !/^\{(client|source)\} /.test(s),
    )
    expect(old).toEqual([])
  })

  it('keeps the placeholders', () => {
    for (const [key, entry] of Object.entries({ ...ui, ...server }))
      for (const text of typeof entry === 'string' ? [entry] : Object.values(entry))
        expect([key, placeholders(text)]).toEqual([key, placeholders(key)])
  })
})

it('picks the language of the browser', () => {
  expect(pickLanguage(['nb-NO', 'en'])).toBe('nb')
  expect(pickLanguage(['no'])).toBe('nb')
  expect(pickLanguage(['nn-NO'])).toBe('nb')
  expect(pickLanguage(['xx', 'en-GB', 'nb'])).toBe('en')
  expect(pickLanguage([])).toBe('en')
})

it('translates plurals, values and backend texts', () => {
  setDictionary('nb', {
    ui: {
      'Edit {name}': 'Rediger {name}',
      '{count} books': { one: '{count} bok', other: '{count} bøker' },
    },
    server: {
      '{field} is required.': '{field} må fylles ut.',
      'Seen {count} times in {path}': 'I {path} {count} ganger',
      Username: 'Brukernavn',
    },
  })
  expect(t('Edit {name}', { name: 'Dune' })).toBe('Rediger Dune')
  expect(t('Not translated')).toBe('Not translated')
  expect([1, 2].map((n) => tn('{count} book', '{count} books', n))).toEqual(['1 bok', '2 bøker'])
  expect(ts('Username is required.')).toBe('Brukernavn må fylles ut.')
  expect(ts('Seen 3 times in /a (b)')).toBe('I /a (b) 3 ganger')
  expect(ts('Something new')).toBe('Something new')
})
