import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus, X } from 'lucide-react'
import { useState } from 'react'
import { api, ApiError, del, post, put } from '../../api/client'
import { languageName } from '../../utils/text'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page, Section } from '../../components/Page'
import { IconButton } from '../../components/Table'
import type { CustomFormat, FormatCondition, FormatConditionType } from './formatScores'
import type { Language } from './providerTypes'
import styles from './Providers.module.css'
import { useCustomFormats } from './useCustomFormats'
import { t } from '../../i18n'

const types: Record<FormatConditionType, { label: string; placeholder: string }> = {
  releaseTitle: {
    label: t('Release Title'),
    placeholder: t('Regular expression, e.g. \\bretail\\b'),
  },
  language: { label: t('Language'), placeholder: '' },
  indexer: { label: t('Indexer'), placeholder: t('Indexer name') },
  size: { label: t('Size (MB)'), placeholder: t('Minimum-maximum, e.g. 50-500') },
  protocol: { label: t('Protocol'), placeholder: '' },
}

const newCondition: FormatCondition = {
  type: 'releaseTitle',
  value: '',
  negate: false,
  required: false,
}

export function CustomFormatsPage() {
  const formats = useCustomFormats()
  const [editing, setEditing] = useState<CustomFormat | null>(null)

  return (
    <Page title={t('Custom Formats')}>
      {formats.error && <Alert kind="danger">{formats.error.message}</Alert>}
      <Section plain>
        <p className={styles.intro}>
          {t(
            'A custom format recognizes releases by title, language, indexer or size. Give it a score in a quality profile to prefer or avoid those releases.',
          )}
        </p>
        <div className={styles.grid}>
          {formats.data?.map((f) => (
            <button key={f.id} type="button" className={styles.card} onClick={() => setEditing(f)}>
              <span className={styles.name}>{f.name}</span>
              <span className={styles.tags}>
                {f.conditions.map((c) => (
                  <span
                    key={`${c.type}${c.value}`}
                    className={`${styles.tag} ${c.negate ? styles.bad : c.required ? styles.good : ''}`}
                  >
                    {c.value}
                  </span>
                ))}
              </span>
            </button>
          ))}
          <button
            type="button"
            className={`${styles.card} ${styles.add}`}
            aria-label={t('Add custom format')}
            onClick={() => setEditing({ id: 0, name: '', conditions: [newCondition] })}
          >
            <Plus size={32} />
          </button>
        </div>
      </Section>
      {editing && (
        <CustomFormatModal key={editing.id} format={editing} onClose={() => setEditing(null)} />
      )}
    </Page>
  )
}

function CustomFormatModal({ format, onClose }: { format: CustomFormat; onClose: () => void }) {
  const client = useQueryClient()
  const isNew = format.id === 0
  const [name, setName] = useState(format.name)
  const [conditions, setConditions] = useState(() =>
    format.conditions.map((c) => ({ ...c, key: crypto.randomUUID() })),
  )
  const [confirming, setConfirming] = useState(false)
  const languages = useQuery({
    queryKey: ['language'],
    queryFn: () => api<Language[]>('/language'),
  })
  const change = (key: string, patch: Partial<FormatCondition>) =>
    setConditions((all) => all.map((c) => (c.key === key ? { ...c, ...patch } : c)))
  const done = () => {
    void client.invalidateQueries({ queryKey: ['customformat'] })
    onClose()
  }
  const save = useMutation({
    mutationFn: () => {
      const body = { name, conditions }
      return isNew ? post('/customformat', body) : put(`/customformat/${format.id}`, body)
    },
    onSuccess: done,
  })
  const remove = useMutation({
    mutationFn: () => del(`/customformat/${format.id}`),
    onSuccess: done,
  })
  const error = save.error ?? remove.error
  const fieldError = (f: string) =>
    error instanceof ApiError ? error.fieldErrors[f]?.[0] : undefined

  return (
    <Modal
      title={isNew ? t('Add Custom Format') : t('Edit Custom Format')}
      onClose={onClose}
      footer={
        <>
          <div className={styles.footerSpacer}>
            {!isNew && (
              <Button
                variant="danger"
                busy={remove.isPending}
                onClick={() => (confirming ? remove.mutate() : setConfirming(true))}
              >
                {confirming ? t('Confirm delete') : t('Delete')}
              </Button>
            )}
          </div>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button variant="primary" busy={save.isPending} onClick={() => save.mutate()}>
            {t('Save')}
          </Button>
        </>
      }
    >
      {error && <Alert kind="danger">{error.message}</Alert>}
      <FormGroup label={t('Name')} error={fieldError('name')}>
        {(id) => <TextInput id={id} value={name} onChange={(e) => setName(e.target.value)} />}
      </FormGroup>
      <h3 className={styles.heading}>{t('Conditions')}</h3>
      <p className={styles.intro}>
        {t('One condition of each type must match. Required conditions must always match.')}
      </p>
      {conditions.map((c) => (
        <div key={c.key} className={styles.condition}>
          <SelectInput
            aria-label={t('Condition type')}
            value={c.type}
            onChange={(e) => {
              const type = e.target.value as FormatConditionType
              const value = type === 'language' ? 'en' : type === 'protocol' ? 'usenet' : ''
              change(c.key, { type, value })
            }}
          >
            {Object.entries(types).map(([value, type]) => (
              <option key={value} value={value}>
                {type.label}
              </option>
            ))}
          </SelectInput>
          {c.type === 'language' || c.type === 'protocol' ? (
            <SelectInput
              aria-label={t('Value')}
              value={c.value}
              onChange={(e) => change(c.key, { value: e.target.value })}
            >
              {(c.type === 'protocol'
                ? [
                    { code: 'usenet', value: 'Usenet' },
                    { code: 'torrent', value: 'Torrent' },
                  ]
                : (languages.data ?? [])
                    .filter((l) => l.code !== 'any')
                    .map((l) => ({ code: l.code, value: languageName(l.code) ?? l.value }))
              ).map((o) => (
                <option key={o.code} value={o.code}>
                  {o.value}
                </option>
              ))}
            </SelectInput>
          ) : (
            <TextInput
              aria-label={t('Value')}
              placeholder={types[c.type].placeholder}
              value={c.value}
              onChange={(e) => change(c.key, { value: e.target.value })}
            />
          )}
          <CheckInput
            label={t('Negate')}
            checked={c.negate}
            onChange={(e) => change(c.key, { negate: e.target.checked })}
          />
          <CheckInput
            label={t('Required')}
            checked={c.required}
            onChange={(e) => change(c.key, { required: e.target.checked })}
          />
          <IconButton
            title={t('Remove condition')}
            onClick={() => setConditions((all) => all.filter((x) => x.key !== c.key))}
          >
            <X size={16} />
          </IconButton>
        </div>
      ))}
      <Button
        icon={<Plus size={14} />}
        onClick={() =>
          setConditions((all) => [...all, { ...newCondition, key: crypto.randomUUID() }])
        }
      >
        {t('Add Condition')}
      </Button>
    </Modal>
  )
}
