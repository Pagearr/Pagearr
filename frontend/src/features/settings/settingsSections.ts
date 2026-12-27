import { t } from '../../i18n'

export const settingsSections = [
  {
    to: 'mediamanagement',
    title: t('Media Management'),
    text: t('Root folders and free space rules.'),
    ready: true,
  },
  {
    to: 'profiles',
    title: t('Profiles'),
    text: t('Format preferences and upgrades for books and audiobooks.'),
    ready: true,
  },
  {
    to: 'customformats',
    title: t('Custom Formats'),
    text: t('Recognize releases and score them in quality profiles.'),
    ready: true,
  },
  {
    to: 'metadata',
    title: t('Metadata'),
    text: t('Where book and audiobook details come from (Open Library).'),
    ready: true,
  },
  {
    to: 'indexers',
    title: t('Indexers'),
    text: t('Prowlarr, Newznab and Torznab indexers.'),
    ready: true,
  },
  {
    to: 'downloadclients',
    title: t('Download Clients'),
    text: t('qBittorrent, SABnzbd and other download clients.'),
    ready: true,
  },
  {
    to: 'importlists',
    title: t('Import Lists'),
    text: t('Add books from Open Library reading lists.'),
    ready: true,
  },
  {
    to: 'connect',
    title: t('Connect'),
    text: t('Discord, Telegram and webhook notifications.'),
    ready: true,
  },
  { to: 'tags', title: t('Tags'), text: t('All tags and what uses them.'), ready: true },
  {
    to: 'general',
    title: t('General'),
    text: t('Security, API key and host settings.'),
    ready: true,
  },
  { to: 'ui', title: t('UI'), text: t('Theme, dates and display preferences.'), ready: true },
]
