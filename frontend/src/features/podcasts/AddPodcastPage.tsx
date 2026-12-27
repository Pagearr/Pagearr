import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Search } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { api, ApiError, post } from '../../api/client'
import type { MonitorOption, Podcast, PodcastSearchResult } from '../../api/types'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page } from '../../components/Page'
import { Cover } from './Cover'
import { podcastsKey, useRootFolders } from './usePodcasts'
import styles from './Podcasts.module.css'
import { t, tn } from '../../i18n'

/** `?term=` comes from the header search; a new term starts a fresh page. */
export function AddPodcastPage() {
  const term = useSearchParams()[0].get('term') ?? ''
  return <AddPodcast key={term} initialTerm={term} />
}

function AddPodcast({ initialTerm }: { initialTerm: string }) {
  const [input, setInput] = useState(initialTerm)
  const [term, setTerm] = useState(initialTerm)
  const [selected, setSelected] = useState<PodcastSearchResult | null>(null)

  const results = useQuery({
    queryKey: ['podcast-lookup', term],
    queryFn: () => api<PodcastSearchResult[]>(`/podcast/lookup?term=${encodeURIComponent(term)}`),
    enabled: term.length >= 2,
    staleTime: 5 * 60_000,
  })

  const submit = (e: FormEvent) => {
    e.preventDefault()
    setTerm(input.trim())
  }

  return (
    <Page title={t('Add New Podcast')}>
      <form className={styles.searchRow} onSubmit={submit}>
        <TextInput
          aria-label={t('Podcast name or RSS feed URL')}
          placeholder={t('Podcast name, or paste an RSS feed URL')}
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
          {t('No {items} found for “{term}”.', { items: t('Podcasts').toLowerCase(), term })}
        </Alert>
      )}

      <div className={styles.results}>
        {results.data?.map((r) => (
          <button
            key={r.feedUrl}
            type="button"
            className={styles.result}
            onClick={() => setSelected(r)}
          >
            <Cover src={r.imageUrl} title={r.title} size={90} />
            <div>
              <h3>{r.title}</h3>
              <div className={styles.muted}>
                {[
                  r.author,
                  r.genre,
                  r.episodeCount ? tn('{count} episode', '{count} episodes', r.episodeCount) : null,
                ]
                  .filter(Boolean)
                  .join(' · ')}
              </div>
              <div className={styles.muted}>{r.feedUrl}</div>
            </div>
          </button>
        ))}
      </div>

      {selected && <AddPodcastModal result={selected} onClose={() => setSelected(null)} />}
    </Page>
  )
}

function AddPodcastModal({
  result,
  onClose,
}: {
  result: PodcastSearchResult
  onClose: () => void
}) {
  const folders = useRootFolders()
  const podcastFolders = folders.data?.filter((f) => f.mediaType === 'podcast') ?? []
  const [rootFolderId, setRootFolderId] = useState<number | ''>('')
  const [monitor, setMonitor] = useState<MonitorOption>('latest')
  const [keepEpisodes, setKeepEpisodes] = useState(0)
  const navigate = useNavigate()
  const client = useQueryClient()
  const folderId = rootFolderId || podcastFolders[0]?.id

  const add = useMutation({
    mutationFn: () =>
      post<Podcast>('/podcast', {
        feedUrl: result.feedUrl,
        rootFolderId: folderId,
        monitor,
        keepEpisodes,
      }),
    onSuccess: (podcast) => {
      void client.invalidateQueries({ queryKey: podcastsKey })
      navigate(`/podcasts/${podcast.id}`)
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
            disabled={!folderId}
            onClick={() => add.mutate()}
          >
            {result.title.length > 30 ? t('Add podcast') : t('Add {name}', { name: result.title })}
          </Button>
        </>
      }
    >
      {add.error && (
        <Alert kind="danger">
          {add.error instanceof ApiError ? add.error.message : t('Could not add the podcast.')}
        </Alert>
      )}
      {folders.data && podcastFolders.length === 0 && (
        <Alert kind="warning">
          {t('No root folder for {items} yet.', { items: t('Podcasts').toLowerCase() })}{' '}
          <Link to="/settings/mediamanagement">
            {t('Add one under Settings → Media Management')}
          </Link>
        </Alert>
      )}
      <FormGroup label={t('Root Folder')} help={t('The podcast gets its own folder inside it.')}>
        {(id) => (
          <SelectInput
            id={id}
            value={folderId ?? ''}
            onChange={(e) => setRootFolderId(Number(e.target.value))}
          >
            {podcastFolders.map((f) => (
              <option key={f.id} value={f.id}>
                {f.path}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label={t('Monitor')} help={t('Monitored episodes are downloaded automatically.')}>
        {(id) => (
          <SelectInput
            id={id}
            value={monitor}
            onChange={(e) => setMonitor(e.target.value as MonitorOption)}
          >
            <option value="latest">{t('Latest episode and new episodes')}</option>
            <option value="future">{t('New episodes only')}</option>
            <option value="all">{t('All episodes')}</option>
            <option value="none">{t('None (download by hand)')}</option>
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup
        label={t('Keep Episodes')}
        help={t('Delete the oldest downloaded episodes beyond this number. 0 keeps everything.')}
      >
        {(id) => (
          <TextInput
            id={id}
            type="number"
            min={0}
            value={keepEpisodes}
            onChange={(e) => setKeepEpisodes(Math.max(0, Number(e.target.value)))}
          />
        )}
      </FormGroup>
    </Modal>
  )
}
