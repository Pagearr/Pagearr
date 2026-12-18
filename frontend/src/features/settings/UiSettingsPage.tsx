import { useState } from 'react'
import { useTheme, type Theme } from '../../app/useTheme'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { FormGroup, SelectInput } from '../../components/Form'
import { Page, Section } from '../../components/Page'
import { formatDate, formatDateTime } from '../../utils/format'
import { loadUiPrefs, saveUiPrefs, type UiPrefs } from '../../utils/uiPrefs'

/** Sonarr's Settings > UI: theme and date/time formats, stored in this browser. */
export function UiSettingsPage() {
  const { theme, setTheme } = useTheme()
  const [prefs, setPrefs] = useState<UiPrefs>(loadUiPrefs)
  const [saved, setSaved] = useState(false)
  const set = (next: Partial<UiPrefs>) => {
    setSaved(false)
    setPrefs({ ...prefs, ...next })
  }
  const [example] = useState(() => new Date().toISOString())

  return (
    <Page title="UI">
      <Section legend="Dates">
        <FormGroup label="Short Date Format">
          {(id) => (
            <SelectInput
              id={id}
              value={prefs.shortDate}
              onChange={(e) => set({ shortDate: e.target.value as UiPrefs['shortDate'] })}
            >
              <option value="locale">Browser default</option>
              <option value="DD/MM/YYYY">DD/MM/YYYY</option>
              <option value="MM/DD/YYYY">MM/DD/YYYY</option>
              <option value="YYYY-MM-DD">YYYY-MM-DD</option>
            </SelectInput>
          )}
        </FormGroup>
        <FormGroup label="Time Format">
          {(id) => (
            <SelectInput
              id={id}
              value={prefs.timeFormat}
              onChange={(e) => set({ timeFormat: e.target.value as UiPrefs['timeFormat'] })}
            >
              <option value="locale">Browser default</option>
              <option value="24">17:30 (24 hours)</option>
              <option value="12">5:30 PM (12 hours)</option>
            </SelectInput>
          )}
        </FormGroup>
      </Section>
      <Section legend="Style">
        <FormGroup label="Theme" help="Also switchable with the sun/moon button at the top.">
          {(id) => (
            <SelectInput id={id} value={theme} onChange={(e) => setTheme(e.target.value as Theme)}>
              <option value="dark">Dark</option>
              <option value="light">Light</option>
            </SelectInput>
          )}
        </FormGroup>
      </Section>
      {saved && (
        <Alert kind="success">
          Saved for this browser. Dates now look like {formatDate(example)} and{' '}
          {formatDateTime(example)}.
        </Alert>
      )}
      <Button
        variant="primary"
        onClick={() => {
          saveUiPrefs(prefs)
          setSaved(true)
        }}
      >
        Save
      </Button>
    </Page>
  )
}
