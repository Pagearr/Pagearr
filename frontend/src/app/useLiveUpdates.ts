import { useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import { apiUrl } from '../api/client'

/** What the server can change on its own. Searches and forms are left out: reloading those costs indexer calls or input. */
const live = [
  'books',
  'podcasts',
  'queue',
  'book-queue',
  'history',
  'blocklist',
  'health',
  'watchfolder',
  'calendar',
  'follows',
]

/** Reloads what is on screen when the server says something changed. Closed in hidden tabs: browsers allow few connections. */
export function useLiveUpdates() {
  const client = useQueryClient()
  useEffect(() => {
    if (typeof EventSource === 'undefined') return
    let source: EventSource | undefined
    const refresh = () =>
      void client.invalidateQueries({
        predicate: (q) => live.includes(String(q.queryKey[0])) && q.queryKey[1] !== 'rename',
      })
    const update = () => {
      if (document.hidden) {
        source?.close()
        source = undefined
      } else if (!source) {
        source = new EventSource(apiUrl('/events'))
        source.onmessage = refresh
      }
    }
    const onVisibility = () => {
      if (!document.hidden) refresh()
      update()
    }
    update()
    document.addEventListener('visibilitychange', onVisibility)
    return () => {
      document.removeEventListener('visibilitychange', onVisibility)
      source?.close()
    }
  }, [client])
}
