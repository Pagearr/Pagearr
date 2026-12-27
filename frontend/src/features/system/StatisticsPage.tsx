import { useQuery } from '@tanstack/react-query'
import { api } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Page, Section } from '../../components/Page'
import { Cell, Table } from '../../components/Table'
import { formatBytes } from '../../utils/format'
import type { Book } from '../books/bookTypes'
import { booksKey } from '../books/useBooks'
import { usePodcasts } from '../podcasts/usePodcasts'
import { summarize } from './statistics'
import { t } from '../../i18n'

export function StatisticsPage() {
  const books = useQuery({
    queryKey: [...booksKey, 'all'],
    queryFn: () => api<Book[]>('/book'),
  })
  const podcasts = usePodcasts()
  const error = books.error ?? podcasts.error
  const stats = books.data && podcasts.data && summarize(books.data, podcasts.data)

  return (
    <Page title={t('Statistics')}>
      {error && <Alert kind="danger">{error.message}</Alert>}
      {stats && (
        <>
          <Section legend={t('Library')}>
            <Table
              columns={[
                '',
                t('Total'),
                t('Monitored'),
                t('Downloaded'),
                t('Missing'),
                t('Files'),
                t('Size on Disk'),
              ]}
            >
              {stats.totals.map((t) => (
                <tr key={t.label}>
                  <Cell>{t.label}</Cell>
                  <Cell>{t.items}</Cell>
                  <Cell>{t.monitored}</Cell>
                  <Cell>{t.downloaded}</Cell>
                  <Cell>{t.missing}</Cell>
                  <Cell>{t.files}</Cell>
                  <Cell>{formatBytes(t.size)}</Cell>
                </tr>
              ))}
            </Table>
          </Section>
          {[
            { legend: t('Formats'), rows: stats.formats },
            { legend: t('Largest Authors'), rows: stats.authors },
          ].map(
            ({ legend, rows }) =>
              rows.length > 0 && (
                <Section key={legend} legend={legend}>
                  <Table columns={[t('Name'), t('Books'), t('Size on Disk')]}>
                    {rows.map((r) => (
                      <tr key={r.name}>
                        <Cell>{r.name}</Cell>
                        <Cell>{r.items}</Cell>
                        <Cell>{formatBytes(r.size)}</Cell>
                      </tr>
                    ))}
                  </Table>
                </Section>
              ),
          )}
        </>
      )}
    </Page>
  )
}
