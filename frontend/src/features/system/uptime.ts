export function formatUptime(start: Date, now: Date) {
  const minutes = Math.max(0, Math.floor((now.getTime() - start.getTime()) / 60_000))
  const days = Math.floor(minutes / 1440)
  const hours = Math.floor((minutes % 1440) / 60)
  const mins = minutes % 60
  return [days && `${days}d`, (days || hours) && `${hours}h`, `${mins}m`].filter(Boolean).join(' ')
}
