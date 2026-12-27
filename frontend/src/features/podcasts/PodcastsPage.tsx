import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Plus, Podcast as PodcastIcon, RefreshCw } from 'lucide-react'
import { useNavigate } from 'react-router'
import { put } from '../../api/client'
import { useCommand } from '../../app/useCommand'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { ToolbarButton } from '../../components/Page'
import { podcastItem } from '../library/libraryItems'
import { LibraryPage } from '../library/LibraryPage'
import { coverUrl, podcastsKey, usePodcasts } from './usePodcasts'
import styles from './Podcasts.module.css'
import { t } from '../../i18n'

export function PodcastsPage() {
  const podcasts = usePodcasts()
  const navigate = useNavigate()
  const client = useQueryClient()
  const refresh = useCommand('RefreshPodcasts', [podcastsKey])

  const monitor = useMutation({
    mutationFn: (id: number) => {
      const p = podcasts.data!.find((x) => x.id === id)!
      return put(`/podcast/${id}`, {
        monitored: !p.monitored,
        monitorNewEpisodes: p.monitorNewEpisodes,
        keepEpisodes: p.keepEpisodes,
      })
    },
    onSettled: () => client.invalidateQueries({ queryKey: podcastsKey }),
  })

  return (
    <LibraryPage
      title={t('Podcasts')}
      route="/podcasts"
      icon={PodcastIcon}
      square
      doneLabel={t('Up to date')}
      items={podcasts.data?.map((p) => podcastItem(p, coverUrl(p.id, p.added)))}
      error={podcasts.error ?? refresh.error ?? monitor.error}
      onToggleMonitored={(i) => monitor.mutate(i.id)}
      toolbar={
        <>
          <ToolbarButton
            icon={<Plus size={16} />}
            label={t('Add New')}
            onClick={() => navigate('/podcasts/add')}
          />
          <ToolbarButton
            icon={<RefreshCw size={16} className={refresh.running ? styles.spin : undefined} />}
            label={t('Update All')}
            onClick={() => refresh.run(undefined)}
            disabled={refresh.running || !podcasts.data?.length}
          />
        </>
      }
      empty={
        <EmptyState icon={<PodcastIcon size={28} />} title={t('No podcasts yet')}>
          <p>{t('Search for a podcast or paste its RSS feed address.')}</p>
          <Button
            variant="primary"
            icon={<Plus size={16} />}
            onClick={() => navigate('/podcasts/add')}
          >
            {t('Add podcast')}
          </Button>
        </EmptyState>
      }
    />
  )
}
