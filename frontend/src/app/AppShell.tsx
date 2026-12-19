import { LogOut, Menu, Moon, Sun } from 'lucide-react'
import { useState } from 'react'
import { Link, NavLink, Outlet, useLocation } from 'react-router'
import { LogoMark } from '../components/Logo'
import { useAuthStatus, useLogout } from '../features/auth/useAuth'
import { navigation } from './navigation'
import { useTheme } from './useTheme'
import styles from './AppShell.module.css'

export function AppShell() {
  const { theme, toggle } = useTheme()
  const { data: auth } = useAuthStatus()
  const logout = useLogout()
  const { pathname } = useLocation()
  const [menuOpen, setMenuOpen] = useState(false)

  return (
    <div className={styles.shell}>
      <header className={styles.header}>
        <button
          type="button"
          className={styles.menuButton}
          onClick={() => setMenuOpen((o) => !o)}
          aria-label="Toggle menu"
          aria-expanded={menuOpen}
        >
          <Menu size={22} />
        </button>
        <Link to="/" className={styles.brand}>
          <LogoMark size={32} />
          <span>Pagearr</span>
        </Link>
        <div className={styles.headerActions}>
          <button
            type="button"
            className={styles.iconButton}
            onClick={toggle}
            title={`Switch to ${theme === 'dark' ? 'light' : 'dark'} theme`}
          >
            {theme === 'dark' ? <Sun size={18} /> : <Moon size={18} />}
          </button>
          {auth?.hasUsers !== false && (
            <>
              {auth?.username && <span className={styles.user}>{auth.username}</span>}
              <button
                type="button"
                className={styles.iconButton}
                onClick={() => logout.mutate()}
                title="Sign out"
              >
                <LogOut size={18} />
              </button>
            </>
          )}
        </div>
      </header>

      <nav
        className={`${styles.sidebar} ${menuOpen ? styles.sidebarOpen : ''}`}
        aria-label="Main"
        onClick={() => setMenuOpen(false)}
      >
        {navigation.map((item) => {
          const section = item.children ? '/' + item.to.split('/')[1] : item.to
          const active = pathname === section || pathname.startsWith(section + '/')
          return (
            <div key={item.label} className={`${styles.item} ${active ? styles.itemActive : ''}`}>
              <NavLink
                to={item.to}
                className={`${styles.navItem} ${active ? styles.active : ''} ${active && item.children ? styles.parentActive : ''}`}
              >
                <item.icon size={18} aria-hidden="true" />
                <span>{item.label}</span>
              </NavLink>
              {active &&
                item.children?.map((child) => (
                  <NavLink
                    key={child.to}
                    to={child.to}
                    className={({ isActive }) =>
                      `${styles.navChild} ${isActive ? styles.childActive : ''}`
                    }
                  >
                    {child.label}
                  </NavLink>
                ))}
            </div>
          )
        })}
      </nav>

      <main className={styles.main}>
        <Outlet />
      </main>
    </div>
  )
}
