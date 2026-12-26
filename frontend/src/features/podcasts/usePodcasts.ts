import { useQuery } from '@tanstack/react-query'
import { apiUrl, api } from '../../api/client'
import type { Episode, Podcast, RootFolder } from '../../api/types'

export const podcastsKey = ['podcasts']

export const usePodcasts = (enabled = true) =>
  useQuery({ queryKey: podcastsKey, queryFn: () => api<Podcast[]>('/podcast'), enabled })

// While monitored episodes are waiting, poll so finished downloads show up without a reload.
const whileWaiting = (podcast?: Podcast) =>
  podcast?.monitored && podcast.monitoredMissingCount > 0 ? 5000 : false

export const usePodcast = (id: number) =>
  useQuery({
    queryKey: [...podcastsKey, id],
    queryFn: () => api<Podcast>(`/podcast/${id}`),
    refetchInterval: (q) => whileWaiting(q.state.data),
  })

export const useEpisodes = (id: number, podcast?: Podcast) =>
  useQuery({
    refetchInterval: whileWaiting(podcast),
    queryKey: [...podcastsKey, id, 'episodes'],
    queryFn: () => api<Episode[]>(`/podcast/${id}/episodes`),
  })

export const useRootFolders = () =>
  useQuery({ queryKey: ['rootfolders'], queryFn: () => api<RootFolder[]>('/rootfolder') })

export const coverUrl = (id: number, version: string) =>
  apiUrl(`/mediacover/podcast/${id}?v=${encodeURIComponent(version)}`)
