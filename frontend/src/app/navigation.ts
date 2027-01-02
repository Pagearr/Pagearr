import type { LucideIcon } from 'lucide-react'
import {
  Ban,
  BookOpen,
  CalendarDays,
  Cog,
  Download,
  Headphones,
  History,
  Library,
  Monitor,
  Podcast,
  TriangleAlert,
  Users,
} from 'lucide-react'
import { t } from '../i18n'

/** Live count shown beside a menu item. */
export type NavStatus = 'queue' | 'health'

export type NavItem = {
  label: string
  to: string
  icon: LucideIcon
  status?: NavStatus
  children?: { label: string; to: string; status?: NavStatus }[]
}

/** Grouped like Sonarr v5's sidebar. */
export const navigation: { label?: string; items: NavItem[] }[] = [
  {
    label: t('Media'),
    items: [
      {
        label: t('Books'),
        to: '/books',
        icon: BookOpen,
        children: [
          { label: t('Add New'), to: '/books/add' },
          { label: t('Library Import'), to: '/books/import' },
        ],
      },
      {
        label: t('Audiobooks'),
        to: '/audiobooks',
        icon: Headphones,
        children: [
          { label: t('Add New'), to: '/audiobooks/add' },
          { label: t('Library Import'), to: '/audiobooks/import' },
        ],
      },
      {
        label: t('Podcasts'),
        to: '/podcasts',
        icon: Podcast,
        children: [{ label: t('Add New'), to: '/podcasts/add' }],
      },
      { label: t('Authors'), to: '/authors', icon: Users },
      { label: t('Series'), to: '/series', icon: Library },
      { label: t('Calendar'), to: '/calendar', icon: CalendarDays },
      {
        label: t('Wanted'),
        to: '/wanted/missing',
        icon: TriangleAlert,
        children: [
          { label: t('Missing'), to: '/wanted/missing' },
          { label: t('Cutoff Unmet'), to: '/wanted/cutoffunmet' },
        ],
      },
    ],
  },
  {
    label: t('Activity'),
    items: [
      { label: t('Queue'), to: '/activity/queue', icon: Download, status: 'queue' },
      { label: t('History'), to: '/activity/history', icon: History },
      { label: t('Blocklist'), to: '/activity/blocklist', icon: Ban },
    ],
  },
  {
    items: [
      {
        label: t('Settings'),
        to: '/settings',
        icon: Cog,
        children: [
          { label: t('Media Management'), to: '/settings/mediamanagement' },
          { label: t('Profiles'), to: '/settings/profiles' },
          { label: t('Custom Formats'), to: '/settings/customformats' },
          { label: t('Metadata'), to: '/settings/metadata' },
          { label: t('Indexers'), to: '/settings/indexers' },
          { label: t('Download Clients'), to: '/settings/downloadclients' },
          { label: t('Import Lists'), to: '/settings/importlists' },
          { label: t('Connect'), to: '/settings/connect' },
          { label: t('Tags'), to: '/settings/tags' },
          { label: t('General'), to: '/settings/general' },
          { label: t('UI'), to: '/settings/ui' },
        ],
      },
      {
        label: t('System'),
        to: '/system/status',
        icon: Monitor,
        status: 'health',
        children: [
          { label: t('Status'), to: '/system/status', status: 'health' },
          { label: t('Statistics'), to: '/system/statistics' },
          { label: t('Tasks'), to: '/system/tasks' },
          { label: t('Backup'), to: '/system/backup' },
          { label: t('Updates'), to: '/system/updates' },
          { label: t('Events'), to: '/system/events' },
          { label: t('Logs'), to: '/system/logs' },
        ],
      },
    ],
  },
]
