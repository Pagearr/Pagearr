import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { api, post } from '../api/client'
import type { Command } from '../api/types'
import { t } from '../i18n'

const done = (c: Command) => c.status !== 'queued' && c.status !== 'started'

/**
 * Starts a backend command (like Sonarr's POST /command) and waits for it to finish,
 * then refreshes the given queries. `running` stays true until the command ends.
 */
export function useCommand(name: string, refresh: unknown[][] = []) {
  const client = useQueryClient()
  const [running, setRunning] = useState(false)

  const mutation = useMutation({
    mutationFn: async (itemId?: number) => {
      setRunning(true)
      try {
        let command = await post<Command>('/command', { name, itemId })
        while (!done(command)) {
          await new Promise((resolve) => setTimeout(resolve, 1000))
          command = await api<Command>(`/command/${command.id}`)
        }
        if (command.status === 'failed')
          throw new Error(command.message ?? t('{name} failed', { name }))
        return command
      } finally {
        setRunning(false)
        for (const key of refresh) void client.invalidateQueries({ queryKey: key })
      }
    },
  })

  return { run: mutation.mutate, running, error: mutation.error }
}
