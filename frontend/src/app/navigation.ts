import type { LucideIcon } from 'lucide-react'
import {
  Ban,
  BookOpen,
  CalendarDays,
  Cog,
  Download,
  Headphones,
  History,
  Monitor,
  Podcast,
  TriangleAlert,
  Users,
} from 'lucide-react'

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
    label: 'Media',
    items: [
      {
        label: 'Books',
        to: '/books',
        icon: BookOpen,
        children: [
          { label: 'Add New', to: '/books/add' },
          { label: 'Library Import', to: '/books/import' },
        ],
      },
      {
        label: 'Audiobooks',
        to: '/audiobooks',
        icon: Headphones,
        children: [
          { label: 'Add New', to: '/audiobooks/add' },
          { label: 'Library Import', to: '/audiobooks/import' },
        ],
      },
      {
        label: 'Podcasts',
        to: '/podcasts',
        icon: Podcast,
        children: [{ label: 'Add New', to: '/podcasts/add' }],
      },
      { label: 'Authors', to: '/authors', icon: Users },
      { label: 'Calendar', to: '/calendar', icon: CalendarDays },
      {
        label: 'Wanted',
        to: '/wanted/missing',
        icon: TriangleAlert,
        children: [
          { label: 'Missing', to: '/wanted/missing' },
          { label: 'Cutoff Unmet', to: '/wanted/cutoffunmet' },
        ],
      },
    ],
  },
  {
    label: 'Activity',
    items: [
      { label: 'Queue', to: '/activity/queue', icon: Download, status: 'queue' },
      { label: 'History', to: '/activity/history', icon: History },
      { label: 'Blocklist', to: '/activity/blocklist', icon: Ban },
    ],
  },
  {
    items: [
      {
        label: 'Settings',
        to: '/settings',
        icon: Cog,
        children: [
          { label: 'Media Management', to: '/settings/mediamanagement' },
          { label: 'Profiles', to: '/settings/profiles' },
          { label: 'Custom Formats', to: '/settings/customformats' },
          { label: 'Metadata', to: '/settings/metadata' },
          { label: 'Indexers', to: '/settings/indexers' },
          { label: 'Download Clients', to: '/settings/downloadclients' },
          { label: 'Import Lists', to: '/settings/importlists' },
          { label: 'Connect', to: '/settings/connect' },
          { label: 'Tags', to: '/settings/tags' },
          { label: 'General', to: '/settings/general' },
          { label: 'UI', to: '/settings/ui' },
        ],
      },
      {
        label: 'System',
        to: '/system/status',
        icon: Monitor,
        status: 'health',
        children: [
          { label: 'Status', to: '/system/status', status: 'health' },
          { label: 'Statistics', to: '/system/statistics' },
          { label: 'Tasks', to: '/system/tasks' },
          { label: 'Backup', to: '/system/backup' },
          { label: 'Updates', to: '/system/updates' },
          { label: 'Events', to: '/system/events' },
          { label: 'Logs', to: '/system/logs' },
        ],
      },
    ],
  },
]
