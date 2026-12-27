import { useState } from 'react'
import { languages, t } from '../../i18n'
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
    <Page title={t('UI')}>
      <Section legend={t('Language')}>
        <FormGroup
          label={t('Language')}
          help={t('Applies to this browser. Messages sent to other services stay in English.')}
        >
          {(id) => (
            <SelectInput
              id={id}
              value={prefs.language}
              onChange={(e) => set({ language: e.target.value })}
            >
              <option value="">{t('Browser default')}</option>
              {languages.map((l) => (
                <option key={l.code} value={l.code} lang={l.code}>
                  {l.name}
                </option>
              ))}
            </SelectInput>
          )}
        </FormGroup>
      </Section>
      <Section legend={t('Dates')}>
        <FormGroup label={t('Short Date Format')}>
          {(id) => (
            <SelectInput
              id={id}
              value={prefs.shortDate}
              onChange={(e) => set({ shortDate: e.target.value as UiPrefs['shortDate'] })}
            >
              <option value="locale">{t('Browser default')}</option>
              <option value="DD/MM/YYYY">DD/MM/YYYY</option>
              <option value="MM/DD/YYYY">MM/DD/YYYY</option>
              <option value="YYYY-MM-DD">YYYY-MM-DD</option>
            </SelectInput>
          )}
        </FormGroup>
        <FormGroup label={t('Time Format')}>
          {(id) => (
            <SelectInput
              id={id}
              value={prefs.timeFormat}
              onChange={(e) => set({ timeFormat: e.target.value as UiPrefs['timeFormat'] })}
            >
              <option value="locale">{t('Browser default')}</option>
              <option value="24">{t('17:30 (24 hours)')}</option>
              <option value="12">{t('5:30 PM (12 hours)')}</option>
            </SelectInput>
          )}
        </FormGroup>
      </Section>
      <Section legend={t('Style')}>
        <FormGroup
          label={t('Theme')}
          help={t('Also switchable with the sun/moon button at the top.')}
        >
          {(id) => (
            <SelectInput id={id} value={theme} onChange={(e) => setTheme(e.target.value as Theme)}>
              <option value="dark">{t('Dark')}</option>
              <option value="light">{t('Light')}</option>
            </SelectInput>
          )}
        </FormGroup>
      </Section>
      {saved && (
        <Alert kind="success">
          {t('Saved for this browser. Dates now look like {date} and {time}.', {
            date: formatDate(example),
            time: formatDateTime(example),
          })}
        </Alert>
      )}
      <Button
        variant="primary"
        onClick={() => {
          const before = loadUiPrefs().language
          saveUiPrefs(prefs)
          // Texts are read when the app is loaded.
          if (prefs.language !== before) window.location.reload()
          setSaved(true)
        }}
      >
        {t('Save')}
      </Button>
    </Page>
  )
}
