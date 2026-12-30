import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { api, ApiError, post } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput } from '../../components/Form'
import { Page } from '../../components/Page'
import { Cell, Table } from '../../components/Table'
import { formatBytes } from '../../utils/format'
import type { BookMediaType, BookMetadata } from './bookTypes'
import { mediaLabels } from './bookUtils'
import { booksKey, useBookProfiles, useBookRootFolders } from './useBooks'
import { t, tn } from '../../i18n'

type Unmapped = {
  path: string
  relativePath: string
  author: string
  title: string
  fileCount: number
  size: number
}

type Choice = { include: boolean; foreignId: string | null }

/** Sonarr-style library import: folders already in a root folder become books, files stay where they are. */
export function ImportLibraryPage({ mediaType }: { mediaType: BookMediaType }) {
  const { plural, route } = mediaLabels[mediaType]
  const folders = useBookRootFolders(mediaType)
  const profiles = useBookProfiles(mediaType)
  const [rootFolderId, setRootFolderId] = useState<number | ''>('')
  const [profileId, setProfileId] = useState<number | ''>('')
  const [monitored, setMonitored] = useState(true)
  const [choices, setChoices] = useState<Record<string, Choice>>({})
  const [failures, setFailures] = useState<string[]>([])
  const folderId = rootFolderId || folders.data?.[0]?.id
  const qualityProfileId = profileId || profiles.data?.[0]?.id
  const client = useQueryClient()
  const navigate = useNavigate()

  const unmapped = useQuery({
    queryKey: ['book-unmapped', folderId],
    queryFn: () => api<Unmapped[]>(`/book/unmapped?rootFolderId=${folderId}`),
    enabled: !!folderId,
  })

  const chosen = (unmapped.data ?? []).filter((u) => {
    const c = choices[u.path]
    return c?.include && c.foreignId
  })

  const run = useMutation({
    mutationFn: async () => {
      const failed: string[] = []
      for (const u of chosen) {
        try {
          await post('/book', {
            foreignId: choices[u.path].foreignId,
            mediaType,
            rootFolderId: folderId,
            qualityProfileId,
            monitored,
            searchNow: false,
            existingPath: u.path,
          })
        } catch (e) {
          failed.push(`${u.relativePath}: ${e instanceof ApiError ? e.message : t('failed')}`)
        }
      }
      return failed
    },
    onSuccess: (failed) => {
      void client.invalidateQueries({ queryKey: booksKey })
      void unmapped.refetch()
      setFailures(failed)
      if (failed.length === 0) navigate(route)
    },
  })

  const setChoice = (path: string) => (choice: Choice) =>
    setChoices((all) => ({ ...all, [path]: choice }))

  return (
    <Page title={t('Library Import: {items}', { items: plural })}>
      <p>
        {t(
          'Folders in the root folder that are not in Pagearr yet. Pick the right match and import; the files stay where they are.',
        )}{' '}
        <Link to="/settings/importlists/readarr">{t('Move from Readarr')}</Link>
      </p>
      {folders.data?.length === 0 && (
        <Alert kind="warning">
          {t('No root folder for {items} yet.', { items: plural.toLowerCase() })}{' '}
          <Link to="/settings/mediamanagement">
            {t('Add one under Settings → Media Management')}
          </Link>
        </Alert>
      )}
      <FormGroup label={t('Root Folder')}>
        {(id) => (
          <SelectInput
            id={id}
            value={folderId ?? ''}
            onChange={(e) => setRootFolderId(Number(e.target.value))}
          >
            {folders.data?.map((f) => (
              <option key={f.id} value={f.id}>
                {f.path}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label={t('Quality Profile')}>
        {(id) => (
          <SelectInput
            id={id}
            value={qualityProfileId ?? ''}
            onChange={(e) => setProfileId(Number(e.target.value))}
          >
            {profiles.data?.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label={t('Monitor')}>
        {() => (
          <CheckInput
            label={t('Search for upgrades and missing files')}
            checked={monitored}
            onChange={(e) => setMonitored(e.target.checked)}
          />
        )}
      </FormGroup>

      {unmapped.error && <Alert kind="danger">{unmapped.error.message}</Alert>}
      {failures.map((f) => (
        <Alert key={f} kind="danger">
          {f}
        </Alert>
      ))}
      {unmapped.data?.length === 0 && (
        <Alert kind="info">{t('Every folder in this root folder is already in Pagearr.')}</Alert>
      )}
      {!!unmapped.data?.length && (
        <>
          <Table columns={['', t('Folder'), t('Files'), t('Match')]}>
            {unmapped.data.map((u) => (
              <ImportRow
                key={u.path}
                folder={u}
                mediaType={mediaType}
                choice={choices[u.path]}
                onChange={setChoice(u.path)}
              />
            ))}
          </Table>
          <Button
            variant="primary"
            busy={run.isPending}
            disabled={chosen.length === 0 || !qualityProfileId}
            onClick={() => run.mutate()}
          >
            {tn('Import {count} folder', 'Import {count} folders', chosen.length)}
          </Button>
        </>
      )}
    </Page>
  )
}

function ImportRow({
  folder,
  mediaType,
  choice,
  onChange,
}: {
  folder: Unmapped
  mediaType: BookMediaType
  choice: Choice | undefined
  onChange: (choice: Choice) => void
}) {
  const term = [folder.author, folder.title].filter(Boolean).join(' ')
  const matches = useQuery({
    queryKey: ['book-lookup', mediaType, term],
    queryFn: () =>
      api<BookMetadata[]>(`/book/lookup?term=${encodeURIComponent(term)}&mediaType=${mediaType}`),
    staleTime: 10 * 60_000,
    retry: false,
  })
  const first = matches.data?.[0]?.foreignId ?? null
  const current = choice ?? { include: false, foreignId: first }
  // Preselect the first match so the import button counts it.
  useEffect(() => {
    if (!choice && first) onChange({ include: true, foreignId: first })
  }, [choice, first, onChange])

  return (
    <tr>
      <Cell>
        <input
          type="checkbox"
          aria-label={t('Import {name}', { name: folder.relativePath })}
          checked={current.include && !!current.foreignId}
          disabled={!current.foreignId}
          onChange={(e) => onChange({ ...current, include: e.target.checked })}
        />
      </Cell>
      <Cell>{folder.relativePath}</Cell>
      <Cell>
        {folder.fileCount} · {formatBytes(folder.size)}
      </Cell>
      <Cell>
        {matches.isLoading && t('Searching…')}
        {matches.error && t('Lookup failed')}
        {matches.data?.length === 0 && t('No match found')}
        {!!matches.data?.length && (
          <SelectInput
            aria-label={t('Match for {name}', { name: folder.relativePath })}
            value={current.foreignId ?? ''}
            onChange={(e) => onChange({ include: true, foreignId: e.target.value })}
          >
            {matches.data.map((m) => (
              <option key={m.foreignId} value={m.foreignId}>
                {m.title} · {m.authors.map((a) => a.name).join(', ')}
                {m.year ? ` (${m.year})` : ''}
              </option>
            ))}
          </SelectInput>
        )}
      </Cell>
    </tr>
  )
}
