import { Search } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router'
import { useQuery } from '@tanstack/react-query'
import { api } from '../api/client'
import type { Book } from '../features/books/bookTypes'
import { bookCoverUrl, booksKey } from '../features/books/useBooks'
import { coverUrl, usePodcasts } from '../features/podcasts/usePodcasts'
import { searchLibrary, type SearchItem } from './searchLibrary'
import styles from './HeaderSearch.module.css'
import { t } from '../i18n'

/** Sonarr's header search: jump to anything in the library, or add it when it is not there. */
export function HeaderSearch() {
  const [open, setOpen] = useState(false)
  const [used, setUsed] = useState(false)
  const [text, setText] = useState('')
  const [selected, setSelected] = useState(0)
  const input = useRef<HTMLInputElement>(null)
  const navigate = useNavigate()
  // Loaded on first focus, so pages that never search do not fetch the whole library.
  const books = useQuery({
    queryKey: [...booksKey, 'all'],
    queryFn: () => api<Book[]>('/book'),
    enabled: used,
  })
  const podcasts = usePodcasts(used)

  useEffect(() => {
    const focus = (e: KeyboardEvent) => {
      const typing = (e.target as HTMLElement).closest?.('input, textarea, select, dialog')
      if (e.key !== 's' || typing || e.ctrlKey || e.metaKey || e.altKey) return
      e.preventDefault()
      input.current?.focus()
    }
    window.addEventListener('keydown', focus)
    return () => window.removeEventListener('keydown', focus)
  }, [])

  const term = text.trim()
  const items: SearchItem[] = [
    ...(books.data ?? []).map((b) => ({
      title: b.title,
      detail: [b.mediaType === 'book' ? t('Book') : t('Audiobook'), b.authorName].join(' · '),
      cover: bookCoverUrl(b.mediaType, b.id, b.added),
      to: `/${b.mediaType}s/${b.id}`,
    })),
    ...(podcasts.data ?? []).map((p) => ({
      title: p.title,
      detail: [t('Podcast'), p.author].filter(Boolean).join(' · '),
      cover: coverUrl(p.id, p.added),
      to: `/podcasts/${p.id}`,
    })),
  ]
  const found = searchLibrary(items, term)
  const addNew = (
    [
      ['books', t('Books')],
      ['audiobooks', t('Audiobooks')],
      ['podcasts', t('Podcasts')],
    ] as const
  ).map(([type, name]) => ({
    label: t('Add “{term}” to {items}', { term, items: name.toLowerCase() }),
    to: `/${type}/add?term=${encodeURIComponent(term)}`,
  }))
  const targets = [...found.map((f) => f.to), ...addNew.map((a) => a.to)]

  const go = (to: string) => {
    setText('')
    setOpen(false)
    input.current?.blur()
    void navigate(to)
  }

  return (
    <div
      className={styles.container}
      onBlur={(e) => {
        if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false)
      }}
    >
      <Search size={14} className={styles.icon} aria-hidden="true" />
      <input
        ref={input}
        type="search"
        role="combobox"
        className={styles.input}
        placeholder={t('Search')}
        aria-label={t('Search library')}
        aria-expanded={open && !!term}
        aria-controls="header-search-results"
        aria-activedescendant={open && term ? `header-search-${selected}` : undefined}
        autoComplete="off"
        value={text}
        onFocus={() => {
          setUsed(true)
          setOpen(true)
        }}
        onChange={(e) => {
          setText(e.target.value)
          setSelected(0)
          setOpen(true)
        }}
        onKeyDown={(e) => {
          if (e.key === 'Escape') {
            setText('')
            input.current?.blur()
          }
          if (!term) return
          if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
            e.preventDefault()
            const step = e.key === 'ArrowDown' ? 1 : -1
            setSelected((s) => (s + step + targets.length) % targets.length)
          }
          if (e.key === 'Enter' && targets[selected]) go(targets[selected])
        }}
      />
      {open && term && (
        <div className={styles.dropdown} id="header-search-results" role="listbox">
          {found.length > 0 && <div className={styles.heading}>{t('Existing')}</div>}
          {found.map((f, i) => (
            <button
              key={f.to}
              id={`header-search-${i}`}
              type="button"
              role="option"
              tabIndex={-1}
              aria-selected={i === selected}
              className={styles.item}
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => go(f.to)}
            >
              <span className={styles.cover} style={{ backgroundImage: `url("${f.cover}")` }} />
              <span className={styles.text}>
                <span>{f.title}</span>
                <small>{f.detail}</small>
              </span>
            </button>
          ))}
          <div className={styles.heading}>{t('Add new')}</div>
          {addNew.map((a, i) => (
            <button
              key={a.to}
              id={`header-search-${found.length + i}`}
              type="button"
              role="option"
              tabIndex={-1}
              aria-selected={found.length + i === selected}
              className={styles.item}
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => go(a.to)}
            >
              <span className={styles.text}>{a.label}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
