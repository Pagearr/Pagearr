import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ShieldBan, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { api, del, post } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { FormGroup, TextInput } from '../../components/Form'
import { Page, Section } from '../../components/Page'
import { Cell, IconButton, Table } from '../../components/Table'
import { formatDateTime } from '../../utils/format'
import { t, ts } from '../../i18n'

type BlocklistItem = {
  id: number
  bookId: number
  bookTitle: string
  title: string
  indexer: string | null
  date: string
  reason: string | null
}

type RemotePathMapping = { id: number; host: string; remotePath: string; localPath: string }

export function BlocklistPage() {
  const client = useQueryClient()
  const list = useQuery({
    queryKey: ['blocklist'],
    queryFn: () => api<BlocklistItem[]>('/blocklist'),
  })
  const remove = useMutation({
    mutationFn: (id: number) => del(`/blocklist/${id}`),
    onSuccess: () => client.invalidateQueries({ queryKey: ['blocklist'] }),
  })

  return (
    <Page title={t('Blocklist')}>
      {list.error && <Alert kind="danger">{list.error.message}</Alert>}
      {list.data?.length === 0 && (
        <EmptyState icon={<ShieldBan size={28} />} title={t('Blocklist is empty')}>
          <p>
            {t('Releases that failed to download are listed here so they are not grabbed again.')}
          </p>
        </EmptyState>
      )}
      {!!list.data?.length && (
        <Table columns={[t('Book'), t('Release'), t('Indexer'), t('Reason'), t('Date'), '']}>
          {list.data.map((item) => (
            <tr key={item.id}>
              <Cell>
                <Link to={`/books/${item.bookId}`}>{item.bookTitle}</Link>
              </Cell>
              <Cell>{item.title}</Cell>
              <Cell>{item.indexer}</Cell>
              <Cell>{item.reason && ts(item.reason)}</Cell>
              <Cell>{formatDateTime(item.date)}</Cell>
              <Cell>
                <IconButton
                  title={t('Remove from blocklist')}
                  onClick={() => remove.mutate(item.id)}
                >
                  <Trash2 size={16} />
                </IconButton>
              </Cell>
            </tr>
          ))}
        </Table>
      )}
    </Page>
  )
}

/** Sonarr-style remote path mappings: the client's path → the same folder as Pagearr sees it. */
export function RemotePathMappings() {
  const client = useQueryClient()
  const [form, setForm] = useState({ host: '', remotePath: '', localPath: '' })
  const list = useQuery({
    queryKey: ['remotepathmapping'],
    queryFn: () => api<RemotePathMapping[]>('/remotepathmapping'),
  })
  const refresh = () => client.invalidateQueries({ queryKey: ['remotepathmapping'] })
  const add = useMutation({
    mutationFn: () => post<RemotePathMapping>('/remotepathmapping', form),
    onSuccess: () => {
      setForm({ host: '', remotePath: '', localPath: '' })
      refresh()
    },
  })
  const remove = useMutation({
    mutationFn: (id: number) => del(`/remotepathmapping/${id}`),
    onSuccess: refresh,
  })

  return (
    <Section legend={t('Remote Path Mappings')}>
      <p>
        {t(
          'Only needed when the download client sees its download folder at a different path than Pagearr, for example when they run in different containers with different volumes.',
        )}
      </p>
      {!!list.data?.length && (
        <Table columns={[t('Host'), t('Remote path'), t('Local path'), '']}>
          {list.data.map((m) => (
            <tr key={m.id}>
              <Cell>{m.host}</Cell>
              <Cell>{m.remotePath}</Cell>
              <Cell>{m.localPath}</Cell>
              <Cell>
                <IconButton title={t('Delete mapping')} onClick={() => remove.mutate(m.id)}>
                  <Trash2 size={16} />
                </IconButton>
              </Cell>
            </tr>
          ))}
        </Table>
      )}
      {add.error && <Alert kind="danger">{add.error.message}</Alert>}
      <form
        onSubmit={(e) => {
          e.preventDefault()
          add.mutate()
        }}
      >
        <FormGroup
          label={t('Host')}
          help={t("The download client's host, as entered in its settings.")}
        >
          {(id) => (
            <TextInput
              id={id}
              value={form.host}
              onChange={(e) => setForm({ ...form, host: e.target.value })}
              placeholder="qbittorrent"
            />
          )}
        </FormGroup>
        <FormGroup label={t('Remote path')} help={t('The path the download client reports.')}>
          {(id) => (
            <TextInput
              id={id}
              value={form.remotePath}
              onChange={(e) => setForm({ ...form, remotePath: e.target.value })}
              placeholder="/downloads/"
            />
          )}
        </FormGroup>
        <FormGroup label={t('Local path')} help={t('The same folder as Pagearr sees it.')}>
          {(id) => (
            <TextInput
              id={id}
              value={form.localPath}
              onChange={(e) => setForm({ ...form, localPath: e.target.value })}
              placeholder="/data/downloads/"
            />
          )}
        </FormGroup>
        <Button type="submit" variant="primary" disabled={add.isPending}>
          {t('Add mapping')}
        </Button>
      </form>
    </Section>
  )
}
