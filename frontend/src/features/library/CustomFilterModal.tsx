import { Plus, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Button } from '../../components/Button'
import { FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { IconButton } from '../../components/Table'
import { ruleFields, ruleTests, type CustomFilter, type FilterRule } from './libraryItems'
import styles from './Library.module.css'
import { t } from '../../i18n'

const emptyRule: FilterRule = { field: 'author', test: 'contains', value: '' }

/** Sonarr's custom filters: saved rules that all must match. */
export function CustomFilterModal({
  filters,
  onSave,
  onClose,
}: {
  filters: CustomFilter[]
  /** The new list, and the filter to switch to. */
  onSave: (filters: CustomFilter[], use?: string) => void
  onClose: () => void
}) {
  const [name, setName] = useState('')
  const [rules, setRules] = useState<FilterRule[]>([emptyRule])
  const change = (index: number, next: Partial<FilterRule>) =>
    setRules(rules.map((r, i) => (i === index ? { ...r, ...next } : r)))
  const ready = name.trim() && rules.every((r) => r.value.trim())

  return (
    <Modal
      title={t('Custom Filters')}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Close')}</Button>
          <Button
            variant="primary"
            disabled={!ready}
            onClick={() => {
              const filter = { name: name.trim(), rules }
              onSave([...filters.filter((f) => f.name !== filter.name), filter], filter.name)
              onClose()
            }}
          >
            {t('Save Filter')}
          </Button>
        </>
      }
    >
      {filters.map((f) => (
        <div key={f.name} className={styles.savedFilter}>
          <button
            type="button"
            onClick={() => {
              setName(f.name)
              setRules(f.rules)
            }}
          >
            {f.name}
          </button>
          <IconButton
            title={t('Delete {name}', { name: f.name })}
            onClick={() => onSave(filters.filter((other) => other !== f))}
          >
            <Trash2 size={16} />
          </IconButton>
        </div>
      ))}
      <FormGroup label={t('Name')}>
        {(id) => <TextInput id={id} value={name} onChange={(e) => setName(e.target.value)} />}
      </FormGroup>
      {rules.map((rule, i) => (
        <div key={i} className={styles.rule}>
          <SelectInput
            aria-label={t('Field')}
            value={rule.field}
            onChange={(e) => change(i, { field: e.target.value as FilterRule['field'] })}
          >
            {Object.entries(ruleFields).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </SelectInput>
          <SelectInput
            aria-label={t('Test')}
            value={rule.test}
            onChange={(e) => change(i, { test: e.target.value as FilterRule['test'] })}
          >
            {Object.entries(ruleTests).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </SelectInput>
          <TextInput
            aria-label={t('Value')}
            value={rule.value}
            placeholder={rule.field === 'state' ? t('missing, downloaded …') : undefined}
            onChange={(e) => change(i, { value: e.target.value })}
          />
          <IconButton
            title={t('Remove rule')}
            onClick={() =>
              setRules(rules.length > 1 ? rules.filter((_, n) => n !== i) : [emptyRule])
            }
          >
            <Trash2 size={16} />
          </IconButton>
        </div>
      ))}
      <Button icon={<Plus size={16} />} onClick={() => setRules([...rules, emptyRule])}>
        {t('Add Rule')}
      </Button>
    </Modal>
  )
}
