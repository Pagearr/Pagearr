import { t } from '../../i18n'

export function formatUptime(start: Date, now: Date) {
  const minutes = Math.max(0, Math.floor((now.getTime() - start.getTime()) / 60_000))
  const days = Math.floor(minutes / 1440)
  const hours = Math.floor((minutes % 1440) / 60)
  const mins = minutes % 60
  return [
    days && t('{d}d', { d: days }),
    (days || hours) && t('{h}h', { h: hours }),
    t('{m}m', { m: mins }),
  ]
    .filter(Boolean)
    .join(' ')
}
