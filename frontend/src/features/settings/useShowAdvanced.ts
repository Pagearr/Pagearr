import { useState } from 'react'

const key = 'pagearr.showAdvanced'

/** Sonarr's Show Advanced: one switch for all settings, remembered in this browser. */
export function useShowAdvanced() {
  const [advanced, setAdvanced] = useState(() => localStorage.getItem(key) === 'true')
  const update = (value: boolean) => {
    localStorage.setItem(key, String(value))
    setAdvanced(value)
  }
  return [advanced, update] as const
}
