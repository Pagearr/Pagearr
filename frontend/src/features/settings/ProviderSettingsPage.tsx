import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ChevronDown, ListChecks, Plus, Settings2 } from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { api, ApiError, del, post, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page, ToolbarButton } from '../../components/Page'
import { TagInput } from '../../components/TagInput'
import { RemotePathMappings } from '../activity/BookActivity'
import { buildInput, initialValues } from './providerHelpers'
import { DownloadClientOptionsSection, IndexerOptionsSection } from './OptionsSections'
import type {
  FieldSchema,
  ProviderInput,
  ProviderKind,
  ProviderResource,
  TestResult,
} from './providerTypes'
import styles from './Providers.module.css'
import { useShowAdvanced } from './useShowAdvanced'

const titles: Record<ProviderKind, string> = {
  indexer: 'Indexers',
  downloadclient: 'Download Clients',
  notification: 'Connect',
  metadata: 'Metadata',
}

const pickerIntros: Partial<Record<ProviderKind, string>> = {
  indexer:
    'Pagearr supports any indexer that uses the Newznab standard, as well as other indexers listed below. For more information on the individual indexers, click on the More Info buttons.',
  downloadclient:
    'Pagearr supports many popular torrent and usenet download clients. For more information on the individual download clients, click on the More Info buttons.',
}

const addTitles: Record<ProviderKind, string> = {
  indexer: 'Add Indexer',
  downloadclient: 'Add Download Client',
  notification: 'Add Connection',
  metadata: 'Add Metadata',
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

  const [advanced, setAdvanced] = useShowAdvanced()
  const client = useQueryClient()
  const testAll = useMutation({
    mutationFn: () =>
      post<{ id: number; name: string; isValid: boolean; message: string | null }[]>(
        `/${kind}/testall`,
        {},
      ),
    onSettled: () => client.invalidateQueries({ queryKey: ['provider', kind] }),
  })
  const failed = testAll.data?.filter((r) => !r.isValid) ?? []

  return (
    <Page
      title={titles[kind]}
      toolbar={
        <>
          {/* Testing notifications sends messages, so those are tested one at a time. */}
          {kind !== 'notification' && (
            <ToolbarButton
              icon={<ListChecks size={20} />}
              label={testAll.isPending ? 'Testing...' : 'Test All'}
              disabled={testAll.isPending || !list.data?.length}
              onClick={() => testAll.mutate()}
            />
          )}
          <ToolbarButton
            icon={<Settings2 size={20} />}
            label={advanced ? 'Hide Advanced' : 'Show Advanced'}
            onClick={() => setAdvanced(!advanced)}
          />
        </>
      }
    >
      {testAll.error && <Alert kind="danger">{testAll.error.message}</Alert>}
      {!!testAll.data?.length && failed.length === 0 && (
        <Alert kind="success">
          {testAll.data.length === 1
            ? 'The test succeeded.'
            : `All ${testAll.data.length} tests succeeded.`}
        </Alert>
      )}
      {failed.map((r) => (
        <Alert key={r.id} kind="danger">
          {r.name}: {r.message ?? 'Test failed'}
        </Alert>
      ))}
      <p>{intros[kind]}</p>
      {list.error && <Alert kind="danger">{list.error.message}</Alert>}
      <div className={styles.grid}>
        {list.data?.map((p) => (
          <button key={p.id} type="button" className={styles.card} onClick={() => setEditing(p)}>
            <span className={styles.name}>{p.name}</span>
            <span className={styles.muted}>{p.implementationName}</span>
            <span className={styles.labels}>
              {kind === 'indexer' ? (
                <>
                  {p.enableRss && <Label on>RSS</Label>}
                  {p.enableAutomaticSearch && <Label on>Automatic Search</Label>}
                  {p.enableInteractiveSearch && <Label on>Interactive Search</Label>}
                  {!p.enableRss && !p.enableAutomaticSearch && !p.enableInteractiveSearch && (
                    <Label>Disabled</Label>
                  )}
                </>
              ) : (
                <Label on={p.enabled}>{p.enabled ? 'Enabled' : 'Disabled'}</Label>
              )}
              {kind !== 'notification' && p.priority !== 25 && (
                <Label>Priority: {p.priority}</Label>
              )}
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
      {kind === 'indexer' && <IndexerOptionsSection />}
      {kind === 'downloadclient' && (
        <>
          <DownloadClientOptionsSection />
          <RemotePathMappings />
        </>
      )}
      {picking && (
        <PickerModal
          kind={kind}
          onClose={() => setPicking(false)}
          onPick={(t) => {
            setPicking(false)
            setEditing(t)
          }}
        />
      )}
      {editing && (
        <EditModal
          key={editing.id}
          kind={kind}
          provider={editing}
          advanced={advanced}
          onClose={() => setEditing(null)}
        />
      )}
    </Page>
  )
}

function Label({ on, children }: { on?: boolean; children: ReactNode }) {
  return <span className={`${styles.label} ${on ? styles.labelOn : ''}`}>{children}</span>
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
  const all = schema.data ?? []
  const groups: [string, ProviderResource[]][] =
    kind === 'indexer' || kind === 'downloadclient'
      ? [
          ['Usenet', all.filter((t) => t.protocol === 'usenet')],
          ['Torrents', all.filter((t) => t.protocol === 'torrent')],
          ['Other', all.filter((t) => t.protocol === null)],
        ]
      : [['Other', all]]
  return (
    <Modal
      title={addTitles[kind]}
      onClose={onClose}
      wide
      footer={<Button onClick={onClose}>Close</Button>}
    >
      {schema.error && <Alert kind="danger">{schema.error.message}</Alert>}
      {pickerIntros[kind] && <Alert>{pickerIntros[kind]}</Alert>}
      {groups.map(([heading, items]) =>
        items.length === 0 ? null : (
          <div key={heading}>
            {groups.length > 1 && <h3 className={styles.heading}>{heading}</h3>}
            <div className={styles.pickGrid}>
              {items.map((t) => (
                <PickCard key={t.implementation} t={t} onPick={onPick} />
              ))}
            </div>
          </div>
        ),
      )}
    </Modal>
  )
}

function PickCard({ t, onPick }: { t: ProviderResource; onPick: (t: ProviderResource) => void }) {
  const [open, setOpen] = useState(false)
  const custom = () => onPick({ ...t, name: t.implementationName })
  const hasPresets = !!t.presets && t.presets.length > 0
  return (
    <div className={styles.pickCard}>
      <button type="button" className={styles.pickName} onClick={custom}>
        {t.implementationName}
      </button>
      <div className={styles.pickActions}>
        {hasPresets && (
          <>
            <button type="button" className={styles.pickAction} onClick={custom}>
              Custom
            </button>
            <div className={styles.presets}>
              <button type="button" className={styles.pickAction} onClick={() => setOpen(!open)}>
                Presets <ChevronDown size={12} />
              </button>
              {open && (
                <div className={styles.presetMenu}>
                  {t.presets!.map((p) => (
                    <button
                      key={p.name}
                      type="button"
                      onClick={() => onPick({ ...t, name: p.name, fields: p.fields })}
                    >
                      {p.name}
                    </button>
                  ))}
                </div>
              )}
            </div>
          </>
        )}
        {t.infoLink && (
          <a className={styles.pickAction} href={t.infoLink} target="_blank" rel="noreferrer">
            More Info
          </a>
        )}
      </div>
    </div>
  )
}

function EditModal({
  kind,
  provider,
  advanced,
  onClose,
}: {
  kind: ProviderKind
  provider: ProviderResource
  advanced: boolean
  onClose: () => void
}) {
  const client = useQueryClient()
  const isNew = provider.id === 0
  const [name, setName] = useState(provider.name)
  const [enabled, setEnabled] = useState(provider.enabled)
  const [priority, setPriority] = useState(provider.priority || 25)
  const [rss, setRss] = useState(provider.enableRss ?? true)
  const [autoSearch, setAutoSearch] = useState(provider.enableAutomaticSearch ?? true)
  const [interactive, setInteractive] = useState(provider.enableInteractiveSearch ?? true)
  const [clientId, setClientId] = useState(provider.downloadClientId ?? 0)
  const [removeCompleted, setRemoveCompleted] = useState(provider.removeCompletedDownloads ?? true)
  const [removeFailed, setRemoveFailed] = useState(provider.removeFailedDownloads ?? true)
  const [tags, setTags] = useState(provider.tags ?? '')
  const clients = useQuery({
    queryKey: ['provider', 'downloadclient'],
    queryFn: () => api<ProviderResource[]>('/downloadclient'),
    enabled: kind === 'indexer',
  })
  const [values, setValues] = useState(() => initialValues(provider.fields))
  const [confirming, setConfirming] = useState(false)
  const [result, setResult] = useState<TestResult | null>(null)

  const input = (): ProviderInput =>
    kind === 'indexer'
      ? buildInput(provider, name, rss || autoSearch || interactive, priority, values, {
          enableRss: rss,
          enableAutomaticSearch: autoSearch,
          enableInteractiveSearch: interactive,
          downloadClientId: clientId,
          tags,
        })
      : buildInput(
          provider,
          name,
          enabled,
          priority,
          values,
          kind === 'downloadclient'
            ? {
                removeCompletedDownloads: removeCompleted,
                removeFailedDownloads: removeFailed,
                tags,
              }
            : { tags },
        )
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
  const check = (label: string, value: boolean, set: (v: boolean) => void, help?: string) => (
    <FormGroup label="" help={help}>
      {() => <CheckInput label={label} checked={value} onChange={(e) => set(e.target.checked)} />}
    </FormGroup>
  )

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
      {kind === 'indexer' ? (
        <>
          {check(
            'Enable RSS',
            rss,
            setRss,
            'Will be used when Pagearr periodically looks for releases via RSS Sync',
          )}
          {check(
            'Enable Automatic Search',
            autoSearch,
            setAutoSearch,
            'Will be used when automatic searches are performed via the UI or by Pagearr',
          )}
          {check(
            'Enable Interactive Search',
            interactive,
            setInteractive,
            'Will be used when interactive search is used',
          )}
        </>
      ) : (
        check('Enable', enabled, setEnabled)
      )}
      {visible.filter((f) => !isTrigger(f)).map(renderField)}
      {visible.some(isTrigger) && (
        <>
          <h3 className={styles.heading}>Notification triggers</h3>
          {visible.filter(isTrigger).map(renderField)}
        </>
      )}
      {advanced && kind !== 'notification' && (
        <FormGroup
          label={kind === 'downloadclient' ? 'Client Priority' : 'Indexer Priority'}
          help={
            kind === 'downloadclient'
              ? 'Prioritize multiple Download Clients. Round-Robin is used for clients with the same priority.'
              : kind === 'indexer'
                ? 'Indexer Priority from 1 (Highest) to 50 (Lowest). Default: 25. Used when grabbing releases as a tiebreaker for otherwise equal releases, Pagearr will still use all enabled indexers for RSS Sync and Searching'
                : '1 is used first'
          }
          error={fieldError('priority')}
        >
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
      {advanced && kind === 'indexer' && (
        <FormGroup
          label="Download Client"
          help="Specify which download client is used for grabs from this indexer"
        >
          {(id) => (
            <SelectInput
              id={id}
              value={clientId}
              onChange={(e) => setClientId(Number(e.target.value))}
            >
              <option value={0}>Any</option>
              {clients.data?.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name}
                </option>
              ))}
            </SelectInput>
          )}
        </FormGroup>
      )}
      {kind === 'downloadclient' && (
        <>
          {check(
            'Remove Completed',
            removeCompleted,
            setRemoveCompleted,
            'Remove imported downloads from download client history',
          )}
          {check(
            'Remove Failed',
            removeFailed,
            setRemoveFailed,
            'Remove failed downloads from download client history',
          )}
        </>
      )}
      {kind !== 'metadata' && (
        <TagInput
          value={tags}
          onChange={setTags}
          help="Only used for books with a matching tag. Leave blank to use it for all books."
        />
      )}
    </Modal>
  )
}

/** Select values arrive as strings; keep numeric options numeric. */
function coerce(f: FieldSchema, raw: string): string | number {
  return f.selectOptions?.some((o) => typeof o.value === 'number') ? Number(raw) : raw
}
