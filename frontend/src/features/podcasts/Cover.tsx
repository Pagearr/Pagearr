import { Podcast as PodcastIcon } from 'lucide-react'
import { useState } from 'react'
import styles from './Podcasts.module.css'

/** Locally cached cover art with a neutral placeholder when there is none. */
export function Cover({ src, title, size }: { src: string | null; title: string; size: number }) {
  const [failed, setFailed] = useState(false)
  return (
    <div className={styles.cover} style={{ width: size, height: size }}>
      {src && !failed ? (
        <img src={src} alt={title} loading="lazy" onError={() => setFailed(true)} />
      ) : (
        <PodcastIcon size={size / 3} aria-label={title} />
      )}
    </div>
  )
}
