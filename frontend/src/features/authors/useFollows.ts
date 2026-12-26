import { useQuery } from '@tanstack/react-query'
import { api } from '../../api/client'
import type { BookMediaType } from '../books/bookTypes'

export type Follow = {
  id: number
  kind: 'author' | 'series' | 'list'
  foreignId: string
  name: string
  mediaType: BookMediaType
  newOnly: boolean
  lastRefresh: string | null
  lastError: string | null
}

export const followsKey = ['follows']

export const useFollows = () =>
  useQuery({ queryKey: followsKey, queryFn: () => api<Follow[]>('/follow') })
