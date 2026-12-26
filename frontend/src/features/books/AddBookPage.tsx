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
import { mediaLabels } from './bookUtils'
import { booksKey, useBookProfiles, useBookRootFolders, useBooks } from './useBooks'
import styles from './Books.module.css'

/** `?term=` comes from the header search; a new term starts a fresh page. */
export function AddBookPage({ mediaType }: { mediaType: BookMediaType }) {
  const term = useSearchParams()[0].get('term') ?? ''
  return <AddBook key={`${mediaType}:${term}`} mediaType={mediaType} initialTerm={term} />
}

function AddBook({ mediaType, initialTerm }: { mediaType: BookMediaType; initialTerm: string }) {
  const { plural, singular } = mediaLabels[mediaType]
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
    <Page title={`Add New ${singular[0].toUpperCase()}${singular.slice(1)}`}>
      <form className={styles.searchRow} onSubmit={submit}>
        <TextInput
          aria-label="Title, author or ISBN"
          placeholder="Title, author or ISBN"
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
          Search
        </Button>
      </form>

      {results.error && <Alert kind="warning">{results.error.message}</Alert>}
      {results.data?.length === 0 && (
        <Alert kind="info">
          No {plural.toLowerCase()} found for “{term}”.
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
                  {r.title} {added && <span className={styles.ok}>Already in library</span>}
                </h3>
                <div className={styles.muted}>
                  {[
                    r.authors.map((a) => a.name).join(', '),
                    r.year,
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

function AddBookModal({
  result,
  mediaType,
  onClose,
}: {
  result: BookMetadata
  mediaType: BookMediaType
  onClose: () => void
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
    mutationFn: async () => {
      const book = await post<Book>('/book', {
        foreignId: result.foreignId,
        mediaType,
        rootFolderId: folderId,
        qualityProfileId,
        monitored,
        searchNow: false,
      })
      if (searchNow) await post('/command', { name: 'BookSearch', itemId: book.id })
      return book
    },
    onSuccess: (book) => {
      void client.invalidateQueries({ queryKey: booksKey })
      navigate(`${route}/${book.id}`)
    },
  })

  return (
    <Modal
      title={result.title}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button
            variant="primary"
            busy={add.isPending}
            disabled={!folderId || !qualityProfileId}
            onClick={() => add.mutate()}
          >
            Add
          </Button>
        </>
      }
    >
      {add.error && (
        <Alert kind="danger">
          {add.error instanceof ApiError ? add.error.message : 'Could not add the book.'}
        </Alert>
      )}
      {folders.data?.length === 0 && (
        <Alert kind="warning">
          No root folder for {mediaLabels[mediaType].plural.toLowerCase()} yet.{' '}
          <Link to="/settings/mediamanagement">Add one under Settings → Media Management</Link>.
        </Alert>
      )}
      <FormGroup label="Root Folder">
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
      <FormGroup label="Quality Profile">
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
      <FormGroup label="Monitored">
        {(id) => (
          <CheckInput
            id={id}
            label="Download automatically"
            checked={monitored}
            onChange={(e) => setMonitored(e.target.checked)}
          />
        )}
      </FormGroup>
      <FormGroup label="Search">
        {(id) => (
          <CheckInput
            id={id}
            label="Start search for missing book"
            checked={searchNow}
            onChange={(e) => setSearchNow(e.target.checked)}
          />
        )}
      </FormGroup>
    </Modal>
  )
}
