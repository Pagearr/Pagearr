import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Download, TriangleAlert } from 'lucide-react'
import { Fragment, useState } from 'react'
import { api, post } from '../../api/client'
import { Alert } from '../../components/Alert'
import { confirmAction } from '../../components/confirmAction'
import { Button } from '../../components/Button'
import { Modal } from '../../components/Modal'
import { Cell, IconButton, Label, Table } from '../../components/Table'
import { formatBytes } from '../../utils/format'
import type { Book, ReleaseDecision, ReleaseSearchResult } from './bookTypes'
import { formatAge } from './bookUtils'
import { bookQueueKey } from './useBooks'
import styles from './Books.module.css'
import { t, ts } from '../../i18n'

export function ReleaseSearchModal({ book, onClose }: { book: Book; onClose: () => void }) {
  const client = useQueryClient()
  const [open, setOpen] = useState<string | null>(null)
  const releases = useQuery({
    queryKey: ['book-releases', book.id],
    queryFn: () => api<ReleaseSearchResult>(`/release?bookId=${book.id}`),
    staleTime: 0,
    gcTime: 0,
    retry: false,
  })
  const grab = useMutation({
    mutationFn: (d: ReleaseDecision) =>
      post('/release', { bookId: book.id, guid: d.release.guid, indexerId: d.release.indexerId }),
    onSuccess: () => void client.invalidateQueries({ queryKey: bookQueueKey }),
  })

  const download = async (d: ReleaseDecision) => {
    const ok =
      d.approved ||
      (await confirmAction({
        title: t('Grab Rejected Release'),
        message: `${t('This release was rejected:')}\n\n${d.rejections.map(ts).join('\n')}\n\n${t('Grab it anyway?')}`,
        confirmLabel: t('Grab'),
      }))
    if (ok) grab.mutate(d)
  }

  return (
    <Modal
      title={t('Manual Search - {name}', { name: book.title })}
      onClose={onClose}
      wide
      footer={<Button onClick={onClose}>{t('Close')}</Button>}
    >
      {releases.isLoading && <p>{t('Searching indexers...')}</p>}
      {releases.error && <Alert kind="danger">{releases.error.message}</Alert>}
      {grab.error && <Alert kind="danger">{grab.error.message}</Alert>}
      {grab.isSuccess && <Alert kind="success">{t('Release sent to the download client.')}</Alert>}
      {releases.data?.errors.map((e) => (
        <Alert key={e} kind="warning">
          {ts(e)}
        </Alert>
      ))}
      {releases.data?.decisions.length === 0 && (
        <Alert kind="info">{t('No releases found.')}</Alert>
      )}
      {!!releases.data?.decisions.length && (
        <Table
          columns={[
            t('Protocol'),
            t('Age'),
            t('Title'),
            t('Indexer'),
            t('Size'),
            t('Peers'),
            t('Format'),
            t('Score'),
            '',
          ]}
        >
          {releases.data.decisions.map((d) => {
            const r = d.release
            const expanded = open === r.guid
            return (
              <Fragment key={`${r.indexerId}-${r.guid}`}>
                <tr className={d.approved ? undefined : styles.rejected}>
                  <Cell>
                    <Label>{r.protocol}</Label>
                  </Cell>
                  <Cell>{formatAge(r.publishDate)}</Cell>
                  <Cell>
                    {r.infoUrl ? (
                      <a href={r.infoUrl} target="_blank" rel="noreferrer noopener">
                        {r.title}
                      </a>
                    ) : (
                      r.title
                    )}
                  </Cell>
                  <Cell>{r.indexer}</Cell>
                  <Cell>{formatBytes(r.size)}</Cell>
                  <Cell>
                    {r.protocol === 'torrent' ? `${r.seeders ?? 0}/${r.peers ?? 0}` : '-'}
                  </Cell>
                  <Cell>{d.format ? <Label>{d.format.toUpperCase()}</Label> : '-'}</Cell>
                  <Cell>
                    <span title={d.customFormats.join(', ') || undefined}>
                      {d.score > 0 ? `+${d.score}` : d.score}
                    </span>
                  </Cell>
                  <Cell className={styles.actions}>
                    {!d.approved && (
                      <IconButton
                        title={d.rejections.map(ts).join('; ')}
                        onClick={() => setOpen(expanded ? null : r.guid)}
                      >
                        <TriangleAlert size={16} className={styles.errorText} />
                      </IconButton>
                    )}
                    <IconButton title={t('Download')} onClick={() => download(d)}>
                      <Download size={16} />
                    </IconButton>
                  </Cell>
                </tr>
                {expanded && (
                  <tr>
                    <Cell colSpan={9}>
                      <ul className={styles.rejections}>
                        {d.rejections.map((x) => (
                          <li key={x}>{ts(x)}</li>
                        ))}
                      </ul>
                    </Cell>
                  </tr>
                )}
              </Fragment>
            )
          })}
        </Table>
      )}
    </Modal>
  )
}
