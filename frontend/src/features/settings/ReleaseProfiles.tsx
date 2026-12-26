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
import type { MediaKind, ReleaseProfile, ReleaseProfileInput } from './providerTypes'
import styles from './Providers.module.css'

const terms = (s: string) =>
  s
    .split(',')
    .map((t) => t.trim())
    .filter(Boolean)

const blank: ReleaseProfile = {
  id: 0,
  name: '',
  enabled: true,
  required: '',
  ignored: '',
  mediaType: null,
  indexerId: 0,
  tags: '',
}

export function ReleaseProfiles() {
  const [editing, setEditing] = useState<ReleaseProfile | null>(null)
  const profiles = useQuery({
    queryKey: ['releaseprofile'],
    queryFn: () => api<ReleaseProfile[]>('/releaseprofile'),
  })

  return (
    <Section plain legend="Release Profiles">
      {profiles.error && <Alert kind="danger">{profiles.error.message}</Alert>}
      <div className={styles.grid}>
        {profiles.data?.map((p) => (
          <button key={p.id} type="button" className={styles.card} onClick={() => setEditing(p)}>
            <span className={styles.name}>{p.name}</span>
            <span className={styles.tags}>
              {terms(p.required).map((t) => (
                <span key={`r${t}`} className={`${styles.tag} ${styles.good}`}>
                  {t}
                </span>
              ))}
              {terms(p.ignored).map((t) => (
                <span key={`i${t}`} className={`${styles.tag} ${styles.bad}`}>
                  {t}
                </span>
              ))}
              {!p.enabled && <span className={styles.tag}>Disabled</span>}
            </span>
          </button>
        ))}
        <button
          type="button"
          className={`${styles.card} ${styles.add}`}
          aria-label="Add release profile"
          onClick={() => setEditing(blank)}
        >
          <Plus size={32} />
        </button>
      </div>
      {editing && (
        <ReleaseProfileModal key={editing.id} profile={editing} onClose={() => setEditing(null)} />
      )}
    </Section>
  )
}

function ReleaseProfileModal({
  profile,
  onClose,
}: {
  profile: ReleaseProfile
  onClose: () => void
}) {
  const client = useQueryClient()
  const isNew = profile.id === 0
  const [name, setName] = useState(profile.name)
  const [enabled, setEnabled] = useState(profile.enabled)
  const [required, setRequired] = useState(profile.required)
  const [ignored, setIgnored] = useState(profile.ignored)
  const [mediaType, setMediaType] = useState<MediaKind | null>(profile.mediaType)
  const [indexerId, setIndexerId] = useState(profile.indexerId)
  const [tags, setTags] = useState(profile.tags)
  const [confirming, setConfirming] = useState(false)
  const indexers = useQuery({
    queryKey: ['indexer'],
    queryFn: () => api<{ id: number; name: string }[]>('/indexer'),
  })

  const done = () => {
    void client.invalidateQueries({ queryKey: ['releaseprofile'] })
    void client.invalidateQueries({ queryKey: tagsKey })
    onClose()
  }
  const save = useMutation({
    mutationFn: () => {
      const body: ReleaseProfileInput = {
        name,
        enabled,
        required,
        ignored,
        mediaType,
        indexerId,
        tags,
      }
      return isNew ? post('/releaseprofile', body) : put(`/releaseprofile/${profile.id}`, body)
    },
    onSuccess: done,
  })
  const remove = useMutation({
    mutationFn: () => del(`/releaseprofile/${profile.id}`),
    onSuccess: done,
  })
  const error = save.error ?? remove.error
  const fieldError = (f: string) =>
    error instanceof ApiError ? error.fieldErrors[f]?.[0] : undefined

  return (
    <Modal
      title={isNew ? 'Add Release Profile' : 'Edit Release Profile'}
      onClose={onClose}
      footer={
        <>
          <div className={styles.footerSpacer}>
            {!isNew &&
              (confirming ? (
                <>
                  <Button variant="danger" busy={remove.isPending} onClick={() => remove.mutate()}>
                    Confirm delete
                  </Button>
                  <Button onClick={() => setConfirming(false)}>Keep</Button>
                </>
              ) : (
                <Button variant="danger" onClick={() => setConfirming(true)}>
                  Delete
                </Button>
              ))}
          </div>
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            disabled={!name}
            busy={save.isPending}
            onClick={() => save.mutate()}
          >
            Save
          </Button>
        </>
      }
    >
      {error && <Alert kind="danger">{error.message}</Alert>}
      <FormGroup label="Name" error={fieldError('name')}>
        {(id) => <TextInput id={id} value={name} onChange={(e) => setName(e.target.value)} />}
      </FormGroup>
      <FormGroup label="">
        {() => (
          <CheckInput
            label="Enable"
            checked={enabled}
            onChange={(e) => setEnabled(e.target.checked)}
          />
        )}
      </FormGroup>
      <FormGroup
        label="Must Contain"
        help="The release must contain at least one of these terms (case-insensitive). Separate with commas, /regex/ allowed."
        error={fieldError('required')}
      >
        {(id) => (
          <TextInput id={id} value={required} onChange={(e) => setRequired(e.target.value)} />
        )}
      </FormGroup>
      <FormGroup
        label="Must Not Contain"
        help="The release will be rejected if it contains one or more of these terms (case-insensitive). Separate with commas, /regex/ allowed."
        error={fieldError('ignored')}
      >
        {(id) => <TextInput id={id} value={ignored} onChange={(e) => setIgnored(e.target.value)} />}
      </FormGroup>
      <FormGroup label="Media" error={fieldError('mediaType')}>
        {(id) => (
          <SelectInput
            id={id}
            value={mediaType ?? ''}
            onChange={(e) => setMediaType((e.target.value || null) as MediaKind | null)}
          >
            <option value="">Books and Audiobooks</option>
            <option value="book">Books</option>
            <option value="audiobook">Audiobooks</option>
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label="Indexer" help="Specify what indexer the profile applies to">
        {(id) => (
          <SelectInput
            id={id}
            value={indexerId}
            onChange={(e) => setIndexerId(Number(e.target.value))}
          >
            <option value={0}>All</option>
            {indexers.data?.map((i) => (
              <option key={i.id} value={i.id}>
                {i.name}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <TagInput
        value={tags}
        onChange={setTags}
        help="Applies to books with a matching tag. Leave blank for all books."
      />
    </Modal>
  )
}
