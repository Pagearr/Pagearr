import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, expect, it, vi } from 'vitest'
import { formatUptime } from '../features/system/uptime'
import { App } from './App'

afterEach(() => vi.unstubAllGlobals())

function renderAt(path: string, auth: object) {
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string) =>
      Promise.resolve({
        ok: true,
        status: 200,
        json: () => Promise.resolve(url.includes('/auth') ? auth : []),
      }),
    ),
  )
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>
        <App />
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

it('shows first-run setup when no user exists', async () => {
  renderAt('/', { setupRequired: true, authenticated: false, username: null })
  expect(await screen.findByRole('button', { name: 'Create account' })).toBeInTheDocument()
})

it('shows the login page when signed out', async () => {
  renderAt('/', { setupRequired: false, authenticated: false, username: null })
  expect(await screen.findByRole('button', { name: 'Sign in' })).toBeInTheDocument()
})

it('shows the app shell with navigation when signed in', async () => {
  renderAt('/books', { setupRequired: false, authenticated: true, username: 'admin' })
  expect(await screen.findByRole('heading', { name: 'Books' })).toBeInTheDocument()
  for (const label of [
    'Audiobooks',
    'Authors',
    'Podcasts',
    'Calendar',
    'Wanted',
    'Queue',
    'Settings',
    'System',
  ]) {
    expect(screen.getByRole('link', { name: label })).toBeInTheDocument()
  }
})

it('formats uptime', () => {
  const start = new Date('2026-01-01T00:00:00Z')
  expect(formatUptime(start, new Date('2026-01-01T00:05:00Z'))).toBe('5m')
  expect(formatUptime(start, new Date('2026-01-02T03:04:00Z'))).toBe('1d 3h 4m')
})
