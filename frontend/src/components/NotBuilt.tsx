import { Construction } from 'lucide-react'
import { EmptyState } from './EmptyState'
import { Page } from './Page'
import { t } from '../i18n'

/** A page that is on the roadmap but not implemented yet. Says so plainly instead of showing a fake UI. */
export function NotBuilt({ title, description }: { title: string; description: string }) {
  return (
    <Page title={title}>
      <EmptyState icon={<Construction size={28} />} title={t('Not available yet')}>
        <p>{description}</p>
      </EmptyState>
    </Page>
  )
}
