import { Plus, RefreshCw, ScrollText } from 'lucide-react'
import { useState } from 'react'
import { useCommand } from '../../app/useCommand'
import { Alert } from '../../components/Alert'
import { EmptyState } from '../../components/EmptyState'
import { Page, ToolbarButton } from '../../components/Page'
import { FollowingSection } from '../authors/AuthorsPages'
import { FollowModal } from '../authors/FollowModal'
import { followsKey, useFollows } from '../authors/useFollows'
import { booksKey } from '../books/useBooks'

export function ImportListsPage() {
  const refresh = useCommand('RefreshAuthors', [followsKey, booksKey])
  const follows = useFollows()
  const [adding, setAdding] = useState(false)

  return (
    <Page
      title="Import Lists"
      toolbar={
        <>
          <ToolbarButton
            icon={<Plus size={20} />}
            label="Add List"
            onClick={() => setAdding(true)}
          />
          <ToolbarButton
            icon={<RefreshCw size={20} />}
            label={refresh.running ? 'Refreshing…' : 'Refresh Lists'}
            disabled={refresh.running}
            onClick={() => refresh.run()}
          />
        </>
      }
    >
      {adding && (
        <FollowModal kind="list" initialMediaType="book" onClose={() => setAdding(false)} />
      )}
      {refresh.error && <Alert kind="danger">{refresh.error.message}</Alert>}
      <FollowingSection lists />
      {follows.data?.every((f) => f.kind !== 'list') && (
        <EmptyState icon={<ScrollText size={28} />} title="No import lists yet">
          <p>
            Books on an Apple Books chart or a public list on Open Library or Hardcover are added to
            the library on their own.
          </p>
        </EmptyState>
      )}
    </Page>
  )
}
