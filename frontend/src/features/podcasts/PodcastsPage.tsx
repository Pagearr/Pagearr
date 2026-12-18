import { Plus, Podcast as PodcastIcon, RefreshCw } from 'lucide-react'
import { Link, useNavigate } from 'react-router'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { Page, ToolbarButton } from '../../components/Page'
import { useCommand } from '../../app/useCommand'
import { formatBytes } from '../../utils/format'
import { Cover } from './Cover'
import { coverUrl, podcastsKey, usePodcasts } from './usePodcasts'
import styles from './Podcasts.module.css'

export function PodcastsPage() {
  const podcasts = usePodcasts()
  const navigate = useNavigate()
  const refresh = useCommand('RefreshPodcasts', [podcastsKey])

  return (
    <Page
      title="Podcasts"
      toolbar={
        <>
          <ToolbarButton
            icon={<Plus size={20} />}
            label="Add New"
            onClick={() => navigate('/podcasts/add')}
          />
          <ToolbarButton
            icon={<RefreshCw size={20} className={refresh.running ? styles.spin : undefined} />}
            label="Update All"
            onClick={() => refresh.run(undefined)}
            disabled={refresh.running || !podcasts.data?.length}
          />
        </>
      }
    >
      {refresh.error && <Alert kind="danger">{refresh.error.message}</Alert>}
      {podcasts.error && <Alert kind="danger">{podcasts.error.message}</Alert>}
      {podcasts.data?.length === 0 && (
        <EmptyState icon={<PodcastIcon size={28} />} title="No podcasts yet">
          <p>Search for a podcast or paste its RSS feed address.</p>
          <Button
            variant="primary"
            icon={<Plus size={16} />}
            onClick={() => navigate('/podcasts/add')}
          >
            Add podcast
          </Button>
        </EmptyState>
      )}
      <div className={styles.grid}>
        {podcasts.data?.map((p) => (
          <Link key={p.id} to={`/podcasts/${p.id}`} className={styles.poster}>
            <Cover src={coverUrl(p.id, p.added)} title={p.title} size={170} />
            <div
              className={styles.posterBar}
              data-state={p.lastRefreshError ? 'error' : p.monitored ? 'ok' : 'off'}
              title={`${p.episodeFileCount} of ${p.episodeCount} episodes downloaded`}
            >
              <div
                style={{
                  width: `${p.episodeCount ? (p.episodeFileCount / p.episodeCount) * 100 : 0}%`,
                }}
              />
            </div>
            <div className={styles.posterTitle}>{p.title}</div>
            <div className={styles.posterMeta}>
              {p.episodeFileCount}/{p.episodeCount} episodes · {formatBytes(p.sizeOnDisk)}
            </div>
          </Link>
        ))}
      </div>
    </Page>
  )
}
