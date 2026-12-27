import { loadUiPrefs } from './uiPrefs'
import { language, t, tn } from '../i18n'

const decimal = (value: number, digits: number) =>
  value.toLocaleString(language, {
    minimumFractionDigits: digits,
    maximumFractionDigits: digits,
    useGrouping: false,
  })

export function formatBytes(bytes: number | null | undefined): string {
  if (bytes == null) return '-'
  const units = ['B', 'KB', 'MB', 'GB', 'TB']
  let value = bytes
  let unit = 0
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024
    unit++
  }
  return `${decimal(value, unit === 0 ? 0 : 1)} ${units[unit]}`
}

const pad = (n: number) => String(n).padStart(2, '0')

export function formatDate(value: string | null | undefined): string {
  if (!value) return '-'
  const d = new Date(value)
  const [day, month, year] = [pad(d.getDate()), pad(d.getMonth() + 1), d.getFullYear()]
  switch (loadUiPrefs().shortDate) {
    case 'DD/MM/YYYY':
      return `${day}/${month}/${year}`
    case 'MM/DD/YYYY':
      return `${month}/${day}/${year}`
    case 'YYYY-MM-DD':
      return `${year}-${month}-${day}`
    default:
      return d.toLocaleDateString()
  }
}

export function formatTime(value: string): string {
  const d = new Date(value)
  const format = loadUiPrefs().timeFormat
  if (format === 'locale') return d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
  return d.toLocaleTimeString(format === '24' ? 'en-GB' : 'en-US', {
    hour: '2-digit',
    minute: '2-digit',
    hour12: format === '12',
  })
}

export function formatDateTime(value: string | null | undefined): string {
  return value ? `${formatDate(value)}, ${formatTime(value)}` : '-'
}

export function formatDuration(seconds: number | null | undefined): string {
  if (!seconds) return '-'
  const h = Math.floor(seconds / 3600)
  const m = Math.floor((seconds % 3600) / 60)
  return h > 0 ? t('{h}h {m}m', { h, m }) : t('{m}m', { m })
}

export function formatInterval(minutes: number): string {
  if (minutes === 0) return t('Disabled')
  if (minutes % 1440 === 0) return tn('{count} day', '{count} days', minutes / 1440)
  if (minutes % 60 === 0) return tn('{count} hour', '{count} hours', minutes / 60)
  return tn('{count} minute', '{count} minutes', minutes)
}

/** Download speed, e.g. "1.2 MB/s". */
export function formatSpeed(bytesPerSecond: number | null | undefined): string {
  return bytesPerSecond ? `${formatBytes(bytesPerSecond)}/s` : '-'
}

/** Time left like Sonarr's queue: 1d 02:03:04, 02:03:04, 03:04. */
export function formatTimeLeft(seconds: number | null | undefined): string {
  if (!seconds || seconds < 0) return '-'
  const d = Math.floor(seconds / 86400)
  const h = Math.floor((seconds % 86400) / 3600)
  const m = Math.floor((seconds % 3600) / 60)
  const s = Math.floor(seconds % 60)
  const pad = (n: number) => String(n).padStart(2, '0')
  const clock = h > 0 || d > 0 ? `${pad(h)}:${pad(m)}:${pad(s)}` : `${pad(m)}:${pad(s)}`
  return d > 0 ? `${d}d ${clock}` : clock
}
