import { useMutation, useQueryClient } from '@tanstack/react-query'
import { BookOpen, FolderInput, Headphones, Plus } from 'lucide-react'
import { Link, useNavigate } from 'react-router'
import { put } from '../../api/client'
import { useCommand } from '../../app/useCommand'
import { Button } from '../../components/Button'
import { EmptyState } from '../../components/EmptyState'
import { ToolbarButton } from '../../components/Page'
import { bookItem } from '../library/libraryItems'
import { LibraryPage } from '../library/LibraryPage'
import { BulkActions } from './BulkActions'
import type { BookMediaType } from './bookTypes'
import { mediaLabels } from './bookUtils'
import { bookCoverUrl, booksKey, useBookQueue, useBooks } from './useBooks'
import { t, tx } from '../../i18n'

export function BooksLibraryPage({ mediaType }: { mediaType: BookMediaType }) {
  const { plural, route } = mediaLabels[mediaType]
  const books = useBooks(mediaType)
  const queue = useBookQueue('whileAny')
  const navigate = useNavigate()
  const client = useQueryClient()
  const search = useCommand('MissingBookSearch', [booksKey])
  const Icon = mediaType === 'audiobook' ? Headphones : BookOpen
  const downloading = new Set(queue.data?.map((q) => q.bookId))

  const monitor = useMutation({
    mutationFn: (id: number) => {
      const book = books.data!.find((b) => b.id === id)!
      return put(`/book/${id}`, {
        monitored: !book.monitored,
        qualityProfileId: book.qualityProfileId,
      })
    },
    onSettled: () => client.invalidateQueries({ queryKey: booksKey }),
  })

  return (
    <LibraryPage
      key={mediaType}
      title={plural}
      route={route}
      icon={Icon}
      hasYear
      items={books.data?.map((b) =>
        bookItem(b, bookCoverUrl(mediaType, b.id, b.added), downloading.has(b.id)),
      )}
      error={books.error ?? monitor.error ?? search.error}
      bulk={(ids, clear) => <BulkActions mediaType={mediaType} ids={ids} onDone={clear} />}
      onToggleMonitored={(i) => monitor.mutate(i.id)}
      onSearch={(i) => search.run(i.id)}
      toolbar={
        <>
          <ToolbarButton
            icon={<Plus size={16} />}
            label={t('Add New')}
            onClick={() => navigate(`${route}/add`)}
          />
          <ToolbarButton
            icon={<FolderInput size={16} />}
            label={t('Library Import')}
            onClick={() => navigate(`${route}/import`)}
          />
        </>
      }
      empty={
        <EmptyState
          icon={<Icon size={28} />}
          title={t('No {items} yet', { items: plural.toLowerCase() })}
        >
          <p>
            {tx(
              'Add a root folder under {page}, then set up an indexer and a download client, and add your {items}.',
              {
                page: (
                  <Link to="/settings/mediamanagement">{t('Settings → Media Management')}</Link>
                ),
                items: plural.toLowerCase(),
              },
            )}
          </p>
          <Button
            variant="primary"
            icon={<Plus size={16} />}
            onClick={() => navigate(`${route}/add`)}
          >
            {mediaType === 'book' ? t('Add book') : t('Add audiobook')}
          </Button>{' '}
          <Button icon={<FolderInput size={16} />} onClick={() => navigate(`${route}/import`)}>
            {t('Import existing {items}', { items: plural.toLowerCase() })}
          </Button>
        </EmptyState>
      }
    />
  )
}
