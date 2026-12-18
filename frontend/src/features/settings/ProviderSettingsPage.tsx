import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Plus } from 'lucide-react'
import { useState } from 'react'
import { api, ApiError, del, post, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page } from '../../components/Page'
import { buildInput, initialValues } from './providerHelpers'
import type {
  FieldSchema,
  ProviderInput,
  ProviderKind,
  ProviderResource,
  TestResult,
} from './providerTypes'
import styles from './Providers.module.css'

const titles: Record<ProviderKind, string> = {
  indexer: 'Indexers',
  downloadclient: 'Download Clients',
  notification: 'Connect',
  metadata: 'Metadata',
}

const intros: Record<ProviderKind, string> = {
  indexer:
    'Pagearr searches these for book and audiobook releases. Add Prowlarr once to use all of its indexers.',
  downloadclient:
    "Grabbed releases are sent to the first enabled client for the protocol (torrent or usenet). Pagearr only tracks downloads in the client's category.",
  notification: 'Send a message when something happens.',
  metadata:
    'Book and audiobook details come from the first provider that answers. Open Library needs no account.',
}

export function ProviderSettingsPage({ kind }: { kind: ProviderKind }) {
  const [picking, setPicking] = useState(false)
  const [editing, setEditing] = useState<ProviderResource | null>(null)
  const list = useQuery({
    queryKey: ['provider', kind],
    queryFn: () => api<ProviderResource[]>(`/${kind}`),
  })

  return (
    <Page title={titles[kind]}>
      <p>{intros[kind]}</p>
      {list.error && <Alert kind="danger">{list.error.message}</Alert>}
      <div className={styles.grid}>
        {list.data?.map((p) => (
          <button key={p.id} type="button" className={styles.card} onClick={() => setEditing(p)}>
            <span className={styles.name}>{p.name}</span>
            <span className={styles.muted}>{p.implementationName}</span>
            <span className={styles.muted}>
              <span className={p.enabled ? styles.enabled : undefined}>
                {p.enabled ? 'Enabled' : 'Disabled'}
              </span>
              {kind !== 'notification' && ` · Priority ${p.priority}`}
            </span>
            {p.lastError && <span className={styles.warn}>{p.lastError}</span>}
            {p.disabledUntil && (
              <span className={styles.warn}>
                Paused until {new Date(p.disabledUntil).toLocaleString()}
              </span>
            )}
          </button>
        ))}
        <button
          type="button"
          className={`${styles.card} ${styles.add}`}
          aria-label="Add"
          onClick={() => setPicking(true)}
        >
          <Plus size={32} />
        </button>
      </div>
      {picking && (
        <PickerModal
          kind={kind}
          onClose={() => setPicking(false)}
          onPick={(t) => {
            setPicking(false)
            setEditing({ ...t, name: t.implementationName })
          }}
        />
      )}
      {editing && (
        <EditModal
          key={editing.id}
          kind={kind}
          provider={editing}
          onClose={() => setEditing(null)}
        />
      )}
    </Page>
  )
}

function PickerModal({
  kind,
  onClose,
  onPick,
}: {
  kind: ProviderKind
  onClose: () => void
  onPick: (t: ProviderResource) => void
}) {
  const schema = useQuery({
    queryKey: ['provider', kind, 'schema'],
    queryFn: () => api<ProviderResource[]>(`/${kind}/schema`),
  })
  return (
    <Modal title={`Add ${titles[kind]}`} onClose={onClose}>
      {schema.error && <Alert kind="danger">{schema.error.message}</Alert>}
      {schema.data?.map((t) => (
        <div key={t.implementation} className={styles.pickRow}>
          <button type="button" onClick={() => onPick(t)}>
            {t.implementationName}
          </button>
          {t.infoLink && (
            <a className={styles.link} href={t.infoLink} target="_blank" rel="noreferrer">
              More info
            </a>
          )}
        </div>
      ))}
    </Modal>
  )
}

function EditModal({
  kind,
  provider,
  onClose,
}: {
  kind: ProviderKind
  provider: ProviderResource
  onClose: () => void
}) {
  const client = useQueryClient()
  const isNew = provider.id === 0
  const [name, setName] = useState(provider.name)
  const [enabled, setEnabled] = useState(provider.enabled)
  const [priority, setPriority] = useState(provider.priority || 25)
  const [values, setValues] = useState(() => initialValues(provider.fields))
  const [advanced, setAdvanced] = useState(false)
  const [confirming, setConfirming] = useState(false)
  const [result, setResult] = useState<TestResult | null>(null)

  const input = (): ProviderInput => buildInput(provider, name, enabled, priority, values)
  const save = useMutation({
    mutationFn: () => (isNew ? post(`/${kind}`, input()) : put(`/${kind}/${provider.id}`, input())),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ['provider', kind] })
      onClose()
    },
  })
  const remove = useMutation({
    mutationFn: () => del(`/${kind}/${provider.id}`),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ['provider', kind] })
      onClose()
    },
  })
  const test = useMutation({
    mutationFn: () =>
      post<TestResult>(`/${kind}/test${isNew ? '' : `?id=${provider.id}`}`, input()),
    onMutate: () => setResult(null),
    onSuccess: setResult,
  })

  const error = save.error ?? remove.error ?? test.error
  const fieldErrors = error instanceof ApiError ? error.fieldErrors : {}
  const fieldError = (n: string) =>
    Object.entries(fieldErrors).find(([k]) => k.toLowerCase() === n.toLowerCase())?.[1]?.[0]
  const fields = [...provider.fields].sort((a, b) => a.order - b.order)
  const isTrigger = (f: FieldSchema) => kind === 'notification' && f.order >= 100
  const visible = fields.filter((f) => advanced || !f.advanced)
  const hasAdvanced = fields.some((f) => f.advanced)

  const renderField = (f: FieldSchema) => {
    const set = (v: unknown) => setValues((s) => ({ ...s, [f.name]: v }))
    const v = values[f.name]
    if (f.type === 'checkbox')
      return (
        <FormGroup key={f.name} label="" help={f.helpText} error={fieldError(f.name)}>
          {() => (
            <CheckInput
              label={f.label}
              checked={v === true}
              onChange={(e) => set(e.target.checked)}
            />
          )}
        </FormGroup>
      )
    return (
      <FormGroup key={f.name} label={f.label} help={f.helpText} error={fieldError(f.name)}>
        {(id) =>
          f.type === 'select' ? (
            <SelectInput
              id={id}
              value={String(v ?? '')}
              onChange={(e) => set(coerce(f, e.target.value))}
            >
              {f.selectOptions?.map((o) => (
                <option key={o.value} value={o.value}>
                  {o.label}
                </option>
              ))}
            </SelectInput>
          ) : (
            <TextInput
              id={id}
              type={f.type === 'password' ? 'password' : f.type === 'number' ? 'number' : 'text'}
              autoComplete={f.type === 'password' ? 'new-password' : undefined}
              placeholder={f.placeholder ?? undefined}
              value={String(v ?? '')}
              onChange={(e) =>
                set(
                  f.type === 'number'
                    ? e.target.value === ''
                      ? null
                      : Number(e.target.value)
                    : e.target.value,
                )
              }
            />
          )
        }
      </FormGroup>
    )
  }

  return (
    <Modal
      title={`${isNew ? 'Add' : 'Edit'} ${provider.implementationName}`}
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
            <Button busy={test.isPending} onClick={() => test.mutate()}>
              Test
            </Button>
          </div>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" busy={save.isPending} onClick={() => save.mutate()}>
            Save
          </Button>
        </>
      }
    >
      {error && <Alert kind="danger">{error.message}</Alert>}
      {result && (
        <Alert kind={result.isValid ? 'success' : 'danger'}>
          {result.isValid ? 'Test succeeded' : (result.message ?? 'Test failed')}
        </Alert>
      )}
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
      {kind !== 'notification' && (
        <FormGroup label="Priority" help="1 is used first" error={fieldError('priority')}>
          {(id) => (
            <TextInput
              id={id}
              type="number"
              min={1}
              max={50}
              value={priority}
              onChange={(e) => setPriority(Number(e.target.value))}
            />
          )}
        </FormGroup>
      )}
      {visible.filter((f) => !isTrigger(f)).map(renderField)}
      {visible.some(isTrigger) && (
        <>
          <h3 className={styles.heading}>Notification triggers</h3>
          {visible.filter(isTrigger).map(renderField)}
        </>
      )}
      {hasAdvanced && (
        <CheckInput
          label="Show advanced"
          checked={advanced}
          onChange={(e) => setAdvanced(e.target.checked)}
        />
      )}
    </Modal>
  )
}

/** Select values arrive as strings; keep numeric options numeric. */
function coerce(f: FieldSchema, raw: string): string | number {
  return f.selectOptions?.some((o) => typeof o.value === 'number') ? Number(raw) : raw
}
