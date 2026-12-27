import { Tags } from 'lucide-react'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { Page } from '../../components/Page'
import { Cell, Label, Table } from '../../components/Table'
import { useTags } from '../../components/useTags'
import { AutoTags } from './AutoTags'

export function TagsPage() {
  const tags = useTags()
  return (
    <Page title="Tags">
      {tags.error && <Alert kind="danger">{tags.error.message}</Alert>}
      {tags.data?.length === 0 && (
        <EmptyState icon={<Tags size={28} />} title="No tags yet">
          <p>
            Add tags to books, indexers, download clients, notifications and profiles to choose what
            is used for which books.
          </p>
        </EmptyState>
      )}
      {!!tags.data?.length && (
        <Table columns={['Tag', 'Used By']}>
          {tags.data.map((t) => (
            <tr key={t.label}>
              <Cell>
                <Label>{t.label}</Label>
              </Cell>
              <Cell>{t.uses.map((u) => `${u.count} ${u.name}`).join(', ')}</Cell>
            </tr>
          ))}
        </Table>
      )}
      <AutoTags />
    </Page>
  )
}
