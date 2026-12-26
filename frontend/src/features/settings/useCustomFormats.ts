import { useQuery } from '@tanstack/react-query'
import { api } from '../../api/client'
import type { CustomFormat } from './formatScores'

export const useCustomFormats = () =>
  useQuery({ queryKey: ['customformat'], queryFn: () => api<CustomFormat[]>('/customformat') })
