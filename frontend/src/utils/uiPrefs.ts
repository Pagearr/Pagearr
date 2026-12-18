export type UiPrefs = {
  shortDate: 'locale' | 'DD/MM/YYYY' | 'MM/DD/YYYY' | 'YYYY-MM-DD'
  timeFormat: 'locale' | '24' | '12'
}

const key = 'pagearr.ui'
const defaults: UiPrefs = { shortDate: 'locale', timeFormat: 'locale' }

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
