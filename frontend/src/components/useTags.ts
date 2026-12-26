import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'

export type TagUse = { label: string; uses: { name: string; count: number }[] }

export const tagsKey = ['tags']

export const useTags = () => useQuery({ queryKey: tagsKey, queryFn: () => api<TagUse[]>('/tag') })
