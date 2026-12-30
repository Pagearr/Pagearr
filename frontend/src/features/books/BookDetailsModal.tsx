import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Search } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { api, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { FormGroup, TextArea, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { BookCover } from './BookCover'
import type { Book, BookMetadata } from './bookTypes'
import { formatRuntime } from './bookUtils'
import { bookCoverUrl, booksKey } from './useBooks'
import styles from './Books.module.css'
import { t } from '../../i18n'

/** Corrects what the metadata source said, by hand or by choosing another search result. */
export function BookDetailsModal({ book, onClose }: { book: Book; onClose: () => void }) {
  const [fields, setFields] = useState({
    title: book.title,
    author: book.authorName,
    year: String(book.year ?? ''),
    series: book.series ?? '',
    language: book.language ?? '',
    isbn: book.isbn ?? '',
    releaseDate: book.releaseDate ?? '',
    narrators: book.narrators ?? '',
    runtimeMinutes: String(book.runtimeMinutes ?? ''),
    description: book.description ?? '',
    coverUrl: '',
  })
  const [match, setMatch] = useState<BookMetadata | null>(null)
  const [term, setTerm] = useState(`${book.title} ${book.authorName}`)
  const client = useQueryClient()
  const audio = book.mediaType === 'audiobook'

  const search = useMutation({
    mutationFn: () =>
      api<BookMetadata[]>(
        `/book/lookup?term=${encodeURIComponent(term)}&mediaType=${book.mediaType}`,
      ),
  })

  const choose = useMutation({
    mutationFn: (result: BookMetadata) =>
      api<BookMetadata>(`/book/lookup/details?foreignId=${encodeURIComponent(result.foreignId)}`),
    onSuccess: (m) => {
      setMatch(m)
      // Another edition of the same book: keep what this source does not know.
      const same = m.title.toLowerCase() === book.title.toLowerCase()
      setFields({
        title: m.title,
        author: m.authors[0]?.name ?? '',
        year: String(m.year ?? ''),
        series: m.series ?? (same ? (book.series ?? '') : ''),
        language: m.language ?? '',
        isbn: m.isbns[0] ?? '',
        releaseDate: m.releaseDate ?? '',
        narrators: m.narrators.join(', '),
        runtimeMinutes: String(m.runtimeMinutes ?? ''),
        description: m.description ?? (same ? (book.description ?? '') : ''),
        coverUrl: m.coverUrl ?? '',
      })
    },
  })

  const save = useMutation({
    mutationFn: () =>
      put(`/book/${book.id}/details`, {
        ...fields,
        year: fields.year ? Number(fields.year) : null,
        runtimeMinutes: fields.runtimeMinutes ? Number(fields.runtimeMinutes) : null,
        foreignId: match?.foreignId,
        // Another name than the source gives is another author.
        authorForeignId:
          match?.authors[0]?.name === fields.author ? match.authors[0].foreignId : null,
      }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: booksKey })
      onClose()
    },
  })

  const input = (
    name: keyof typeof fields,
    label: string,
    props: { type?: string; min?: number; max?: number; help?: string } = {},
  ) => {
    const { help, ...rest } = props
    return (
      <FormGroup label={label} help={help}>
        {(id) => (
          <TextInput
            id={id}
            value={fields[name]}
            onChange={(e) => setFields({ ...fields, [name]: e.target.value })}
            {...rest}
          />
        )}
      </FormGroup>
    )
  }

  const error = search.error ?? choose.error

  return (
    <Modal
      wide
      title={t('Correct Details - {name}', { name: book.title })}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button
            variant="primary"
            busy={save.isPending}
            disabled={!fields.title.trim() || !fields.author.trim() || choose.isPending}
            onClick={() => save.mutate()}
          >
            {t('Save')}
          </Button>
        </>
      }
    >
      <h3>{t('Find the Right Book')}</h3>
      <p>{t('Choose a result to fill in the fields below. Nothing is changed until you save.')}</p>
      <form
        className={styles.searchRow}
        onSubmit={(e: FormEvent) => {
          e.preventDefault()
          search.mutate()
        }}
      >
        <TextInput
          aria-label={t('Title, author or ISBN')}
          value={term}
          onChange={(e) => setTerm(e.target.value)}
        />
        <Button
          type="submit"
          icon={<Search size={16} />}
          busy={search.isPending}
          disabled={!term.trim()}
        >
          {t('Search')}
        </Button>
      </form>
      {error && <Alert kind="warning">{error.message}</Alert>}
      {search.data?.length === 0 && <Alert kind="info">{t('No match found')}</Alert>}
      {!!search.data?.length && (
        <div className={styles.results} style={{ maxHeight: 280, overflowY: 'auto' }}>
          {search.data.map((r) => (
            <button
              key={r.foreignId}
              type="button"
              className={styles.result}
              aria-pressed={match?.foreignId === r.foreignId}
              disabled={choose.isPending}
              onClick={() => choose.mutate(r)}
            >
              <BookCover
                src={r.coverUrl}
                title={r.title}
                size={40}
                mediaType={book.mediaType}
                remote
              />
              <div>
                <h3>{r.title}</h3>
                <div className={styles.muted}>
                  {[
                    r.authors.map((a) => a.name).join(', '),
                    r.year,
                    r.narrators.length > 0 &&
                      t('Read by {names}', { names: r.narrators.slice(0, 3).join(', ') }),
                    r.runtimeMinutes && formatRuntime(r.runtimeMinutes),
                    r.source,
                  ]
                    .filter(Boolean)
                    .join(' · ')}
                </div>
              </div>
            </button>
          ))}
        </div>
      )}
      {match && (
        <Alert kind="info">
          {t('The book will be matched with {source}.', {
            source: `${match.title} (${match.source})`,
          })}{' '}
          {!fields.coverUrl.trim() &&
            match.foreignId !== book.foreignId &&
            t('This source has no cover, so the current one is removed.')}
        </Alert>
      )}

      <div style={{ margin: '20px 0' }}>
        <BookCover
          key={fields.coverUrl}
          src={fields.coverUrl.trim() || bookCoverUrl(book)}
          title={fields.title}
          size={90}
          mediaType={book.mediaType}
          remote
        />
      </div>
      {input('title', t('Title'))}
      {input('author', t('Author'))}
      {input('series', t('Series'))}
      {audio &&
        input('narrators', t('Read By'), { help: t('Several names are separated by commas.') })}
      {audio && input('runtimeMinutes', t('Length in Minutes'), { type: 'number', min: 1 })}
      {input('year', t('Year'), { type: 'number', min: 1, max: 9999 })}
      {input('releaseDate', t('Release Date'), { type: 'date' })}
      {input('language', t('Language'), { help: t('Two or three letters, such as eng or nor.') })}
      {input('isbn', 'ISBN')}
      {input('coverUrl', t('New Cover'), {
        type: 'url',
        help: t('The address of a picture. Leave blank to keep the current cover.'),
      })}
      <FormGroup label={t('Description')}>
        {(id) => (
          <TextArea
            id={id}
            rows={6}
            value={fields.description}
            onChange={(e) => setFields({ ...fields, description: e.target.value })}
          />
        )}
      </FormGroup>
      <p className={styles.muted}>
        {t(
          'The folder and files keep their names. Use Preview Rename to rename the files afterwards.',
        )}
      </p>
      {save.error && <Alert kind="danger">{save.error.message}</Alert>}
    </Modal>
  )
}
