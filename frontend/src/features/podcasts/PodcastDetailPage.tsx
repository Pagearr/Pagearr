import { useMutation, useQueryClient } from '@tanstack/react-query'
import {
  Bookmark,
  BookmarkX,
  Download,
  ExternalLink,
  Folder,
  HardDrive,
  Pencil,
  Podcast as PodcastIcon,
  RefreshCw,
  Trash2,
} from 'lucide-react'
import { useState } from 'react'
import { useNavigate, useParams } from 'react-router'
import { ApiError, del, put } from '../../api/client'
import type { Episode, Podcast } from '../../api/types'
import { Alert } from '../../components/Alert'
import { confirmAction } from '../../components/confirmAction'
import { Button } from '../../components/Button'
import { CheckInput, FormGroup, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { Page, ToolbarButton, ToolbarSeparator } from '../../components/Page'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { useCommand } from '../../app/useCommand'
import { formatBytes, formatDate, formatDateTime, formatDuration } from '../../utils/format'
import { languageName, plainText } from '../../utils/text'
import { DetailHero, DetailOverview, HeroChip } from '../library/DetailHero'
import { coverUrl, podcastsKey, useEpisodes, usePodcast } from './usePodcasts'
import styles from './Podcasts.module.css'

export function PodcastDetailPage() {
  const id = Number(useParams().id)
  const podcast = usePodcast(id)
  const episodes = useEpisodes(id, podcast.data)
  const navigate = useNavigate()
  const client = useQueryClient()
  const refresh = useCommand('RefreshPodcasts', [podcastsKey])
  const download = useCommand('DownloadEpisodes', [podcastsKey])
  const [editing, setEditing] = useState(false)
  const [deleting, setDeleting] = useState(false)

  const monitorEpisodes = useMutation({
    mutationFn: ({ ids, monitored }: { ids: number[]; monitored: boolean }) =>
      put('/episode/monitor', { episodeIds: ids, monitored }),
    onSettled: () => client.invalidateQueries({ queryKey: podcastsKey }),
  })

  const deleteFile = useMutation({
    mutationFn: (episodeId: number) => del(`/episode/${episodeId}/file`),
    onSettled: () => client.invalidateQueries({ queryKey: podcastsKey }),
  })

  const toggle = useMutation({
    mutationFn: (x: Podcast) =>
      put(`/podcast/${x.id}`, {
        monitored: !x.monitored,
        monitorNewEpisodes: x.monitorNewEpisodes,
        keepEpisodes: x.keepEpisodes,
      }),
    onSettled: () => client.invalidateQueries({ queryKey: podcastsKey }),
  })

  if (podcast.error) {
    return (
      <Page title="Podcast">
        <Alert kind="danger">{podcast.error.message}</Alert>
      </Page>
    )
  }

  const p = podcast.data
  if (!p) return null
  const error =
    refresh.error ?? download.error ?? monitorEpisodes.error ?? deleteFile.error ?? toggle.error
  const all = episodes.data ?? []
  const allMonitored = all.length > 0 && all.every((e) => e.monitored)

  return (
    <Page
      title={p.title}
      hero={
        <DetailHero
          title={p.title}
          subtitle={p.author}
          cover={coverUrl(p.id, p.added)}
          icon={PodcastIcon}
          square
          monitored={p.monitored}
          onToggleMonitored={() => toggle.mutate(p)}
          busy={toggle.isPending}
          facts={[
            `${p.episodeFileCount}/${p.episodeCount} episodes`,
            p.keepEpisodes > 0 && `Keeps newest ${p.keepEpisodes}`,
            languageName(p.language),
          ]}
        >
          <HeroChip icon={Folder} title="Path">
            {p.path}
          </HeroChip>
          <HeroChip icon={HardDrive} title="Size on disk">
            {formatBytes(p.sizeOnDisk)}
          </HeroChip>
          <HeroChip icon={RefreshCw} title="Feed refreshed">
            {formatDateTime(p.lastRefresh)}
          </HeroChip>
          {p.websiteUrl && (
            <HeroChip icon={ExternalLink} title="Website">
              <a href={p.websiteUrl} target="_blank" rel="noreferrer noopener">
                Website
              </a>
            </HeroChip>
          )}
        </DetailHero>
      }
      toolbar={
        <>
          <ToolbarButton
            icon={<RefreshCw size={20} className={refresh.running ? styles.spin : undefined} />}
            label="Refresh"
            onClick={() => refresh.run(id)}
            disabled={refresh.running}
          />
          <ToolbarButton
            icon={<Download size={20} />}
            label="Download Missing"
            onClick={() => download.run(id)}
            disabled={download.running || p.monitoredMissingCount === 0}
          />
          <ToolbarButton
            icon={allMonitored ? <BookmarkX size={20} /> : <Bookmark size={20} />}
            label={allMonitored ? 'Unmonitor All' : 'Monitor All'}
            onClick={() =>
              monitorEpisodes.mutate({ ids: all.map((e) => e.id), monitored: !allMonitored })
            }
            disabled={monitorEpisodes.isPending || all.length === 0}
          />
          <ToolbarSeparator />
          <ToolbarButton
            icon={<Pencil size={20} />}
            label="Edit"
            onClick={() => setEditing(true)}
          />
          <ToolbarButton
            icon={<Trash2 size={20} />}
            label="Delete"
            onClick={() => setDeleting(true)}
          />
        </>
      }
    >
      {p.lastRefreshError && (
        <Alert kind="warning">Last feed refresh failed: {p.lastRefreshError}</Alert>
      )}
      {error && <Alert kind="danger">{error.message}</Alert>}

      <DetailOverview text={plainText(p.description)} />

      <Table columns={['', 'Title', 'Published', 'Length', 'Status', '']}>
        {episodes.data?.map((e) => (
          <tr key={e.id}>
            <Cell>
              <IconButton
                title={e.monitored ? 'Unmonitor episode' : 'Monitor episode'}
                disabled={!e.enclosureUrl}
                onClick={() => monitorEpisodes.mutate({ ids: [e.id], monitored: !e.monitored })}
              >
                <Bookmark size={16} fill={e.monitored ? 'currentColor' : 'none'} />
              </IconButton>
            </Cell>
            <Cell className={styles.episodeTitle} title={e.description ?? undefined}>
              {e.title}
            </Cell>
            <Cell>{formatDate(e.publishDate)}</Cell>
            <Cell>{formatDuration(e.durationSeconds)}</Cell>
            <Cell>
              <EpisodeStatus episode={e} />
            </Cell>
            <Cell className={styles.actions}>
              {e.filePath ? (
                <IconButton
                  title="Delete file"
                  onClick={async () => {
                    const ok = await confirmAction({
                      title: 'Delete File',
                      message: `Delete the file for “${e.title}”? It will not be downloaded again.`,
                      confirmLabel: 'Delete',
                      danger: true,
                    })
                    if (ok) deleteFile.mutate(e.id)
                  }}
                >
                  <Trash2 size={16} />
                </IconButton>
              ) : (
                <IconButton
                  title="Download"
                  disabled={!e.enclosureUrl}
                  onClick={() => monitorEpisodes.mutate({ ids: [e.id], monitored: true })}
                >
                  <Download size={16} />
                </IconButton>
              )}
            </Cell>
          </tr>
        ))}
      </Table>

      {editing && <EditPodcastModal podcast={p} onClose={() => setEditing(false)} />}
      {deleting && (
        <DeletePodcastModal
          podcast={p}
          onClose={() => setDeleting(false)}
          onDeleted={() => navigate('/podcasts')}
        />
      )}
    </Page>
  )
}

function EpisodeStatus({ episode: e }: { episode: Episode }) {
  if (e.filePath)
    return (
      <span title={e.filePath}>
        <Label kind="success">Downloaded</Label> {formatBytes(e.fileSize)}
      </span>
    )
  if (!e.enclosureUrl) return <Label>No file in feed</Label>
  if (e.downloadError)
    return (
      <span title={e.downloadError}>
        <Label kind="danger">Failed ({e.downloadAttempts})</Label>
      </span>
    )
  if (e.monitored) return <Label kind="warning">Missing</Label>
  return <Label>Not monitored</Label>
}

function EditPodcastModal({ podcast, onClose }: { podcast: Podcast; onClose: () => void }) {
  const [monitored, setMonitored] = useState(podcast.monitored)
  const [monitorNew, setMonitorNew] = useState(podcast.monitorNewEpisodes)
  const [keep, setKeep] = useState(podcast.keepEpisodes)
  const client = useQueryClient()
  const save = useMutation({
    mutationFn: () =>
      put(`/podcast/${podcast.id}`, {
        monitored,
        monitorNewEpisodes: monitorNew,
        keepEpisodes: keep,
      }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: podcastsKey })
      onClose()
    },
  })

  return (
    <Modal
      title={`Edit - ${podcast.title}`}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" busy={save.isPending} onClick={() => save.mutate()}>
            Save
          </Button>
        </>
      }
    >
      {save.error && <Alert kind="danger">{save.error.message}</Alert>}
      <FormGroup
        label="Monitored"
        help="Unmonitored podcasts are refreshed but nothing is downloaded."
      >
        {(id) => (
          <CheckInput
            id={id}
            label="Download monitored episodes"
            checked={monitored}
            onChange={(e) => setMonitored(e.target.checked)}
          />
        )}
      </FormGroup>
      <FormGroup label="New Episodes" help="Monitor episodes that appear in the feed from now on.">
        {(id) => (
          <CheckInput
            id={id}
            label="Monitor new episodes"
            checked={monitorNew}
            onChange={(e) => setMonitorNew(e.target.checked)}
          />
        )}
      </FormGroup>
      <FormGroup
        label="Keep Episodes"
        help="Delete the oldest downloaded episodes beyond this number. 0 keeps everything."
      >
        {(id) => (
          <TextInput
            id={id}
            type="number"
            min={0}
            value={keep}
            onChange={(e) => setKeep(Math.max(0, Number(e.target.value)))}
          />
        )}
      </FormGroup>
    </Modal>
  )
}

function DeletePodcastModal({
  podcast,
  onClose,
  onDeleted,
}: {
  podcast: Podcast
  onClose: () => void
  onDeleted: () => void
}) {
  const [deleteFiles, setDeleteFiles] = useState(false)
  const client = useQueryClient()
  const remove = useMutation({
    mutationFn: () => del(`/podcast/${podcast.id}?deleteFiles=${deleteFiles}`),
    onSuccess: () => {
      client.removeQueries({ queryKey: [...podcastsKey, podcast.id] })
      void client.invalidateQueries({ queryKey: podcastsKey })
      onDeleted()
    },
  })

  return (
    <Modal
      title={`Delete - ${podcast.title}`}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="danger" busy={remove.isPending} onClick={() => remove.mutate()}>
            Delete
          </Button>
        </>
      }
    >
      {remove.error && (
        <Alert kind="danger">
          {remove.error instanceof ApiError ? remove.error.message : 'Could not delete.'}
        </Alert>
      )}
      <p>
        Remove <strong>{podcast.title}</strong> from Pagearr?
      </p>
      <CheckInput
        label={`Also delete ${podcast.episodeFileCount} downloaded file(s) in ${podcast.path}`}
        checked={deleteFiles}
        onChange={(e) => setDeleteFiles(e.target.checked)}
      />
      {deleteFiles && (
        <Alert kind="warning">The files are deleted permanently. This cannot be undone.</Alert>
      )}
    </Modal>
  )
}
