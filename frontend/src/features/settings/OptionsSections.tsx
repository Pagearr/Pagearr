import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, ApiError, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, TextInput } from '../../components/Form'
import { Section } from '../../components/Page'
import type { BackupOptions, DownloadClientOptions, IndexerOptions } from './providerTypes'
import styles from './Providers.module.css'
import { t } from '../../i18n'

/** Loads /config/{name}, then renders the form once data is there. */
function useConfig<T>(name: string) {
  return useQuery({ queryKey: ['config', name], queryFn: () => api<T>(`/config/${name}`) })
}

function useSaveConfig<T>(name: string, draft: T) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => put<T>(`/config/${name}`, draft),
    onSuccess: (data) => client.setQueryData(['config', name], data),
  })
}

function SaveBar({
  save,
}: {
  save: { isPending: boolean; isSuccess: boolean; error: Error | null; mutate: () => void }
}) {
  return (
    <div className={styles.saveBar}>
      {save.error && <Alert kind="danger">{save.error.message}</Alert>}
      <Button variant="primary" busy={save.isPending} onClick={() => save.mutate()}>
        {t('Save')}
      </Button>
      {save.isSuccess && ` ${t('Saved')}`}
    </div>
  )
}

export function IndexerOptionsSection() {
  const q = useConfig<IndexerOptions>('indexer')
  if (q.error) return <Alert kind="danger">{q.error.message}</Alert>
  return q.data ? <IndexerOptionsForm initial={q.data} /> : null
}

function IndexerOptionsForm({ initial }: { initial: IndexerOptions }) {
  const [draft, setDraft] = useState(initial)
  const save = useSaveConfig('indexer', draft)
  const fieldErrors = save.error instanceof ApiError ? save.error.fieldErrors : {}
  const num = (key: keyof IndexerOptions, label: string, help: string) => (
    <FormGroup
      label={label}
      help={help}
      error={
        Object.entries(fieldErrors).find(([k]) => k.toLowerCase() === key.toLowerCase())?.[1]?.[0]
      }
    >
      {(id) => (
        <TextInput
          id={id}
          type="number"
          min={0}
          value={draft[key]}
          onChange={(e) => setDraft({ ...draft, [key]: Number(e.target.value) })}
        />
      )}
    </FormGroup>
  )
  return (
    <Section legend={t('Options')}>
      {num(
        'minimumAgeMinutes',
        t('Minimum Age (minutes)'),
        t(
          'Usenet only: Minimum age in minutes of NZBs before they are grabbed. Use this to give new releases time to propagate to your usenet provider.',
        ),
      )}
      {num(
        'retentionDays',
        t('Retention (days)'),
        t('Usenet only: Set to zero to set for unlimited retention'),
      )}
      {num(
        'maximumSizeMb',
        t('Maximum Size (MB)'),
        t('Maximum size for a release to be grabbed in MB. Set to zero to set to unlimited.'),
      )}
      {num(
        'rssSyncIntervalMinutes',
        'RSS Sync Interval (minutes)',
        t(
          'How often Pagearr reads new releases from your indexers, 10 to 120 minutes. Set to zero to disable (this will stop all automatic release grabbing from RSS).',
        ),
      )}
      <SaveBar save={save} />
    </Section>
  )
}

export function BackupOptionsSection() {
  const q = useConfig<BackupOptions>('backup')
  if (q.error) return <Alert kind="danger">{q.error.message}</Alert>
  return q.data ? <BackupOptionsForm initial={q.data} /> : null
}

function BackupOptionsForm({ initial }: { initial: BackupOptions }) {
  const [draft, setDraft] = useState(initial)
  const save = useSaveConfig('backup', draft)
  const days = (key: keyof BackupOptions, label: string, help: string, max: number) => (
    <FormGroup label={label} help={help}>
      {(id) => (
        <TextInput
          id={id}
          type="number"
          min={1}
          max={max}
          value={draft[key]}
          onChange={(e) => setDraft({ ...draft, [key]: Number(e.target.value) })}
        />
      )}
    </FormGroup>
  )
  return (
    <Section legend={t('Backups')}>
      {days('intervalDays', t('Interval (days)'), t('Days between automatic backups.'), 30)}
      {days(
        'retentionDays',
        t('Keep backups (days)'),
        t('Automatic backups older than this are deleted. Backups you made yourself are kept.'),
        3650,
      )}
      <SaveBar save={save} />
    </Section>
  )
}

export function DownloadClientOptionsSection() {
  const q = useConfig<DownloadClientOptions>('downloadclient')
  if (q.error) return <Alert kind="danger">{q.error.message}</Alert>
  return q.data ? <DownloadClientOptionsForm initial={q.data} /> : null
}

function DownloadClientOptionsForm({ initial }: { initial: DownloadClientOptions }) {
  const [draft, setDraft] = useState(initial)
  const save = useSaveConfig('downloadclient', draft)
  return (
    <>
      <Section legend={t('Completed Download Handling')}>
        <FormGroup
          label={t('Enable')}
          help={t('Automatically import completed downloads from download client')}
        >
          {() => (
            <CheckInput
              label={t('Enable')}
              checked={draft.enableCompletedDownloadHandling}
              onChange={(e) =>
                setDraft({ ...draft, enableCompletedDownloadHandling: e.target.checked })
              }
            />
          )}
        </FormGroup>
      </Section>
      <Section legend={t('Failed Download Handling')}>
        <FormGroup
          label={t('Redownload')}
          help={t('Automatically search for and attempt to download a different release')}
        >
          {() => (
            <CheckInput
              label={t('Redownload')}
              checked={draft.autoRedownloadFailed}
              onChange={(e) => setDraft({ ...draft, autoRedownloadFailed: e.target.checked })}
            />
          )}
        </FormGroup>
      </Section>
      <SaveBar save={save} />
    </>
  )
}
