import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Search } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { api, ApiError, post } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page } from '../../components/Page'
import { BookCover } from './BookCover'
import type { Book, BookMediaType, BookMetadata } from './bookTypes'
import { formatRuntime, mediaLabels } from './bookUtils'
import { booksKey, useBookProfiles, useBookRootFolders, useBooks } from './useBooks'
import styles from './Books.module.css'
import { t } from '../../i18n'

/** `?term=` comes from the header search; a new term starts a fresh page. */
export function AddBookPage({ mediaType }: { mediaType: BookMediaType }) {
  const term = useSearchParams()[0].get('term') ?? ''
  return <AddBook key={`${mediaType}:${term}`} mediaType={mediaType} initialTerm={term} />
}

function AddBook({ mediaType, initialTerm }: { mediaType: BookMediaType; initialTerm: string }) {
  const { plural } = mediaLabels[mediaType]
  const [input, setInput] = useState(initialTerm)
  const [term, setTerm] = useState(initialTerm)
  const [selected, setSelected] = useState<BookMetadata | null>(null)
  const library = useBooks(mediaType)
  const inLibrary = new Set(library.data?.map((b) => b.foreignId))

  const results = useQuery({
    queryKey: ['book-lookup', mediaType, term],
    queryFn: () =>
      api<BookMetadata[]>(`/book/lookup?term=${encodeURIComponent(term)}&mediaType=${mediaType}`),
    enabled: term.length >= 2,
    staleTime: 5 * 60_000,
    retry: false,
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    setTerm(input.trim())
  }

  return (
    <Page title={mediaType === 'book' ? t('Add New Book') : t('Add New Audiobook')}>
      <form className={styles.searchRow} onSubmit={submit}>
        <TextInput
          aria-label={t('Title, author or ISBN')}
          placeholder={t('Title, author or ISBN')}
          value={input}
          onChange={(e) => setInput(e.target.value)}
          autoFocus
        />
        <Button
          type="submit"
          variant="primary"
          icon={<Search size={16} />}
          busy={results.isFetching}
        >
          {t('Search')}
        </Button>
      </form>

      {results.error && <Alert kind="warning">{results.error.message}</Alert>}
      {results.data?.length === 0 && (
        <Alert kind="info">
          {t('No {items} found for “{term}”.', { items: plural.toLowerCase(), term })}
        </Alert>
      )}

      <div className={styles.results}>
        {results.data?.map((r) => {
          const added = inLibrary.has(r.foreignId)
          return (
            <button
              key={r.foreignId}
              type="button"
              className={styles.result}
              disabled={added}
              onClick={() => setSelected(r)}
            >
              <BookCover src={r.coverUrl} title={r.title} size={70} mediaType={mediaType} remote />
              <div>
                <h3>
                  {r.title} {added && <span className={styles.ok}>{t('Already in library')}</span>}
                </h3>
                <div className={styles.muted}>
                  {[
                    r.authors.map((a) => a.name).join(', '),
                    r.year,
                    r.narrators.length > 0 &&
                      t('Read by {names}', { names: r.narrators.slice(0, 3).join(', ') }),
                    r.runtimeMinutes && formatRuntime(r.runtimeMinutes),
                    r.isbns[0] && `ISBN ${r.isbns[0]}`,
                    r.source,
                  ]
                    .filter(Boolean)
                    .join(' · ')}
                </div>
              </div>
            </button>
          )
        })}
      </div>

      {selected && (
        <AddBookModal result={selected} mediaType={mediaType} onClose={() => setSelected(null)} />
      )}
    </Page>
  )
}

/** Opens the new book, unless `onAdded` says what to do instead. */
export function AddBookModal({
  result,
  mediaType,
  onClose,
  onAdded,
}: {
  result: Pick<BookMetadata, 'title' | 'foreignId'>
  mediaType: BookMediaType
  onClose: () => void
  onAdded?: () => void
}) {
  const { route } = mediaLabels[mediaType]
  const folders = useBookRootFolders(mediaType)
  const profiles = useBookProfiles(mediaType)
  const [rootFolderId, setRootFolderId] = useState<number | ''>('')
  const [profileId, setProfileId] = useState<number | ''>('')
  const [monitored, setMonitored] = useState(true)
  const [searchNow, setSearchNow] = useState(true)
  const navigate = useNavigate()
  const client = useQueryClient()
  const folderId = rootFolderId || folders.data?.[0]?.id
  const qualityProfileId = profileId || profiles.data?.[0]?.id

  const add = useMutation({
    mutationFn: () =>
      post<Book>('/book', {
        foreignId: result.foreignId,
        mediaType,
        rootFolderId: folderId,
        qualityProfileId,
        monitored,
        searchNow,
      }),
    onSuccess: (book) => {
      void client.invalidateQueries({ queryKey: booksKey })
      if (onAdded) onAdded()
      else navigate(`${route}/${book.id}`)
    },
  })

  return (
    <Modal
      title={result.title}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button
            variant="primary"
            busy={add.isPending}
            disabled={!folderId || !qualityProfileId}
            onClick={() => add.mutate()}
          >
            {t('Add')}
          </Button>
        </>
      }
    >
      {add.error && (
        <Alert kind="danger">
          {add.error instanceof ApiError ? add.error.message : t('Could not add the book.')}
        </Alert>
      )}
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
      <FormGroup label={t('Monitored')}>
        {(id) => (
          <CheckInput
            id={id}
            label={t('Download automatically')}
            checked={monitored}
            onChange={(e) => setMonitored(e.target.checked)}
          />
        )}
      </FormGroup>
      <FormGroup label={t('Search')}>
        {(id) => (
          <CheckInput
            id={id}
            label={t('Start search for missing book')}
            checked={searchNow}
            onChange={(e) => setSearchNow(e.target.checked)}
          />
        )}
      </FormGroup>
    </Modal>
  )
}
