import { FormGroup, TextInput } from './Form'
import styles from './TagInput.module.css'
import { useTags } from './useTags'
import { t } from '../i18n'

/** Comma-separated tags; existing ones can be added with a click. */
export function TagInput({
  value,
  onChange,
  help,
  error,
}: {
  value: string
  onChange: (value: string) => void
  help: string
  error?: string
}) {
  const tags = useTags()
  const used = value.split(',').map((t) => t.trim().toLowerCase())
  const unused = tags.data?.filter((t) => !used.includes(t.label)) ?? []

  return (
    <FormGroup
      label={t('Tags')}
      error={error}
      help={
        <>
          {help}
          {unused.length > 0 && ` ${t('Existing:')} `}
          {unused.map((t) => (
            <button
              key={t.label}
              type="button"
              className={styles.suggestion}
              onClick={() =>
                onChange([value.trim().replace(/,$/, ''), t.label].filter(Boolean).join(', '))
              }
            >
              {t.label}
            </button>
          ))}
        </>
      }
    >
      {(id) => (
        <TextInput
          id={id}
          value={value}
          placeholder={t('kids, norwegian')}
          onChange={(e) => onChange(e.target.value)}
        />
      )}
    </FormGroup>
  )
}
