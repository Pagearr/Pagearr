import { useQuery } from '@tanstack/react-query'
import { Copy, RefreshCw, ScrollText } from 'lucide-react'
import { Fragment, useState } from 'react'
import { apiUrl, api } from '../../api/client'
import type { LogFile } from '../../api/types'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { SelectInput, TextInput } from '../../components/Form'
import { Page, ToolbarButton } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { copyText } from '../../utils/clipboard'
import { formatBytes } from '../../utils/format'
import { atLeast, levelOrder, parseLog, type LogEntry } from './logParser'
import activity from '../activity/Activity.module.css'
import styles from './System.module.css'
import { t, tn } from '../../i18n'

const levelKind = (level: string) =>
  atLeast(level, 'Error')
    ? 'danger'
    : level === 'Warn'
      ? 'warning'
      : level === 'Info'
        ? 'primary'
        : 'default'

const shown = 1000

/**
 * Sonarr-style log viewer over the rolling log files. "Events" is the same view fixed to warnings and errors.
 */
export function LogsPage({ events = false }: { events?: boolean }) {
  const files = useQuery({
    queryKey: ['system', 'logs'],
    queryFn: () => api<LogFile[]>('/log/file'),
  })
  const [selected, setSelected] = useState<string | null>(null)
  const [level, setLevel] = useState(events ? 'Warn' : 'Info')
  const [component, setComponent] = useState('')
  const [search, setSearch] = useState('')
  const [open, setOpen] = useState<number | null>(null)
  const name = selected ?? files.data?.[0]?.filename ?? null
  const content = useQuery({
    queryKey: ['system', 'logs', name],
    enabled: !!name,
    queryFn: async () => {
      const response = await fetch(apiUrl(`/log/file/${encodeURIComponent(name!)}`), {
        credentials: 'same-origin',
      })
      if (!response.ok) throw new Error(t('Could not load {name}', { name: name ?? '' }))
      return response.text()
    },
  })
  const entries = parseLog(content.data ?? '')
  const components = [...new Set(entries.map((e) => e.component))].sort()
  const term = search.trim().toLowerCase()
  const filtered = entries.filter(
    (e) =>
      atLeast(e.level, level) &&
      (!component || e.component === component) &&
      (!term || `${e.message}\n${e.details}`.toLowerCase().includes(term)),
  )
  const copy = (e: LogEntry) =>
    void copyText(
      `${e.time}|${e.level}|${e.component}|${e.message}${e.details ? `\n${e.details}` : ''}`,
    )

  return (
    <Page
      title={events ? t('Events') : t('Logs')}
      toolbar={
        <ToolbarButton
          icon={<RefreshCw size={20} />}
          label={t('Refresh')}
          onClick={() => {
            void files.refetch()
            void content.refetch()
          }}
        />
      }
    >
      {(files.error ?? content.error) && (
        <Alert kind="danger">{(files.error ?? content.error)!.message}</Alert>
      )}
      <div className={activity.filters}>
        <SelectInput
          aria-label={t('Log file')}
          value={name ?? ''}
          onChange={(e) => setSelected(e.target.value)}
        >
          {files.data?.map((f) => (
            <option key={f.filename} value={f.filename}>
              {f.filename} ({formatBytes(f.size)})
            </option>
          ))}
        </SelectInput>
        <SelectInput
          aria-label={t('Minimum level')}
          value={level}
          onChange={(e) => setLevel(e.target.value)}
        >
          {levelOrder
            .filter((l) => !events || atLeast(l, 'Warn'))
            .map((l) => (
              <option key={l} value={l}>
                {t('{level} and above', { level: l })}
              </option>
            ))}
        </SelectInput>
        <SelectInput
          aria-label={t('Component')}
          value={component}
          onChange={(e) => setComponent(e.target.value)}
        >
          <option value="">{t('All components')}</option>
          {components.map((c) => (
            <option key={c} value={c}>
              {c}
            </option>
          ))}
        </SelectInput>
        <TextInput
          type="search"
          aria-label={t('Search log')}
          placeholder={t('Search messages')}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        {name && (
          <a href={apiUrl(`/log/file/${encodeURIComponent(name)}`)} download={name}>
            {t('Download')}
          </a>
        )}
      </div>
      <p className={styles.intro}>
        {filtered.length > shown
          ? t('Newest {shown} of {count} entries.', { shown, count: filtered.length })
          : tn('{count} entry.', '{count} entries.', filtered.length)}{' '}
        {t(
          'A new file starts every day; old files are removed by housekeeping. API keys and passwords are removed before logging.',
        )}
      </p>
      {content.data !== undefined && filtered.length === 0 && (
        <EmptyState
          icon={<ScrollText size={28} />}
          title={events ? t('No warnings or errors') : t('No matching log entries')}
        />
      )}
      {filtered.length > 0 && (
        <Table columns={[t('Level'), t('Time'), t('Component'), t('Message'), '']}>
          {filtered.slice(0, shown).map((e, i) => (
            <Fragment key={i}>
              <tr
                className={activity.expand}
                onClick={() => setOpen(open === i ? null : i)}
                aria-expanded={open === i}
              >
                <Cell>
                  <Label kind={levelKind(e.level)}>{e.level}</Label>
                </Cell>
                <Cell className={activity.nowrap}>{e.time}</Cell>
                <Cell>{e.component}</Cell>
                <Cell>
                  {e.message}
                  {e.details && <span className={activity.muted}> {t('(details)')}</span>}
                </Cell>
                <Cell className={activity.actions} onClick={(ev) => ev.stopPropagation()}>
                  <IconButton title={t('Copy')} onClick={() => copy(e)}>
                    <Copy size={14} />
                  </IconButton>
                </Cell>
              </tr>
              {open === i && (
                <tr className={activity.details}>
                  <td colSpan={5}>{e.details || e.message}</td>
                </tr>
              )}
            </Fragment>
          ))}
        </Table>
      )}
    </Page>
  )
}
