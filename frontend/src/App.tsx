import { useEffect, useState } from 'react'

type Status = 'checking' | 'online' | 'offline'

export default function App() {
  const [status, setStatus] = useState<Status>('checking')

  useEffect(() => {
    fetch('/ping')
      .then((response) => setStatus(response.ok ? 'online' : 'offline'))
      .catch(() => setStatus('offline'))
  }, [])

  return (
    <main className="shell">
      <h1>Pagearr</h1>
      <p>Books, audiobooks and podcasts. Early development, nothing is usable yet.</p>
      <p className={`status status-${status}`}>Server: {status}</p>
    </main>
  )
}
