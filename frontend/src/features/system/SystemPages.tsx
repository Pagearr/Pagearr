import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Download, Play, RefreshCw, RotateCcw, Trash2, Upload } from 'lucide-react'
import { useRef, useState } from 'react'
import { api, ApiError, del, post } from '../../api/client'
import type { BackupFile, LogFile, ScheduledTask } from '../../api/types'
import { useCommand } from '../../app/useCommand'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { SelectInput } from '../../components/Form'
import { Page, Section, ToolbarButton } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { formatBytes, formatDateTime, formatInterval } from '../../utils/format'
import styles from './System.module.css'

export function TasksPage() {
  const tasks = useQuery({
    queryKey: ['system', 'tasks'],
    queryFn: () => api<ScheduledTask[]>('/system/task'),
    refetchInterval: 5000,
  })

  return (
    <Page title="Tasks">
      <Section legend="Scheduled">
        {tasks.error && <Alert kind="danger">{tasks.error.message}</Alert>}
        <Table columns={['Name', 'Interval', 'Last Execution', 'Next Execution', '']}>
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
        {task.displayName} {command.error && <Label kind="danger">{command.error.message}</Label>}
      </Cell>
      <Cell>{formatInterval(task.intervalMinutes)}</Cell>
      <Cell>{formatDateTime(task.lastExecution)}</Cell>
      <Cell>
        {running ? <Label kind="primary">Running</Label> : formatDateTime(task.nextExecution)}
      </Cell>
      <Cell>
        <IconButton
          title={`Run ${task.displayName} now`}
          disabled={running}
          onClick={() => command.run(undefined)}
        >
          {running ? <RefreshCw size={16} className={styles.spin} /> : <Play size={16} />}
        </IconButton>
      </Cell>
    </tr>
  )
}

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
      const response = await fetch('/api/v1/system/backup/restore/upload', {
        method: 'POST',
        body,
        credentials: 'same-origin',
      })
      if (!response.ok) {
        const problem = await response.json().catch(() => null)
        throw new ApiError(response.status, problem?.detail ?? 'Upload failed')
      }
    },
    onSuccess: () => setRestored(true),
  })
  const restart = useMutation({ mutationFn: () => post('/system/restart') })
  const error = create.error ?? remove.error ?? restore.error ?? upload.error

  return (
    <Page
      title="Backup"
      toolbar={
        <>
          <ToolbarButton
            icon={<Download size={20} />}
            label="Backup Now"
            onClick={() => create.mutate()}
            disabled={create.isPending}
          />
          <ToolbarButton
            icon={<Upload size={20} />}
            label="Restore Backup"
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
        onChange={(e) => {
          const f = e.target.files?.[0]
          if (
            f &&
            confirm(
              `Restore ${f.name}? The current database is replaced after a restart (a copy is kept).`,
            )
          )
            upload.mutate(f)
          e.target.value = ''
        }}
      />
      {error && <Alert kind="danger">{error.message}</Alert>}
      {restored && (
        <Alert kind="warning">
          The backup is ready to restore. It is applied when Pagearr restarts.{' '}
          <Button
            icon={<RotateCcw size={14} />}
            busy={restart.isPending}
            onClick={() => restart.mutate()}
          >
            Restart now
          </Button>
          {restart.isSuccess &&
            ' Pagearr is stopping. In Docker it starts again by itself (restart policy); otherwise start it again.'}
        </Alert>
      )}
      <p className={styles.intro}>
        Pagearr backs up its database every 7 days and keeps scheduled backups for 28 days. Backups
        are stored in the config folder under <code>Backups</code>.
      </p>
      <Table columns={['', 'Name', 'Size', 'Time', '']}>
        {backups.data?.map((b) => (
          <tr key={b.name}>
            <Cell>
              <Label kind={b.type === 'manual' ? 'primary' : 'default'}>{b.type}</Label>
            </Cell>
            <Cell>
              <a href={`/api/v1/system/backup/${encodeURIComponent(b.name)}`}>{b.name}</a>
            </Cell>
            <Cell>{formatBytes(b.size)}</Cell>
            <Cell>{formatDateTime(b.time)}</Cell>
            <Cell className={styles.actions}>
              <IconButton
                title="Restore"
                onClick={() => {
                  if (
                    confirm(
                      `Restore ${b.name}? The current database is replaced after a restart (a copy is kept).`,
                    )
                  )
                    restore.mutate(b.name)
                }}
              >
                <RotateCcw size={16} />
              </IconButton>
              <IconButton
                title="Delete"
                onClick={() => {
                  if (confirm(`Delete backup ${b.name}?`)) remove.mutate(b.name)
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

export function LogsPage() {
  const files = useQuery({
    queryKey: ['system', 'logs'],
    queryFn: () => api<LogFile[]>('/log/file'),
  })
  const [selected, setSelected] = useState<string | null>(null)
  const name = selected ?? files.data?.[0]?.filename ?? null
  const content = useQuery({
    queryKey: ['system', 'logs', name],
    enabled: !!name,
    queryFn: async () => {
      const response = await fetch(`/api/v1/log/file/${encodeURIComponent(name!)}`, {
        credentials: 'same-origin',
      })
      if (!response.ok) throw new Error(`Could not load ${name}`)
      return response.text()
    },
  })
  const lines = (content.data ?? '').split('\n').filter(Boolean).reverse().slice(0, 1000)

  return (
    <Page
      title="Logs"
      toolbar={
        <ToolbarButton
          icon={<RefreshCw size={20} />}
          label="Refresh"
          onClick={() => void content.refetch()}
        />
      }
    >
      {files.error && <Alert kind="danger">{files.error.message}</Alert>}
      <div className={styles.logHeader}>
        <SelectInput
          aria-label="Log file"
          value={name ?? ''}
          onChange={(e) => setSelected(e.target.value)}
        >
          {files.data?.map((f) => (
            <option key={f.filename} value={f.filename}>
              {f.filename} ({formatBytes(f.size)})
            </option>
          ))}
        </SelectInput>
        {name && (
          <a href={`/api/v1/log/file/${encodeURIComponent(name)}`} download={name}>
            Download
          </a>
        )}
      </div>
      <p className={styles.intro}>
        Newest first, last 1000 lines. API keys and passwords are removed before logging.
      </p>
      <pre className={styles.log}>
        {lines.map((line, i) => (
          <div key={i} data-level={line.split('|')[1]}>
            {line}
          </div>
        ))}
      </pre>
    </Page>
  )
}
