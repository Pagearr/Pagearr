import { createElement, Fragment, type ReactNode } from 'react'
import { loadUiPrefs } from '../utils/uiPrefs'

/** One text, or one per plural form where the language needs it: { "one": "…", "few": "…", "other": "…" }. */
type Entry = string | Partial<Record<Intl.LDMLPluralRule, string>>

/** The keys are the English texts: "ui" from this folder's code, "server" from the backend. */
export type Dictionary = { ui: Record<string, Entry>; server: Record<string, string> }

type Params = Record<string, string | number>

const files = import.meta.glob<Dictionary>('./*.json', { import: 'default' })
const codes = ['en', ...Object.keys(files).map((f) => f.slice(2, -5))]

/** Every language in this folder under its own name. */
export const languages = codes.map((code) => ({
  code,
  name: new Intl.DisplayNames([code], { type: 'language' }).of(code) ?? code,
}))

let dictionary: Dictionary = { ui: {}, server: {} }
let patterns: [RegExp, string][] = []

/** The language in use. */
export let language = 'en'

/** The best language for a list like navigator.languages. */
export function pickLanguage(wanted: readonly string[]): string {
  for (const tag of wanted) {
    const base = tag.split('-')[0]
    // Browsers also say "no", and Nynorsk readers are better off with Bokmål than English.
    const found = [tag, base, ...(base === 'no' || base === 'nn' ? ['nb'] : [])].find((c) =>
      codes.includes(c),
    )
    if (found) return found
  }
  return 'en'
}

/** Runs before the app is loaded, so texts outside components are translated too. */
export async function loadLanguage() {
  const chosen = loadUiPrefs().language
  const code = codes.includes(chosen) ? chosen : pickLanguage(navigator.languages)
  if (code !== 'en') {
    try {
      setDictionary(code, await files[`./${code}.json`]())
    } catch {
      // English is better than no page at all.
    }
  }
  document.documentElement.lang = language
}

export function setDictionary(code: string, next: Dictionary) {
  language = code
  dictionary = next
  patterns = Object.entries(next.server)
    .filter(([key]) => /\{\w+\}/.test(key))
    .map(([key, text]) => [
      new RegExp(
        `^${key
          .split(/\{\w+\}/)
          .map((part) => part.replace(/[\\^$.*+?()[\]{}|]/g, '\\$&'))
          .join('([^]+?)')}$`,
      ),
      // Numbered by their order in the English text.
      [...key.matchAll(/\{(\w+)\}/g)].reduce((s, m, i) => s.replace(m[0], `{${i + 1}}`), text),
    ])
}

const fill = (text: string, params?: Params) =>
  params ? text.replace(/\{(\w+)\}/g, (all, name: string) => String(params[name] ?? all)) : text

/** Translates a text written in the code. The text must be a literal, so the tests can find it. */
export function t(text: string, params?: Params): string {
  const entry = dictionary.ui[text]
  return fill(typeof entry === 'string' ? entry : text, params)
}

/** Translates a text with a number: tn('{count} book', '{count} books', 3). */
export function tn(one: string, many: string, count: number, params?: Params): string {
  const entry = dictionary.ui[many]
  const text =
    typeof entry === 'object'
      ? (entry[new Intl.PluralRules(language).select(count)] ?? entry.other)
      : entry
  return fill(text ?? (count === 1 ? one : many), { count, ...params })
}

/** Translates a text with elements in it: tx('Open {page}', { page: <Link … /> }). */
export function tx(text: string, nodes: Record<string, ReactNode>): ReactNode {
  return t(text)
    .split(/\{(\w+)\}/)
    .map((part, i) => createElement(Fragment, { key: i }, i % 2 ? nodes[part] : part))
}

/** Translates a text from the backend, also when it has names or numbers in it. Unknown text is returned as it is. */
export function ts(text: string): string {
  const exact = dictionary.server[text] ?? dictionary.ui[text]
  if (typeof exact === 'string') return exact
  for (const [pattern, translated] of patterns) {
    const match = pattern.exec(text)
    if (match) {
      return translated.replace(/\{(\d+)\}/g, (_, n: string) => ts(match[Number(n)]))
    }
  }
  return text
}
