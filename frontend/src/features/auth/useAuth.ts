import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, post } from '../../api/client'
import type { AuthStatus } from '../../api/types'

export const authKey = ['auth', 'status']

export function useAuthStatus() {
  return useQuery({
    queryKey: authKey,
    queryFn: () => api<AuthStatus>('/auth/status'),
    staleTime: 60_000,
  })
}

export function useAuthAction(path: '/auth/login' | '/auth/setup') {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: { username: string; password: string }) => post<AuthStatus>(path, body),
    onSuccess: (status) => client.setQueryData(authKey, status),
  })
}

/** First run without an account: no login from the local network. */
export function useSkipSetup() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => post<void>('/auth/skip'),
    onSuccess: () => client.invalidateQueries({ queryKey: authKey }),
  })
}

export function useLogout() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => post<void>('/auth/logout'),
    onSuccess: () => {
      // Drop cached data from the session, then show the login page.
      client.removeQueries({ predicate: (query) => query.queryKey[0] !== authKey[0] })
      client.setQueryData<AuthStatus>(authKey, (old) => ({
        setupRequired: false,
        method: 'forms',
        oidcEnabled: false,
        oidcButtonLabel: null,
        hasUsers: true,
        localOnly: false,
        ...old,
        authenticated: false,
        username: null,
      }))
    },
  })
}
