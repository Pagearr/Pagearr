import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { Link } from 'react-router'
import { ApiError, post } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Page } from '../../components/Page'
import { followsKey } from '../authors/useFollows'
import type { BookMediaType } from './bookTypes'
import { mediaLabels } from './bookUtils'
import { booksKey, useBookProfiles, useBookRootFolders } from './useBooks'
import { t, tn } from '../../i18n'

type ReadarrLibrary = {
  authors: string[]
  books: { title: string; author: string }[]
  withFiles: number
}

/** Follows the authors and adds the wanted books of a Readarr that is being replaced. */
export function ReadarrPage() {
  const [url, setUrl] = useState('')
  const [apiKey, setApiKey] = useState('')
  const [mediaType, setMediaType] = useState<BookMediaType>('book')
  const [rootFolderId, setRootFolderId] = useState<number | ''>('')
  const [profileId, setProfileId] = useState<number | ''>('')
  const [skipped, setSkipped] = useState<ReadonlySet<string>>(new Set())
  const [progress, setProgress] = useState(0)
  const folders = useBookRootFolders(mediaType)
  const profiles = useBookProfiles(mediaType)
  const folderId = rootFolderId || folders.data?.[0]?.id
  const qualityProfileId = profileId || profiles.data?.[0]?.id
  const client = useQueryClient()

  const library = useMutation({
    mutationFn: () => post<ReadarrLibrary>('/readarr/library', { url, apiKey, mediaType }),
    onSuccess: () => {
      setSkipped(new Set())
      run.reset()
    },
  })

  const authors = (library.data?.authors ?? []).map((name) => ({
    key: `author:${name}`,
    label: name,
    add: () =>
      post('/follow', {
        kind: 'author',
        // Readarr's ids are from Goodreads; the server finds the author by name.
        foreignId: `readarr:${name}`,
        name,
        mediaType,
        rootFolderId: folderId,
        qualityProfileId,
        newOnly: true,
      }),
  }))
  const books = (library.data?.books ?? []).map((b) => ({
    key: `book:${b.author}:${b.title}`,
    label: `${b.author} - ${b.title}`,
    add: () => post('/readarr/book', { ...b, mediaType, rootFolderId: folderId, qualityProfileId }),
  }))
  const chosen = [...authors, ...books].filter((i) => !skipped.has(i.key))

  const run = useMutation({
    mutationFn: async () => {
      const failed: string[] = []
      setProgress(0)
      for (const item of chosen) {
        try {
          await item.add()
        } catch (e) {
          failed.push(`${item.label}: ${e instanceof ApiError ? e.message : t('failed')}`)
        }
        setProgress((n) => n + 1)
      }
      return { failed, added: chosen.length - failed.length }
    },
    onSettled: () => {
      void client.invalidateQueries({ queryKey: booksKey })
      void client.invalidateQueries({ queryKey: followsKey })
    },
  })

  const group = (title: string, items: typeof authors) =>
    items.length > 0 && (
      <fieldset
        disabled={run.isPending}
        style={{ border: 0, padding: 0, margin: '0 0 20px', minWidth: 0 }}
      >
        <legend>
          <h2>{title}</h2>
        </legend>
        <CheckInput
          label={t('Select all')}
          checked={items.every((i) => !skipped.has(i.key))}
          onChange={(e) => {
            const next = new Set(skipped)
            for (const i of items)
              if (e.target.checked) next.delete(i.key)
              else next.add(i.key)
            setSkipped(next)
          }}
        />
        <div style={{ maxHeight: 360, overflowY: 'auto' }}>
          {items.map((i) => (
            <CheckInput
              key={i.key}
              label={i.label}
              checked={!skipped.has(i.key)}
              onChange={(e) => {
                const next = new Set(skipped)
                if (e.target.checked) next.delete(i.key)
                else next.add(i.key)
                setSkipped(next)
              }}
            />
          ))}
        </div>
      </fieldset>
    )

  return (
    <Page title={t('Move from Readarr')}>
      <p>
        {t(
          'Follow your Readarr authors and add the books you are still looking for. Pagearr only reads from Readarr, and does not store the address or key.',
        )}
      </p>
      <form
        onSubmit={(e) => {
          e.preventDefault()
          library.mutate()
        }}
      >
        <fieldset
          disabled={run.isPending}
          style={{ border: 0, padding: 0, margin: 0, minWidth: 0 }}
        >
          <FormGroup label={t('Readarr Address')} help="http://readarr:8787">
            {(id) => (
              <TextInput id={id} type="url" value={url} onChange={(e) => setUrl(e.target.value)} />
            )}
          </FormGroup>
          <FormGroup
            label={t('API Key')}
            help={t('In Readarr under Settings > General > Security.')}
          >
            {(id) => (
              <TextInput
                id={id}
                type="password"
                autoComplete="off"
                value={apiKey}
                onChange={(e) => setApiKey(e.target.value)}
              />
            )}
          </FormGroup>
          <FormGroup label={t('Media Type')}>
            {(id) => (
              <SelectInput
                id={id}
                value={mediaType}
                onChange={(e) => {
                  setMediaType(e.target.value as BookMediaType)
                  setRootFolderId('')
                  setProfileId('')
                  library.reset()
                  run.reset()
                }}
              >
                <option value="book">{t('Books')}</option>
                <option value="audiobook">{t('Audiobooks')}</option>
              </SelectInput>
            )}
          </FormGroup>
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
          <div style={{ margin: '16px 0' }}>
            <Button type="submit" busy={library.isPending} disabled={!url.trim() || !apiKey.trim()}>
              {t('Read Library')}
            </Button>
          </div>
        </fieldset>
      </form>

      {library.error && <Alert kind="danger">{library.error.message}</Alert>}
      {folders.data?.length === 0 && (
        <Alert kind="warning">
          {t('No root folder for {items} yet.', {
            items: mediaLabels[mediaType].plural.toLowerCase(),
          })}{' '}
          <Link to="/settings/mediamanagement">
            {t('Add one under Settings → Media Management')}
          </Link>
        </Alert>
      )}
      {library.data && (
        <>
          {library.data.withFiles > 0 && (
            <Alert kind="info">
              {tn(
                '{count} book in Readarr has files. Add its folder as a root folder and use Library Import; the files stay where they are.',
                '{count} books in Readarr have files. Add their folder as a root folder and use Library Import; the files stay where they are.',
                library.data.withFiles,
              )}{' '}
              <Link to={`${mediaLabels[mediaType].route}/import`}>{t('Library Import')}</Link>
            </Alert>
          )}
          {authors.length + books.length === 0 && (
            <Alert kind="info">{t('There is nothing more to move over.')}</Alert>
          )}
          {group(t('Authors to Follow'), authors)}
          {group(t('Wanted Books'), books)}
          {run.data && (
            <Alert kind="info">
              {t('{added} moved over, {failed} not.', {
                added: run.data.added,
                failed: run.data.failed.length,
              })}
            </Alert>
          )}
          {run.data?.failed.map((f) => (
            <Alert key={f} kind="warning">
              {f}
            </Alert>
          ))}
          {authors.length + books.length > 0 && !run.data && (
            <Button
              variant="primary"
              busy={run.isPending}
              disabled={chosen.length === 0 || !folderId || !qualityProfileId}
              onClick={() => run.mutate()}
            >
              {run.isPending
                ? t('{done} of {total}', { done: progress, total: chosen.length })
                : t('Move Over ({count})', { count: chosen.length })}
            </Button>
          )}
        </>
      )}
    </Page>
  )
}
