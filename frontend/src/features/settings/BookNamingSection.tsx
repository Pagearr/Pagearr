import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, ApiError, put } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, TextInput } from '../../components/Form'
import { Section } from '../../components/Page'
import styles from './Settings.module.css'

type Naming = {
  renameBooks: boolean
  standardBookFormat: string
  authorFolderFormat: string
  bookFolderFormat: string
  standardEpisodeFormat: string
}
type Examples = {
  book: string
  audiobook: string
  authorFolder: string
  bookFolder: string
  episode: string
}

const key = ['config', 'naming']

/** Settings > Media Management > Book Naming, with live examples like Sonarr's episode naming. */
export function BookNamingSection() {
  const client = useQueryClient()
  const config = useQuery({ queryKey: key, queryFn: () => api<Naming>('/config/naming') })
  const [draft, setDraft] = useState<Naming | null>(null)
  const current = draft ?? config.data
  const examples = useQuery({
    queryKey: [...key, 'examples', current],
    queryFn: () =>
      api<Examples>(
        `/config/naming/examples?${new URLSearchParams(
          Object.entries(current ?? {}).map(([k, v]) => [k, String(v)]),
        )}`,
      ),
    enabled: !!current,
    placeholderData: keepPreviousData,
    retry: false,
  })
  const save = useMutation({
    mutationFn: () => put<Naming>('/config/naming', draft),
    onSuccess: (data) => {
      client.setQueryData(key, data)
      setDraft(null)
    },
  })
  if (config.error) return <Alert kind="danger">{config.error.message}</Alert>
  if (!current) return null

  const errors = examples.error instanceof ApiError ? examples.error.fieldErrors : {}
  const format = (
    field: Exclude<keyof Naming, 'renameBooks'>,
    label: string,
    example: string | undefined,
  ) => (
    <FormGroup
      label={label}
      error={errors[field]?.[0]}
      help={example && !errors[field] && <span className={styles.example}>Example: {example}</span>}
    >
      {(id) => (
        <TextInput
          id={id}
          value={current[field]}
          onChange={(e) => setDraft({ ...current, [field]: e.target.value })}
        />
      )}
    </FormGroup>
  )

  return (
    <Section legend="Naming">
      {save.error && <Alert kind="danger">{save.error.message}</Alert>}
      <FormGroup
        label="Rename Books"
        help="Pagearr will use the existing file name if renaming is disabled."
      >
        {() => (
          <CheckInput
            label="Rename Books"
            checked={current.renameBooks}
            onChange={(e) => setDraft({ ...current, renameBooks: e.target.checked })}
          />
        )}
      </FormGroup>
      {current.renameBooks &&
        format(
          'standardBookFormat',
          'Standard Book Format',
          examples.data && `${examples.data.book}, ${examples.data.audiobook}`,
        )}
      {format('authorFolderFormat', 'Author Folder Format', examples.data?.authorFolder)}
      {format('bookFolderFormat', 'Book Folder Format', examples.data?.bookFolder)}
      <p className={styles.intro}>
        Tokens: <code>{'{Author Name}'}</code> <code>{'{Author SortName}'}</code>{' '}
        <code>{'{Book Title}'}</code> <code>{'{Book Series}'}</code> <code>{'{Release Year}'}</code>{' '}
        <code>{'{Quality Title}'}</code> <code>{'{Part}'}</code>. Text inside the braces, as in{' '}
        <code>{'{(Release Year)}'}</code>, is left out when the value is empty. Folder formats apply
        to books you add from now on.
      </p>
      {format('standardEpisodeFormat', 'Podcast Episode Format', examples.data?.episode)}
      <p className={styles.intro}>
        Tokens: <code>{'{Podcast Title}'}</code> <code>{'{Episode Title}'}</code>{' '}
        <code>{'{Release Date}'}</code>. Applies to episodes that are downloaded from now on.
      </p>
      <div className={styles.buttons}>
        <Button
          variant="primary"
          disabled={!draft || Object.keys(errors).length > 0}
          busy={save.isPending}
          onClick={() => save.mutate()}
        >
          Save Changes
        </Button>
      </div>
    </Section>
  )
}
