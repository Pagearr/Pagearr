import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus } from 'lucide-react'
import { useState } from 'react'
import { api, ApiError, del, post, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Section } from '../../components/Page'
import { TagInput } from '../../components/TagInput'
import { tagsKey } from '../../components/useTags'
import styles from './Providers.module.css'
import { t } from '../../i18n'

type DelayProfile = {
  id: number
  preferredProtocol: 'usenet' | 'torrent'
  enableUsenet: boolean
  enableTorrent: boolean
  usenetDelay: number
  torrentDelay: number
  bypassIfHighestQuality: boolean
  tags: string
}

const blank: DelayProfile = {
  id: 0,
  preferredProtocol: 'usenet',
  enableUsenet: true,
  enableTorrent: true,
  usenetDelay: 0,
  torrentDelay: 0,
  bypassIfHighestQuality: true,
  tags: '',
}

const wait = (enabled: boolean, minutes: number) =>
  !enabled ? 'off' : minutes ? t('{count} min', { count: minutes }) : t('no delay')

const protocols = {
  both: t('Prefer one, allow both'),
  usenet: t('Only Usenet'),
  torrent: t('Only Torrent'),
}

export function DelayProfiles() {
  const [editing, setEditing] = useState<DelayProfile | null>(null)
  const profiles = useQuery({
    queryKey: ['delayprofile'],
    queryFn: () => api<DelayProfile[]>('/delayprofile'),
  })

  return (
    <Section plain legend={t('Delay Profiles')}>
      {profiles.error && <Alert kind="danger">{profiles.error.message}</Alert>}
      <div className={styles.grid}>
        {profiles.data?.map((p) => (
          <button key={p.id} type="button" className={styles.card} onClick={() => setEditing(p)}>
            <span className={styles.name}>{p.tags || t('Default')}</span>
            <span className={styles.tags}>
              <span className={styles.tag}>Usenet: {wait(p.enableUsenet, p.usenetDelay)}</span>
              <span className={styles.tag}>Torrent: {wait(p.enableTorrent, p.torrentDelay)}</span>
            </span>
          </button>
        ))}
        <button
          type="button"
          className={`${styles.card} ${styles.add}`}
          aria-label={t('Add delay profile')}
          onClick={() => setEditing(blank)}
        >
          <Plus size={32} />
        </button>
      </div>
      {editing && (
        <DelayProfileModal key={editing.id} initial={editing} onClose={() => setEditing(null)} />
      )}
    </Section>
  )
}

function DelayProfileModal({ initial, onClose }: { initial: DelayProfile; onClose: () => void }) {
  const client = useQueryClient()
  const isNew = initial.id === 0
  const [profile, setProfile] = useState(initial)
  const [confirming, setConfirming] = useState(false)
  const set = (patch: Partial<DelayProfile>) => setProfile((p) => ({ ...p, ...patch }))
  const done = () => {
    void client.invalidateQueries({ queryKey: ['delayprofile'] })
    void client.invalidateQueries({ queryKey: tagsKey })
    onClose()
  }
  const save = useMutation({
    mutationFn: () =>
      isNew ? post('/delayprofile', profile) : put(`/delayprofile/${initial.id}`, profile),
    onSuccess: done,
  })
  const remove = useMutation({
    mutationFn: () => del(`/delayprofile/${initial.id}`),
    onSuccess: done,
  })
  const error = save.error ?? remove.error
  const fieldError = (f: string) =>
    error instanceof ApiError ? error.fieldErrors[f]?.[0] : undefined
  const allowed =
    profile.enableUsenet && profile.enableTorrent
      ? 'both'
      : profile.enableUsenet
        ? 'usenet'
        : 'torrent'

  return (
    <Modal
      title={isNew ? t('Add Delay Profile') : t('Edit Delay Profile')}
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
      <FormGroup label={t('Protocol')} error={fieldError('preferredProtocol')}>
        {(id) => (
          <SelectInput
            id={id}
            value={allowed}
            onChange={(e) =>
              set({
                enableUsenet: e.target.value !== 'torrent',
                enableTorrent: e.target.value !== 'usenet',
              })
            }
          >
            {Object.entries(protocols).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      {allowed === 'both' && (
        <FormGroup
          label={t('Preferred Protocol')}
          help={t('Chosen when releases are otherwise equally good.')}
        >
          {(id) => (
            <SelectInput
              id={id}
              value={profile.preferredProtocol}
              onChange={(e) =>
                set({ preferredProtocol: e.target.value as DelayProfile['preferredProtocol'] })
              }
            >
              <option value="usenet">Usenet</option>
              <option value="torrent">Torrent</option>
            </SelectInput>
          )}
        </FormGroup>
      )}
      {profile.enableUsenet && (
        <FormGroup
          label={t('Usenet Delay')}
          help={t('Minutes to wait after a release is published before grabbing it.')}
          error={fieldError('usenetDelay')}
        >
          {(id) => (
            <TextInput
              id={id}
              type="number"
              min={0}
              value={profile.usenetDelay}
              onChange={(e) => set({ usenetDelay: Number(e.target.value) })}
            />
          )}
        </FormGroup>
      )}
      {profile.enableTorrent && (
        <FormGroup
          label={t('Torrent Delay')}
          help={t('Minutes to wait after a release is published before grabbing it.')}
        >
          {(id) => (
            <TextInput
              id={id}
              type="number"
              min={0}
              value={profile.torrentDelay}
              onChange={(e) => set({ torrentDelay: Number(e.target.value) })}
            />
          )}
        </FormGroup>
      )}
      <FormGroup label="">
        {() => (
          <CheckInput
            label={t('Do not wait when the release has the best format in the profile')}
            checked={profile.bypassIfHighestQuality}
            onChange={(e) => set({ bypassIfHighestQuality: e.target.checked })}
          />
        )}
      </FormGroup>
      <TagInput
        value={profile.tags}
        onChange={(tags) => set({ tags })}
        help={t(
          'Applies to books with a matching tag. Without tags it applies to all other books.',
        )}
        error={fieldError('tags')}
      />
    </Modal>
  )
}
