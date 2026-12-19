import type { LucideIcon } from 'lucide-react'
import {
  Activity,
  BookOpen,
  CalendarDays,
  Cog,
  Headphones,
  Monitor,
  Podcast,
  TriangleAlert,
  Users,
} from 'lucide-react'

export type NavItem = {
  label: string
  to: string
  icon: LucideIcon
  children?: { label: string; to: string }[]
}

export const navigation: NavItem[] = [
  { label: 'Books', to: '/books', icon: BookOpen },
  { label: 'Audiobooks', to: '/audiobooks', icon: Headphones },
  { label: 'Authors', to: '/authors', icon: Users },
  { label: 'Podcasts', to: '/podcasts', icon: Podcast },
  { label: 'Calendar', to: '/calendar', icon: CalendarDays },
  {
    label: 'Activity',
    to: '/activity/queue',
    icon: Activity,
    children: [
      { label: 'Queue', to: '/activity/queue' },
      { label: 'History', to: '/activity/history' },
      { label: 'Blocklist', to: '/activity/blocklist' },
    ],
  },
  {
    label: 'Wanted',
    to: '/wanted/missing',
    icon: TriangleAlert,
    children: [
      { label: 'Missing', to: '/wanted/missing' },
      { label: 'Cutoff Unmet', to: '/wanted/cutoffunmet' },
    ],
  },
  {
    label: 'Settings',
    to: '/settings',
    icon: Cog,
    children: [
      { label: 'Media Management', to: '/settings/mediamanagement' },
      { label: 'Profiles', to: '/settings/profiles' },
      { label: 'Metadata', to: '/settings/metadata' },
      { label: 'Indexers', to: '/settings/indexers' },
      { label: 'Download Clients', to: '/settings/downloadclients' },
      { label: 'Connect', to: '/settings/connect' },
      { label: 'General', to: '/settings/general' },
      { label: 'UI', to: '/settings/ui' },
    ],
  },
  {
    label: 'System',
    to: '/system/status',
    icon: Monitor,
    children: [
      { label: 'Status', to: '/system/status' },
      { label: 'Tasks', to: '/system/tasks' },
      { label: 'Backup', to: '/system/backup' },
      { label: 'Updates', to: '/system/updates' },
      { label: 'Events', to: '/system/events' },
      { label: 'Logs', to: '/system/logs' },
    ],
  },
]
