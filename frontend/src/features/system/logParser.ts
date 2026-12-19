export type LogEntry = {
  time: string
  level: string
  component: string
  message: string
  /** Continuation lines (stack traces), indented by the file logger. */
  details: string
}

export const levelOrder = ['Trace', 'Debug', 'Info', 'Warn', 'Error', 'Fatal']

/** Parses "time|level|component|message" lines; indented lines belong to the entry above. Newest first. */
export function parseLog(text: string): LogEntry[] {
  const entries: LogEntry[] = []
  for (const line of text.split(/\r?\n/)) {
    if (!line) continue
    const parts = line.split('|')
    if (parts.length >= 4 && !line.startsWith(' ')) {
      entries.push({
        time: parts[0],
        level: parts[1],
        component: parts[2],
        message: parts.slice(3).join('|'),
        details: '',
      })
    } else if (entries.length) {
      const last = entries[entries.length - 1]
      last.details += (last.details ? '\n' : '') + line.replace(/^ {4}/, '')
    }
  }
  return entries.reverse()
}

export function atLeast(level: string, minimum: string): boolean {
  return levelOrder.indexOf(level) >= levelOrder.indexOf(minimum)
}
