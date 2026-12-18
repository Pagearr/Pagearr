import { BookOpen, Headphones } from 'lucide-react'
import { useState } from 'react'
import type { BookMediaType } from './bookTypes'
import styles from './Books.module.css'

/** Cover art (cached local or remote provider URL) with a neutral placeholder. */
export function BookCover({
  src,
  title,
  size,
  mediaType,
  remote,
}: {
  src: string | null
  title: string
  size: number
  mediaType: BookMediaType
  remote?: boolean
}) {
  const [failed, setFailed] = useState(false)
  const Icon = mediaType === 'audiobook' ? Headphones : BookOpen
  return (
    <div className={styles.cover} style={{ width: size, height: size * 1.5 }}>
      {src && !failed ? (
        <img
          src={src}
          alt={title}
          loading="lazy"
          referrerPolicy={remote ? 'no-referrer' : undefined}
          onError={() => setFailed(true)}
        />
      ) : (
        <Icon size={size / 3} aria-label={title} />
      )}
    </div>
  )
}
