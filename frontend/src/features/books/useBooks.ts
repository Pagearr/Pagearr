import { useQuery } from '@tanstack/react-query'
import { apiUrl, api } from '../../api/client'
import type { RootFolder } from '../../api/types'
import type { Book, BookFile, BookMediaType, BookQueueItem, QualityProfile } from './bookTypes'

export const booksKey = ['books']
export const bookQueueKey = ['book-queue']

export const useBooks = (mediaType: BookMediaType) =>
  useQuery({
    queryKey: [...booksKey, 'list', mediaType],
    queryFn: () => api<Book[]>(`/book?mediaType=${mediaType}`),
  })

export const useBook = (id: number) =>
  useQuery({ queryKey: [...booksKey, id], queryFn: () => api<Book>(`/book/${id}`) })

export const useBookFiles = (id: number) =>
  useQuery({
    queryKey: [...booksKey, id, 'files'],
    queryFn: () => api<BookFile[]>(`/book/${id}/files`),
  })

// A number polls always; 'whileAny' polls every 5 s only while the queue has items.
export const useBookQueue = (interval: number | 'whileAny') =>
  useQuery({
    queryKey: bookQueueKey,
    queryFn: () => api<BookQueueItem[]>('/queue/book'),
    refetchInterval:
      interval === 'whileAny' ? (q) => (q.state.data?.length ? 5000 : false) : interval,
  })

export const useBookRootFolders = (mediaType: BookMediaType) =>
  useQuery({
    queryKey: ['rootfolders'],
    queryFn: () => api<RootFolder[]>('/rootfolder'),
    select: (folders) => folders.filter((f) => f.mediaType === mediaType),
  })

export const useBookProfiles = (mediaType: BookMediaType) =>
  useQuery({
    queryKey: ['qualityprofiles'],
    queryFn: () => api<QualityProfile[]>('/qualityprofile'),
    select: (profiles) => profiles.filter((p) => p.mediaType === mediaType),
  })

// "v" changes with the row and the cover, so a reused id (new database, restore) or an old cover is never shown.
export const bookCoverUrl = (book: Pick<Book, 'mediaType' | 'id' | 'added' | 'imageUrl'>) =>
  apiUrl(
    `/mediacover/${book.mediaType}/${book.id}?v=${encodeURIComponent(book.added + (book.imageUrl ?? ''))}`,
  )
