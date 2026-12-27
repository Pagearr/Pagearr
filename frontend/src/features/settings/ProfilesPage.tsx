import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowDown, ArrowUp, Plus } from 'lucide-react'
import { useState } from 'react'
import { api, ApiError, del, post, put } from '../../api/client'
import { languageName } from '../../utils/text'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page, Section } from '../../components/Page'
import { useCustomFormats } from './useCustomFormats'
import { DelayProfiles } from './DelayProfiles'
import { formatScores, parseScores } from './formatScores'
import { moveItem, toggleFormat } from './providerHelpers'
import type { Language, MediaKind, QualityProfile, QualityProfileInput } from './providerTypes'
import styles from './Providers.module.css'
import { ReleaseProfiles } from './ReleaseProfiles'
import { t } from '../../i18n'

type Formats = Record<MediaKind, string[]>
const split = (s: string) => s.split(',').filter(Boolean)

export function ProfilesPage() {
  const [editing, setEditing] = useState<QualityProfile | null>(null)
  const profiles = useQuery({
    queryKey: ['qualityprofile'],
    queryFn: () => api<QualityProfile[]>('/qualityprofile'),
  })
  const formats = useQuery({
    queryKey: ['qualityprofile', 'formats'],
    queryFn: () => api<Formats>('/qualityprofile/formats'),
  })
  const blank = (mediaType: MediaKind): QualityProfile => ({
    id: 0,
    name: '',
    mediaType,
    formats: '',
    cutoff: '',
    upgradeAllowed: true,
    minSizeMb: null,
    maxSizeMb: null,
    language: 'any',
    formatScores: '',
    minFormatScore: 0,
    cutoffFormatScore: 0,
  })

  return (
    <Page title={t('Profiles')}>
      {(profiles.error ?? formats.error) && (
        <Alert kind="danger">{(profiles.error ?? formats.error)?.message}</Alert>
      )}
      {(['book', 'audiobook'] as const).map((type) => (
        <Section key={type} plain legend={type === 'book' ? t('Books') : t('Audiobooks')}>
          <div className={styles.grid}>
            {profiles.data
              ?.filter((p) => p.mediaType === type)
              .map((p) => (
                <button
                  key={p.id}
                  type="button"
                  className={styles.card}
                  onClick={() => setEditing(p)}
                >
                  <span className={styles.name}>{p.name}</span>
                  <span className={styles.tags}>
                    {split(p.formats).map((f) => (
                      <span
                        key={f}
                        className={`${styles.tag} ${f === p.cutoff ? styles.cutoff : ''}`}
                      >
                        {f}
                      </span>
                    ))}
                    {p.language !== 'any' && (
                      <span className={styles.tag}>{p.language.toUpperCase()}</span>
                    )}
                  </span>
                </button>
              ))}
            <button
              type="button"
              className={`${styles.card} ${styles.add}`}
              aria-label={type === 'book' ? t('Add book profile') : t('Add audiobook profile')}
              onClick={() => setEditing(blank(type))}
            >
              <Plus size={32} />
            </button>
          </div>
        </Section>
      ))}
      {editing && formats.data && (
        <ProfileModal
          key={editing.id}
          profile={editing}
          known={formats.data[editing.mediaType]}
          onClose={() => setEditing(null)}
          onClone={(p) => setEditing({ ...p, id: 0, name: t('{name} - Copy', { name: p.name }) })}
        />
      )}
      <DelayProfiles />
      <ReleaseProfiles />
    </Page>
  )
}

function ProfileModal({
  profile,
  known,
  onClose,
  onClone,
}: {
  profile: QualityProfile
  known: string[]
  onClose: () => void
  onClone: (p: QualityProfile) => void
}) {
  const languages = useQuery({
    queryKey: ['language'],
    queryFn: () => api<Language[]>('/language'),
  })
  const [language, setLanguage] = useState(profile.language)
  const client = useQueryClient()
  const isNew = profile.id === 0
  const [name, setName] = useState(profile.name)
  // Media type comes from the section the profile was added in.
  const mediaType = profile.mediaType
  // Checked formats first, in preference order; unchecked known ones after.
  const [order, setOrder] = useState(() => {
    const on = split(profile.formats)
    return [...on, ...known.filter((f) => !on.includes(f))]
  })
  const [checked, setChecked] = useState(() => split(profile.formats))
  const [cutoff, setCutoff] = useState(profile.cutoff)
  const [upgrade, setUpgrade] = useState(profile.upgradeAllowed)
  const [min, setMin] = useState(profile.minSizeMb)
  const [max, setMax] = useState(profile.maxSizeMb)
  const customFormats = useCustomFormats()
  const [scores, setScores] = useState(() => parseScores(profile.formatScores))
  const [minScore, setMinScore] = useState(profile.minFormatScore)
  const [cutoffScore, setCutoffScore] = useState(profile.cutoffFormatScore)
  const [confirming, setConfirming] = useState(false)

  const selected = order.filter((f) => checked.includes(f))
  const done = () => {
    void client.invalidateQueries({ queryKey: ['qualityprofile'] })
    onClose()
  }
  const save = useMutation({
    mutationFn: () => {
      const body: QualityProfileInput = {
        name,
        mediaType,
        formats: selected.join(','),
        cutoff: selected.includes(cutoff) ? cutoff : (selected[0] ?? ''),
        upgradeAllowed: upgrade,
        minSizeMb: min,
        maxSizeMb: max,
        language,
        formatScores: formatScores(scores),
        minFormatScore: minScore,
        cutoffFormatScore: cutoffScore,
      }
      return isNew ? post('/qualityprofile', body) : put(`/qualityprofile/${profile.id}`, body)
    },
    onSuccess: done,
  })
  const remove = useMutation({
    mutationFn: () => del(`/qualityprofile/${profile.id}`),
    onSuccess: done,
  })
  const error = save.error ?? remove.error
  const fieldError = (f: string) =>
    error instanceof ApiError ? error.fieldErrors[f]?.[0] : undefined
  const nameError = fieldError('name')
  const num = (v: string) => (v === '' ? null : Number(v))

  return (
    <Modal
      title={isNew ? t('Add Profile') : t('Edit Profile')}
      onClose={onClose}
      footer={
        <>
          <div className={styles.footerSpacer}>
            {!isNew &&
              (confirming ? (
                <>
                  <Button variant="danger" busy={remove.isPending} onClick={() => remove.mutate()}>
                    {t('Confirm delete')}
                  </Button>
                  <Button onClick={() => setConfirming(false)}>{t('Keep')}</Button>
                </>
              ) : (
                <Button variant="danger" onClick={() => setConfirming(true)}>
                  {t('Delete')}
                </Button>
              ))}
          </div>
          {!isNew && (
            <Button
              onClick={() =>
                onClone({
                  ...profile,
                  name,
                  formats: selected.join(','),
                  cutoff,
                  upgradeAllowed: upgrade,
                  minSizeMb: min,
                  maxSizeMb: max,
                  language,
                  formatScores: formatScores(scores),
                  minFormatScore: minScore,
                  cutoffFormatScore: cutoffScore,
                })
              }
            >
              {t('Clone')}
            </Button>
          )}
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button
            variant="primary"
            disabled={!name || selected.length === 0}
            busy={save.isPending}
            onClick={() => save.mutate()}
          >
            {t('Save')}
          </Button>
        </>
      }
    >
      {error && <Alert kind="danger">{error.message}</Alert>}
      <FormGroup label={t('Name')} error={nameError}>
        {(id) => <TextInput id={id} value={name} onChange={(e) => setName(e.target.value)} />}
      </FormGroup>
      <FormGroup
        label={t('Formats')}
        help={t(
          'Pagearr prefers formats higher in the list. With upgrades on it keeps looking until it has the cutoff format.',
        )}
      >
        {() => (
          <div>
            {order.map((f, i) => (
              <div key={f} className={styles.formatRow}>
                <CheckInput
                  label={f}
                  checked={checked.includes(f)}
                  onChange={() => setChecked((c) => toggleFormat(c, f))}
                />
                <Button
                  aria-label={t('Move {name} up', { name: f })}
                  icon={<ArrowUp size={14} />}
                  disabled={i === 0}
                  onClick={() => setOrder((o) => moveItem(o, i, -1))}
                />
                <Button
                  aria-label={t('Move {name} down', { name: f })}
                  icon={<ArrowDown size={14} />}
                  disabled={i === order.length - 1}
                  onClick={() => setOrder((o) => moveItem(o, i, 1))}
                />
              </div>
            ))}
          </div>
        )}
      </FormGroup>
      <FormGroup label={t('Cutoff')}>
        {(id) => (
          <SelectInput
            id={id}
            value={selected.includes(cutoff) ? cutoff : (selected[0] ?? '')}
            onChange={(e) => setCutoff(e.target.value)}
          >
            {selected.map((f) => (
              <option key={f} value={f}>
                {f}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label="">
        {() => (
          <CheckInput
            label={t('Upgrade until cutoff')}
            checked={upgrade}
            onChange={(e) => setUpgrade(e.target.checked)}
          />
        )}
      </FormGroup>
      <FormGroup
        label={t('Language')}
        help={t(
          'Language for releases. Any accepts every language; otherwise releases in other languages are rejected. Releases without a language word in the title count as English.',
        )}
        error={fieldError('language')}
      >
        {(id) => (
          <SelectInput id={id} value={language} onChange={(e) => setLanguage(e.target.value)}>
            {(languages.data ?? [{ code: language, value: language }]).map((l) => (
              <option key={l.code} value={l.code}>
                {l.code === 'any' ? t('Any') : (languageName(l.code) ?? l.value)}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label={t('Min size (MB)')}>
        {(id) => (
          <TextInput
            id={id}
            type="number"
            min={0}
            value={min ?? ''}
            onChange={(e) => setMin(num(e.target.value))}
          />
        )}
      </FormGroup>
      <FormGroup label={t('Max size (MB)')}>
        {(id) => (
          <TextInput
            id={id}
            type="number"
            min={0}
            value={max ?? ''}
            onChange={(e) => setMax(num(e.target.value))}
          />
        )}
      </FormGroup>
      {!!customFormats.data?.length && (
        <>
          <FormGroup
            label={t('Custom Formats')}
            help={t(
              'Releases get the points of every custom format they match. More points win between releases of the same format.',
            )}
          >
            {() => (
              <div>
                {customFormats.data.map((f) => (
                  <label key={f.id} className={styles.scoreRow}>
                    {f.name}
                    <TextInput
                      type="number"
                      value={scores[f.id] ?? 0}
                      onChange={(e) => setScores((s) => ({ ...s, [f.id]: Number(e.target.value) }))}
                    />
                  </label>
                ))}
              </div>
            )}
          </FormGroup>
          <FormGroup
            label={t('Minimum Score')}
            help={t('Releases with fewer points are rejected.')}
          >
            {(id) => (
              <TextInput
                id={id}
                type="number"
                value={minScore}
                onChange={(e) => setMinScore(Number(e.target.value))}
              />
            )}
          </FormGroup>
          <FormGroup
            label={t('Upgrade Until Score')}
            help={t(
              'With upgrades on, Pagearr keeps looking for a better release until it has this score.',
            )}
          >
            {(id) => (
              <TextInput
                id={id}
                type="number"
                value={cutoffScore}
                onChange={(e) => setCutoffScore(Number(e.target.value))}
              />
            )}
          </FormGroup>
        </>
      )}
    </Modal>
  )
}
