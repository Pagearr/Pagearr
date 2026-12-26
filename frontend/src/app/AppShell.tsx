import { useMutation, useQuery } from '@tanstack/react-query'
import { Heart, LogOut, Menu, Moon, RotateCw, Sun, User } from 'lucide-react'
import { useState } from 'react'
import { Link, NavLink, Outlet, useLocation } from 'react-router'
import { api, post } from '../api/client'
import type { HealthCheck, QueueItem } from '../api/types'
import { ConfirmHost } from '../components/Confirm'
import { confirmAction } from '../components/confirmAction'
import { LogoMark } from '../components/Logo'
import { Label } from '../components/Table'
import { useAuthStatus, useLogout } from '../features/auth/useAuth'
import { useBookQueue } from '../features/books/useBooks'
import { HeaderSearch } from './HeaderSearch'
import { navigation, type NavStatus } from './navigation'
import { useTheme } from './useTheme'
import styles from './AppShell.module.css'

export function AppShell() {
  const { theme, toggle } = useTheme()
  const { data: auth } = useAuthStatus()
  const logout = useLogout()
  const { pathname } = useLocation()
  const [menuOpen, setMenuOpen] = useState(false)
  // "Local" and "External" are the bypass identities (local network, reverse proxy): nothing to sign out of.
  const signedIn =
    auth?.hasUsers !== false &&
    auth?.method !== 'external' &&
    auth?.username !== 'Local' &&
    auth?.username !== 'External'

  return (
    <div className={styles.shell}>
      <a href="#main" className={styles.skip}>
        Skip to content
      </a>
      <header className={styles.header}>
        <button
          type="button"
          className={styles.menuButton}
          onClick={() => setMenuOpen((o) => !o)}
          aria-label="Toggle menu"
          aria-expanded={menuOpen}
        >
          <Menu size={18} />
        </button>
        <Link to="/" className={styles.brand}>
          <LogoMark size={26} />
          <span>Pagearr</span>
        </Link>
        <div className={styles.headerActions}>
          <HeaderSearch />
          <a
            className={`${styles.iconButton} ${styles.donate}`}
            href="https://buymeacoffee.com/revdal"
            target="_blank"
            rel="noreferrer"
            title="Donate"
            aria-label="Donate"
          >
            <Heart size={17} />
          </a>
          <button
            type="button"
            className={styles.iconButton}
            onClick={toggle}
            title={`Switch to ${theme === 'dark' ? 'light' : 'dark'} theme`}
          >
            {theme === 'dark' ? <Sun size={18} /> : <Moon size={18} />}
          </button>
          <UserMenu
            username={signedIn ? (auth?.username ?? null) : null}
            canLogout={signedIn}
            onLogout={() => logout.mutate()}
          />
        </div>
      </header>

      <nav
        className={`${styles.sidebar} ${menuOpen ? styles.sidebarOpen : ''}`}
        aria-label="Main"
        onClick={() => setMenuOpen(false)}
      >
        {navigation.map((group) => (
          <div key={group.label ?? 'other'} className={styles.group}>
            {group.label && <div className={styles.groupLabel}>{group.label}</div>}
            {group.items.map((item) => {
              const section = item.children ? '/' + item.to.split('/')[1] : item.to
              const active = pathname === section || pathname.startsWith(section + '/')
              const childActive = item.children?.some((c) => c.to === pathname)
              return (
                <div key={item.label}>
                  <NavLink
                    to={item.to}
                    className={[
                      styles.navItem,
                      active && styles.active,
                      active && !childActive && styles.bar,
                    ]
                      .filter(Boolean)
                      .join(' ')}
                  >
                    <item.icon size={18} aria-hidden="true" />
                    <span>{item.label}</span>
                    {item.status && !(active && item.children) && <NavBadge status={item.status} />}
                  </NavLink>
                  {active &&
                    item.children?.map((child) => (
                      <NavLink
                        key={child.to}
                        to={child.to}
                        className={({ isActive }) =>
                          `${styles.navChild} ${isActive ? `${styles.active} ${styles.bar}` : ''}`
                        }
                      >
                        {child.label}
                        {child.status && <NavBadge status={child.status} />}
                      </NavLink>
                    ))}
                </div>
              )
            })}
          </div>
        ))}
      </nav>

      <main id="main" className={styles.main} tabIndex={-1}>
        <Outlet />
      </main>
      <ConfirmHost />
    </div>
  )
}

/** Sonarr's queue and health counts in the sidebar. */
function NavBadge({ status }: { status: NavStatus }) {
  return status === 'queue' ? <QueueBadge /> : <HealthBadge />
}

function QueueBadge() {
  const books = useBookQueue(15000)
  const podcasts = useQuery({
    queryKey: ['queue'],
    queryFn: () => api<QueueItem[]>('/queue'),
    refetchInterval: 15000,
  })
  const count = (books.data?.length ?? 0) + (podcasts.data?.length ?? 0)
  if (!count) return null
  const attention = books.data?.some((q) =>
    ['failed', 'warning', 'importBlocked'].includes(q.status),
  )
  return (
    <span className={styles.status}>
      <Label kind={attention ? 'warning' : 'primary'}>{count}</Label>
    </span>
  )
}

function HealthBadge() {
  const { data } = useQuery({
    queryKey: ['health'],
    queryFn: () => api<HealthCheck[]>('/health'),
    refetchInterval: 60000,
  })
  if (!data?.length) return null
  return (
    <span className={styles.status}>
      <Label kind={data.some((h) => h.type === 'error') ? 'danger' : 'warning'}>
        {data.length}
      </Label>
    </span>
  )
}

/** Sonarr/Radarr's person menu top right: restart and sign out. */
function UserMenu({
  username,
  canLogout,
  onLogout,
}: {
  username: string | null
  canLogout: boolean
  onLogout: () => void
}) {
  const [open, setOpen] = useState(false)
  const restart = useMutation({ mutationFn: () => post('/system/restart') })
  return (
    <div
      className={styles.userMenu}
      onBlur={(e) => {
        if (!e.currentTarget.contains(e.relatedTarget)) setOpen(false)
      }}
    >
      <button
        type="button"
        className={styles.iconButton}
        onClick={() => setOpen((o) => !o)}
        aria-haspopup="menu"
        aria-expanded={open}
        title={username ?? 'Menu'}
      >
        <User size={18} />
      </button>
      {open && (
        <div className={styles.dropdown} role="menu">
          {username && <div className={styles.dropdownUser}>{username}</div>}
          <button
            type="button"
            role="menuitem"
            disabled={restart.isPending}
            onClick={async () => {
              setOpen(false)
              const ok = await confirmAction({
                title: 'Restart',
                message: 'Are you sure you want to restart Pagearr?',
                confirmLabel: 'Restart',
              })
              if (ok) restart.mutate()
            }}
          >
            <RotateCw size={14} /> Restart
          </button>
          {canLogout && (
            <button
              type="button"
              role="menuitem"
              onClick={() => {
                setOpen(false)
                onLogout()
              }}
            >
              <LogOut size={14} /> Logout
            </button>
          )}
        </div>
      )}
    </div>
  )
}
