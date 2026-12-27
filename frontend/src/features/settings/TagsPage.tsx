import { Tags } from 'lucide-react'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { Page } from '../../components/Page'
import { Cell, Label, Table } from '../../components/Table'
import { useTags } from '../../components/useTags'
import { AutoTags } from './AutoTags'
import { t, ts } from '../../i18n'

export function TagsPage() {
  const tags = useTags()
  return (
    <Page title={t('Tags')}>
      {tags.error && <Alert kind="danger">{tags.error.message}</Alert>}
      {tags.data?.length === 0 && (
        <EmptyState icon={<Tags size={28} />} title={t('No tags yet')}>
          <p>
            {t(
              'Add tags to books, indexers, download clients, notifications and profiles to choose what is used for which books.',
            )}
          </p>
        </EmptyState>
      )}
      {!!tags.data?.length && (
        <Table columns={[t('Tag'), t('Used By')]}>
          {tags.data.map((tag) => (
            <tr key={tag.label}>
              <Cell>
                <Label>{tag.label}</Label>
              </Cell>
              <Cell>{tag.uses.map((u) => `${u.count} ${ts(u.name)}`).join(', ')}</Cell>
            </tr>
          ))}
        </Table>
      )}
      <AutoTags />
    </Page>
  )
}
