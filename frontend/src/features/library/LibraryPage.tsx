import {
  ArrowDownWideNarrow,
  Bookmark,
  Funnel,
  LayoutGrid,
  ListChecks,
  Search,
  type LucideIcon,
} from 'lucide-react'
import { useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { CheckInput, DescriptionList } from '../../components/Form'
import { Page, ToolbarButton, ToolbarMenu } from '../../components/Page'
import { Cell, IconButton, SortHeader, Table } from '../../components/Table'
import { formatBytes, formatDate } from '../../utils/format'
import {
  arrange,
  jumpLetter,
  type CustomFilter,
  type FilterKey,
  type LibraryItem,
  type LibraryState,
  type SortKey,
} from './libraryItems'
import { CustomFilterModal } from './CustomFilterModal'
import styles from './Library.module.css'
import { t } from '../../i18n'

type View = 'posters' | 'overview' | 'table'
type Prefs = {
  view: View
  sort: SortKey
  descending: boolean
  filter: string
  custom: CustomFilter[]
}

const defaults: Prefs = {
  view: 'posters',
  sort: 'title',
  descending: false,
  filter: 'all',
  custom: [],
}

/** View, sort and filter are remembered per library in this browser. */
function usePrefs(name: string) {
  const key = `pagearr.library.${name}`
  const [prefs, setPrefs] = useState<Prefs>(() => {
    try {
      return { ...defaults, ...(JSON.parse(localStorage.getItem(key) ?? '{}') as Partial<Prefs>) }
    } catch {
      return defaults
    }
  })
  const update = (next: Partial<Prefs>) => {
    const merged = { ...prefs, ...next }
    setPrefs(merged)
    localStorage.setItem(key, JSON.stringify(merged))
  }
  return [prefs, update] as const
}

const views: { value: View; label: string }[] = [
  { value: 'posters', label: t('Posters') },
  { value: 'overview', label: t('Overview') },
  { value: 'table', label: t('Table') },
]

const customPrefix = 'custom:'
const editFilters = 'edit'
const filters: { value: FilterKey; label: string }[] = [
  { value: 'all', label: t('All') },
  { value: 'monitored', label: t('Monitored Only') },
  { value: 'unmonitored', label: t('Unmonitored Only') },
  { value: 'downloaded', label: t('Downloaded') },
  { value: 'missing', label: t('Missing') },
]

type Actions = {
  onToggleMonitored: (item: LibraryItem) => void
  onSearch?: (item: LibraryItem) => void
}

type Props = Actions & {
  title: string
  /** Route of the library, also the name its preferences are stored under. */
  route: string
  icon: LucideIcon
  items: LibraryItem[] | undefined
  toolbar: ReactNode
  empty: ReactNode
  error?: Error | null
  square?: boolean
  hasYear?: boolean
  /** Bulk actions for the selected ids; without it nothing can be selected. */
  bulk?: (ids: number[], clear: () => void) => ReactNode
  /** Legend text for the "downloaded" colour. */
  doneLabel?: string
}

/** Sonarr's SeriesIndex: posters, overview or table with sort, filter, jump bar and footer. */
export function LibraryPage(props: Props) {
  const { title, route, icon: Icon, items, toolbar, empty, error, square, hasYear } = props
  const [prefs, update] = usePrefs(route.slice(1))
  const { view, sort, descending, custom } = prefs
  const [editing, setEditing] = useState(false)
  const chosen = custom.find((f) => customPrefix + f.name === prefs.filter)
  // Falls back to everything when the saved filter was deleted.
  const filter: FilterKey | CustomFilter =
    chosen ?? filters.find((f) => f.value === prefs.filter)?.value ?? 'all'
  const shown = items && arrange(items, sort, descending, filter)
  // null = not selecting
  const [selection, setSelection] = useState<ReadonlySet<number> | null>(null)
  const selected = shown?.filter((i) => selection?.has(i.id)).map((i) => i.id) ?? []
  const toggle = (id: number) =>
    setSelection((s) => {
      const next = new Set(s)
      if (!next.delete(id)) next.add(id)
      return next
    })
  const allSelected = !!shown?.length && selected.length === shown.length
  const setSort = (key: SortKey) =>
    update({ sort: key, descending: key === sort ? !descending : false })

  const sorts: { value: SortKey; label: string }[] = [
    { value: 'title', label: t('Title') },
    { value: 'author', label: t('Author') },
    ...(hasYear ? [{ value: 'year' as const, label: t('Year') }] : []),
    { value: 'state', label: t('Status') },
    { value: 'size', label: t('Size on Disk') },
    { value: 'added', label: t('Added') },
  ]

  // First item for each letter: the target of the jump bar.
  const letters = new Map<string, number>()
  if (sort === 'title') {
    for (const i of shown ?? []) {
      const letter = jumpLetter(i.title)
      if (!letters.has(letter)) letters.set(letter, i.id)
    }
  }

  const common = {
    route,
    icon: Icon,
    square,
    ...pick(props),
    onSelect: selection ? toggle : undefined,
  }

  return (
    <Page
      title={title}
      hideTitle
      toolbar={toolbar}
      toolbarRight={
        !!items?.length && (
          <>
            {props.bulk && (
              <ToolbarButton
                icon={<ListChecks size={16} />}
                label={selection ? t('Stop Selecting') : t('Select')}
                onClick={() => setSelection(selection ? null : new Set())}
              />
            )}
            <ToolbarMenu
              icon={<LayoutGrid size={16} />}
              label={t('View')}
              options={views}
              value={view}
              onSelect={(v) => update({ view: v })}
            />
            <ToolbarMenu
              icon={<ArrowDownWideNarrow size={16} />}
              label={t('Sort')}
              options={sorts}
              value={sort}
              descending={descending}
              onSelect={setSort}
            />
            <ToolbarMenu
              icon={<Funnel size={16} />}
              label={t('Filter')}
              options={[
                ...filters,
                ...custom.map((f) => ({ value: customPrefix + f.name, label: f.name })),
                { value: editFilters, label: t('Custom Filters…') },
              ]}
              value={chosen ? prefs.filter : (filter as string)}
              indicator={filter !== 'all'}
              onSelect={(v) => (v === editFilters ? setEditing(true) : update({ filter: v }))}
            />
          </>
        )
      }
    >
      <h1 className={styles.srOnly}>{title}</h1>
      {editing && (
        <CustomFilterModal
          filters={custom}
          onSave={(next, use) =>
            update({ custom: next, ...(use ? { filter: customPrefix + use } : {}) })
          }
          onClose={() => setEditing(false)}
        />
      )}
      {error && <Alert kind="danger">{error.message}</Alert>}
      {items?.length === 0 && empty}
      {!!items?.length && shown?.length === 0 && (
        <EmptyState icon={<Funnel size={28} />} title={t('Nothing matches the filter')}>
          <p>
            {t('All {items} are hidden by the current filter.', { items: title.toLowerCase() })}
          </p>
        </EmptyState>
      )}
      {!!shown?.length && (
        <div className={letters.size > 1 ? styles.withJumpBar : undefined}>
          {view === 'posters' && (
            <div className={styles.grid}>
              {shown.map((i) => (
                <Poster key={i.id} item={i} selected={selection?.has(i.id)} {...common} />
              ))}
            </div>
          )}
          {view === 'overview' &&
            shown.map((i) => (
              <Overview key={i.id} item={i} selected={selection?.has(i.id)} {...common} />
            ))}
          {view === 'table' && (
            <Table
              columns={[
                '',
                ...sorts.map((s) => (
                  <SortHeader
                    key={s.value}
                    label={s.label}
                    active={s.value === sort}
                    descending={descending}
                    onClick={() => setSort(s.value)}
                  />
                )),
                '',
              ]}
            >
              {shown.map((i) => (
                <tr key={i.id} id={`library-${i.id}`}>
                  <Cell className={styles.monitorCell}>
                    {selection ? (
                      <SelectBox item={i} selected={selection.has(i.id)} onSelect={toggle} />
                    ) : (
                      <MonitorButton item={i} onToggle={props.onToggleMonitored} />
                    )}
                  </Cell>
                  <Cell>
                    <Link className={styles.rowTitle} to={`${route}/${i.id}`}>
                      {i.title}
                    </Link>
                  </Cell>
                  <Cell>{i.author || '-'}</Cell>
                  {hasYear && <Cell>{i.year ?? '-'}</Cell>}
                  <Cell className={styles.stateCell}>
                    <span title={i.problem}>{i.badge}</span>
                    <StateBar item={i} />
                  </Cell>
                  <Cell>{i.size ? formatBytes(i.size) : '-'}</Cell>
                  <Cell>{formatDate(i.added)}</Cell>
                  <Cell className={styles.rowActions}>
                    {props.onSearch && <SearchButton item={i} onSearch={props.onSearch} />}
                  </Cell>
                </tr>
              ))}
            </Table>
          )}
        </div>
      )}
      {letters.size > 1 && (
        <nav className={styles.jumpBar} aria-label={t('Jump to letter')}>
          {[...letters].map(([letter, id]) => (
            <button
              key={letter}
              type="button"
              onClick={() =>
                document.getElementById(`library-${id}`)?.scrollIntoView({ block: 'start' })
              }
            >
              {letter}
            </button>
          ))}
        </nav>
      )}
      {selection && props.bulk && (
        <div className={styles.bulkBar} role="region" aria-label={t('Bulk actions')}>
          <CheckInput
            label={t('{name} selected', { name: selected.length })}
            checked={allSelected}
            onChange={() => setSelection(new Set(allSelected ? [] : shown?.map((i) => i.id)))}
          />
          {props.bulk(selected, () => setSelection(null))}
        </div>
      )}
      {!!items?.length && (
        <LibraryFooter title={title} items={items} doneLabel={props.doneLabel ?? t('Downloaded')} />
      )}
    </Page>
  )
}

const pick = ({ onToggleMonitored, onSearch }: Actions): Actions => ({
  onToggleMonitored,
  onSearch,
})

type ItemProps = Actions & {
  item: LibraryItem
  route: string
  icon: LucideIcon
  square?: boolean
  selected?: boolean
  /** Set while selecting. */
  onSelect?: (id: number) => void
}

function SelectBox({
  item,
  selected,
  onSelect,
}: {
  item: LibraryItem
  selected?: boolean
  onSelect: (id: number) => void
}) {
  return (
    <input
      type="checkbox"
      className={styles.selectBox}
      aria-label={t('Select {name}', { name: item.title })}
      checked={!!selected}
      onChange={() => onSelect(item.id)}
    />
  )
}

function Poster({
  item,
  route,
  icon,
  square,
  onToggleMonitored,
  onSearch,
  selected,
  onSelect,
}: ItemProps) {
  return (
    <div className={styles.poster} id={`library-${item.id}`} data-selected={selected || undefined}>
      <div className={styles.posterContainer}>
        {onSelect && (
          <label className={styles.selectOverlay}>
            <SelectBox item={item} selected={selected} onSelect={onSelect} />
          </label>
        )}
        <Link to={`${route}/${item.id}`} aria-label={item.title}>
          <LibraryCover src={item.cover} title={item.title} icon={icon} square={square} />
        </Link>
        <span className={styles.pill} data-state={item.state} title={item.problem}>
          {item.badge}
        </span>
        <div className={styles.controls}>
          <MonitorButton item={item} onToggle={onToggleMonitored} />
          {onSearch && <SearchButton item={item} onSearch={onSearch} />}
        </div>
      </div>
      <StateBar item={item} />
      <div>
        <Link to={`${route}/${item.id}`} className={styles.posterTitle} title={item.title}>
          {item.title}
        </Link>
        <div className={styles.posterMeta} title={item.meta}>
          {item.meta}
        </div>
      </div>
    </div>
  )
}

function Overview({
  item,
  route,
  icon,
  square,
  onToggleMonitored,
  onSearch,
  selected,
  onSelect,
}: ItemProps) {
  return (
    <div className={styles.overview} id={`library-${item.id}`}>
      <Link to={`${route}/${item.id}`} className={styles.overviewPoster} aria-label={item.title}>
        <LibraryCover src={item.cover} title={item.title} icon={icon} square={square} />
        <StateBar item={item} />
      </Link>
      <div className={styles.overviewInfo}>
        <div className={styles.overviewTop}>
          {onSelect && <SelectBox item={item} selected={selected} onSelect={onSelect} />}
          <Link to={`${route}/${item.id}`} className={styles.overviewTitle}>
            {item.title}
          </Link>
          <MonitorButton item={item} onToggle={onToggleMonitored} />
          {onSearch && <SearchButton item={item} onSearch={onSearch} />}
        </div>
        <div className={styles.posterMeta}>
          {[item.meta, item.badge, item.size ? formatBytes(item.size) : null]
            .filter(Boolean)
            .join(' · ')}
        </div>
        <p className={styles.synopsis}>{item.overview}</p>
      </div>
    </div>
  )
}

/** Cover art; the title on a neutral card when there is none, like Sonarr's posters. */
export function LibraryCover({
  src,
  title,
  icon: Icon,
  square,
}: {
  src: string
  title: string
  icon: LucideIcon
  square?: boolean
}) {
  const [failed, setFailed] = useState(false)
  return (
    <div className={styles.cover} data-square={square || undefined}>
      {failed ? (
        <div className={styles.placeholder}>
          <Icon size={28} aria-hidden="true" />
          <span>{title}</span>
        </div>
      ) : (
        <img src={src} alt={title} loading="lazy" onError={() => setFailed(true)} />
      )}
    </div>
  )
}

function MonitorButton({
  item,
  onToggle,
}: {
  item: LibraryItem
  onToggle: (item: LibraryItem) => void
}) {
  return (
    <IconButton
      title={
        item.monitored ? t('Monitored, click to unmonitor') : t('Unmonitored, click to monitor')
      }
      onClick={() => onToggle(item)}
    >
      <Bookmark size={16} fill={item.monitored ? 'currentColor' : 'none'} />
    </IconButton>
  )
}

function SearchButton({
  item,
  onSearch,
}: {
  item: LibraryItem
  onSearch: (item: LibraryItem) => void
}) {
  return (
    <IconButton title={t('Search')} onClick={() => onSearch(item)}>
      <Search size={16} />
    </IconButton>
  )
}

function StateBar({ item }: { item: LibraryItem }) {
  // A single book is all or nothing, so its bar is always full and only the colour changes.
  const percent = item.total <= 1 ? 100 : (item.have / item.total) * 100
  return (
    <div className={styles.bar} title={`${item.have} / ${item.total}`}>
      <div data-state={item.state} style={{ width: `${percent}%` }} />
    </div>
  )
}

const legend: [LibraryState, string][] = [
  ['missing', t('Missing (Monitored)')],
  ['unmonitored', t('Unmonitored')],
  ['downloading', t('Downloading')],
]

function LibraryFooter({
  title,
  items,
  doneLabel,
}: {
  title: string
  items: LibraryItem[]
  doneLabel: string
}) {
  const monitored = items.filter((i) => i.monitored).length
  const sum = (value: (i: LibraryItem) => number) => items.reduce((n, i) => n + value(i), 0)
  return (
    <footer className={styles.footer}>
      <ul className={styles.legend}>
        {[['downloaded', doneLabel] as const, ...legend].map(([state, label]) => (
          <li key={state}>
            <span data-state={state} />
            {label}
          </li>
        ))}
      </ul>
      <DescriptionList
        items={[
          [title, items.length],
          [t('Monitored'), monitored],
          [t('Unmonitored'), items.length - monitored],
        ]}
      />
      <DescriptionList
        items={[
          [t('Downloaded'), sum((i) => i.have)],
          [t('Missing'), items.filter((i) => i.state === 'missing').length],
          [t('Total File Size'), formatBytes(sum((i) => i.size))],
        ]}
      />
    </footer>
  )
}
