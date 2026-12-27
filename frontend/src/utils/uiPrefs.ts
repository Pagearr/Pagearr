export type UiPrefs = {
  /** A language code, or empty to follow the browser. */
  language: string
  shortDate: 'locale' | 'DD/MM/YYYY' | 'MM/DD/YYYY' | 'YYYY-MM-DD'
  timeFormat: 'locale' | '24' | '12'
}

const key = 'pagearr.ui'
const defaults: UiPrefs = { language: '', shortDate: 'locale', timeFormat: 'locale' }

export function loadUiPrefs(): UiPrefs {
  try {
    return { ...defaults, ...(JSON.parse(localStorage.getItem(key) ?? '{}') as Partial<UiPrefs>) }
  } catch {
    return defaults
  }
}

export function saveUiPrefs(prefs: UiPrefs) {
  localStorage.setItem(key, JSON.stringify(prefs))
}
