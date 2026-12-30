import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Download, Play, RefreshCw, RotateCcw, Trash2, Upload } from 'lucide-react'
import { useRef, useState } from 'react'
import { apiUrl, api, ApiError, del, post } from '../../api/client'
import type { BackupFile, ScheduledTask } from '../../api/types'
import { useCommand } from '../../app/useCommand'
import { Alert } from '../../components/Alert'
import { confirmAction } from '../../components/confirmAction'
import { Button } from '../../components/Button'
import { Page, Section, ToolbarButton } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { formatBytes, formatDateTime, formatInterval } from '../../utils/format'
import styles from './System.module.css'
import { t, ts, tx } from '../../i18n'

export function TasksPage() {
  const tasks = useQuery({
    queryKey: ['system', 'tasks'],
    queryFn: () => api<ScheduledTask[]>('/system/task'),
    refetchInterval: 5000,
  })

  return (
    <Page title={t('Tasks')}>
      <Section legend={t('Scheduled')}>
        {tasks.error && <Alert kind="danger">{tasks.error.message}</Alert>}
        <Table columns={[t('Name'), t('Interval'), t('Last Execution'), t('Next Execution'), '']}>
          {tasks.data?.map((t) => (
            <TaskRow key={t.name} task={t} />
          ))}
        </Table>
      </Section>
    </Page>
  )
}

function TaskRow({ task }: { task: ScheduledTask }) {
  const command = useCommand(task.name, [['system', 'tasks']])
  const running = task.isRunning || command.running
  return (
    <tr>
      <Cell>
        {ts(task.displayName)}{' '}
        {command.error && <Label kind="danger">{command.error.message}</Label>}
      </Cell>
      <Cell>{formatInterval(task.intervalMinutes)}</Cell>
      <Cell>{formatDateTime(task.lastExecution)}</Cell>
      <Cell>
        {running ? (
          <Label kind="primary">{t('Running')}</Label>
        ) : task.intervalMinutes === 0 ? (
          '-'
        ) : (
          formatDateTime(task.nextExecution)
        )}
      </Cell>
      <Cell>
        <IconButton
          title={t('Run {name} now', { name: ts(task.displayName) })}
          disabled={running}
          onClick={() => command.run(undefined)}
        >
          {running ? <RefreshCw size={16} className={styles.spin} /> : <Play size={16} />}
        </IconButton>
      </Cell>
    </tr>
  )
}

const confirmRestore = (name: string) =>
  confirmAction({
    title: t('Restore Backup'),
    message: t(
      'Restore {name}? The current database is replaced after a restart (a copy is kept).',
      { name },
    ),
    confirmLabel: t('Restore'),
    danger: true,
  })

export function BackupPage() {
  const client = useQueryClient()
  const backups = useQuery({
    queryKey: ['system', 'backup'],
    queryFn: () => api<BackupFile[]>('/system/backup'),
  })
  const [restored, setRestored] = useState(false)
  const file = useRef<HTMLInputElement>(null)
  const refresh = () => client.invalidateQueries({ queryKey: ['system', 'backup'] })

  const create = useMutation({ mutationFn: () => post('/system/backup'), onSettled: refresh })
  const remove = useMutation({
    mutationFn: (name: string) => del(`/system/backup/${encodeURIComponent(name)}`),
    onSettled: refresh,
  })
  const restore = useMutation({
    mutationFn: (name: string) => post(`/system/backup/restore/${encodeURIComponent(name)}`),
    onSuccess: () => setRestored(true),
  })
  const upload = useMutation({
    mutationFn: async (f: File) => {
      const body = new FormData()
      body.append('file', f)
      const response = await fetch(apiUrl('/system/backup/restore/upload'), {
        method: 'POST',
        body,
        credentials: 'same-origin',
      })
      if (!response.ok) {
        const problem = await response.json().catch(() => null)
        throw new ApiError(
          response.status,
          problem?.detail ? ts(problem.detail) : t('Upload failed'),
        )
      }
    },
    onSuccess: () => setRestored(true),
  })
  const restart = useMutation({ mutationFn: () => post('/system/restart') })
  const error = create.error ?? remove.error ?? restore.error ?? upload.error

  return (
    <Page
      title={t('Backup')}
      toolbar={
        <>
          <ToolbarButton
            icon={<Download size={20} />}
            label={t('Backup Now')}
            onClick={() => create.mutate()}
            disabled={create.isPending}
          />
          <ToolbarButton
            icon={<Upload size={20} />}
            label={t('Restore Backup')}
            onClick={() => file.current?.click()}
          />
        </>
      }
    >
      <input
        ref={file}
        type="file"
        accept=".zip"
        hidden
        onChange={async (e) => {
          const f = e.target.files?.[0]
          e.target.value = ''
          if (f && (await confirmRestore(f.name))) upload.mutate(f)
        }}
      />
      {error && <Alert kind="danger">{error.message}</Alert>}
      {restored && (
        <Alert kind="warning">
          {t('The backup is ready to restore. It is applied when Pagearr restarts.')}{' '}
          <Button
            icon={<RotateCcw size={14} />}
            busy={restart.isPending}
            onClick={() => restart.mutate()}
          >
            {t('Restart now')}
          </Button>
          {restart.isSuccess &&
            ` ${t('Pagearr is stopping. In Docker it starts again by itself (restart policy); otherwise start it again.')}`}
        </Alert>
      )}
      <p className={styles.intro}>
        {tx(
          'Pagearr backs up its database on a schedule and before every upgrade that changes it. Choose how often under Settings > General. Backups are stored in the config folder under {folder}.',
          { folder: <code>Backups</code> },
        )}
      </p>
      <Table columns={['', t('Name'), t('Size'), t('Time'), '']}>
        {backups.data?.map((b) => (
          <tr key={b.name}>
            <Cell>
              <Label kind={b.type === 'manual' ? 'primary' : 'default'}>{b.type}</Label>
            </Cell>
            <Cell>
              <a href={apiUrl(`/system/backup/${encodeURIComponent(b.name)}`)}>{b.name}</a>
            </Cell>
            <Cell>{formatBytes(b.size)}</Cell>
            <Cell>{formatDateTime(b.time)}</Cell>
            <Cell className={styles.actions}>
              <IconButton
                title={t('Restore')}
                onClick={async () => {
                  if (await confirmRestore(b.name)) restore.mutate(b.name)
                }}
              >
                <RotateCcw size={16} />
              </IconButton>
              <IconButton
                title={t('Delete')}
                onClick={async () => {
                  const ok = await confirmAction({
                    title: t('Delete Backup'),
                    message: t('Delete backup {name}?', { name: b.name }),
                    confirmLabel: t('Delete'),
                    danger: true,
                  })
                  if (ok) remove.mutate(b.name)
                }}
              >
                <Trash2 size={16} />
              </IconButton>
            </Cell>
          </tr>
        ))}
      </Table>
    </Page>
  )
}
