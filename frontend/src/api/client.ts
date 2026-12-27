import { ts } from '../i18n'

/** Error from the Pagearr API, built from an RFC 7807 problem response when there is one. */
export class ApiError extends Error {
  readonly status: number
  readonly fieldErrors: Record<string, string[]>

  constructor(status: number, message: string, fieldErrors: Record<string, string[]> = {}) {
    super(message)
    this.status = status
    this.fieldErrors = fieldErrors
  }
}

/** "/pagearr" when Pagearr runs under a path of a reverse proxy, otherwise empty. */
export const urlBase = new URL(document.baseURI).pathname.replace(/\/$/, '')

export const apiUrl = (path: string) => `${urlBase}/api/v1${path}`

export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const response = await fetch(apiUrl(path), {
    credentials: 'same-origin',
    ...init,
    headers: {
      Accept: 'application/json',
      ...(init.body ? { 'Content-Type': 'application/json' } : {}),
      ...init.headers,
    },
  })

  if (!response.ok) {
    const problem = await response.json().catch(() => null)
    throw new ApiError(
      response.status,
      ts(problem?.detail ?? problem?.title ?? `Request failed (${response.status})`),
      Object.fromEntries(
        Object.entries((problem?.errors ?? {}) as Record<string, string[]>).map(
          ([field, messages]) => [field, messages.map(ts)],
        ),
      ),
    )
  }

  return response.status === 204 ? (undefined as T) : ((await response.json()) as T)
}

export const post = <T>(path: string, body?: unknown) =>
  api<T>(path, { method: 'POST', body: body === undefined ? undefined : JSON.stringify(body) })

export const put = <T>(path: string, body: unknown) =>
  api<T>(path, { method: 'PUT', body: JSON.stringify(body) })

export const del = (path: string) => api<void>(path, { method: 'DELETE' })
