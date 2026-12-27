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
import type { BookMediaType } from '../books/bookTypes'
import { booksKey, useBookProfiles } from '../books/useBooks'
import styles from './Providers.module.css'

type AutoTag = {
  id: number
  name: string
  tags: string
  removeTags: boolean
  mediaType: BookMediaType | null
  qualityProfileId: number | null
  author: string
  series: string
  title: string
  language: string
  yearFrom: number | null
  yearTo: number | null
}

const blank: AutoTag = {
  id: 0,
  name: '',
  tags: '',
  removeTags: false,
  mediaType: null,
  qualityProfileId: null,
  author: '',
  series: '',
  title: '',
  language: '',
  yearFrom: null,
  yearTo: null,
}

const key = ['autotagging']

export function AutoTags() {
  const [editing, setEditing] = useState<AutoTag | null>(null)
  const rules = useQuery({ queryKey: key, queryFn: () => api<AutoTag[]>('/autotagging') })

  return (
    <Section plain legend="Auto Tagging">
      {rules.error && <Alert kind="danger">{rules.error.message}</Alert>}
      <div className={styles.grid}>
        {rules.data?.map((r) => (
          <button key={r.id} type="button" className={styles.card} onClick={() => setEditing(r)}>
            <span className={styles.name}>{r.name}</span>
            <span className={styles.tags}>
              {r.tags.split(',').map((t) => (
                <span key={t} className={styles.tag}>
                  {t}
                </span>
              ))}
            </span>
          </button>
        ))}
        <button
          type="button"
          className={`${styles.card} ${styles.add}`}
          aria-label="Add auto tagging rule"
          onClick={() => setEditing(blank)}
        >
          <Plus size={32} />
        </button>
      </div>
      {editing && (
        <AutoTagModal key={editing.id} initial={editing} onClose={() => setEditing(null)} />
      )}
    </Section>
  )
}

function AutoTagModal({ initial, onClose }: { initial: AutoTag; onClose: () => void }) {
  const client = useQueryClient()
  const isNew = initial.id === 0
  const [rule, setRule] = useState(initial)
  const [confirming, setConfirming] = useState(false)
  const bookProfiles = useBookProfiles('book')
  const audiobookProfiles = useBookProfiles('audiobook')
  const profiles = [
    ...(rule.mediaType === 'audiobook' ? [] : (bookProfiles.data ?? [])),
    ...(rule.mediaType === 'book' ? [] : (audiobookProfiles.data ?? [])),
  ]
  const set = (patch: Partial<AutoTag>) => setRule((r) => ({ ...r, ...patch }))
  const done = () => {
    for (const queryKey of [key, tagsKey, booksKey]) void client.invalidateQueries({ queryKey })
    onClose()
  }
  const save = useMutation({
    mutationFn: () =>
      isNew ? post('/autotagging', rule) : put(`/autotagging/${initial.id}`, rule),
    onSuccess: done,
  })
  const remove = useMutation({
    mutationFn: () => del(`/autotagging/${initial.id}`),
    onSuccess: done,
  })
  const error = save.error ?? remove.error
  const fieldErrors = error instanceof ApiError ? error.fieldErrors : {}
  const text = (field: 'author' | 'series' | 'title' | 'language', label: string, help: string) => (
    <FormGroup label={label} help={help}>
      {(id) => (
        <TextInput id={id} value={rule[field]} onChange={(e) => set({ [field]: e.target.value })} />
      )}
    </FormGroup>
  )
  const year = (field: 'yearFrom' | 'yearTo', label: string) => (
    <FormGroup label={label}>
      {(id) => (
        <TextInput
          id={id}
          type="number"
          value={rule[field] ?? ''}
          onChange={(e) => set({ [field]: e.target.value === '' ? null : Number(e.target.value) })}
        />
      )}
    </FormGroup>
  )

  return (
    <Modal
      title={isNew ? 'Add Auto Tagging Rule' : 'Edit Auto Tagging Rule'}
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
                {confirming ? 'Confirm delete' : 'Delete'}
              </Button>
            )}
          </div>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" busy={save.isPending} onClick={() => save.mutate()}>
            Save
          </Button>
        </>
      }
    >
      {error && <Alert kind="danger">{fieldErrors.conditions?.[0] ?? error.message}</Alert>}
      <FormGroup label="Name" error={fieldErrors.name?.[0]}>
        {(id) => (
          <TextInput id={id} value={rule.name} onChange={(e) => set({ name: e.target.value })} />
        )}
      </FormGroup>
      <TagInput
        value={rule.tags}
        onChange={(tags) => set({ tags })}
        help="Given to every book that matches all the conditions below."
        error={fieldErrors.tags?.[0]}
      />
      <FormGroup label="">
        {() => (
          <CheckInput
            label="Remove the tags from books that do not match"
            checked={rule.removeTags}
            onChange={(e) => set({ removeTags: e.target.checked })}
          />
        )}
      </FormGroup>
      <FormGroup label="Media Type">
        {(id) => (
          <SelectInput
            id={id}
            value={rule.mediaType ?? ''}
            onChange={(e) =>
              set({
                mediaType: (e.target.value || null) as AutoTag['mediaType'],
                qualityProfileId: null,
              })
            }
          >
            <option value="">Any</option>
            <option value="book">Books</option>
            <option value="audiobook">Audiobooks</option>
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label="Quality Profile">
        {(id) => (
          <SelectInput
            id={id}
            value={rule.qualityProfileId ?? ''}
            onChange={(e) => set({ qualityProfileId: Number(e.target.value) || null })}
          >
            <option value="">Any</option>
            {profiles.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      {text('author', 'Author', 'Full name.')}
      {text('series', 'Series', 'Full name.')}
      {text('title', 'Title', 'Text the title contains.')}
      {text('language', 'Language', 'Three-letter code, such as eng or nor.')}
      {year('yearFrom', 'First Year')}
      {year('yearTo', 'Last Year')}
    </Modal>
  )
}
