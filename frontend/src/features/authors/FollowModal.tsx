import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { post } from '../../api/client'
import { Alert } from '../../components/Alert'
import { Button } from '../../components/Button'
import { FormGroup, SelectInput, TextInput } from '../../components/Form'
import { Modal } from '../../components/Modal'
import { TagInput } from '../../components/TagInput'
import type { BookMediaType } from '../books/bookTypes'
import { mediaLabels } from '../books/bookUtils'
import { booksKey, useBookProfiles, useBookRootFolders } from '../books/useBooks'
import { chartUrl, countryCode } from './charts'
import { followsKey, type Follow } from './useFollows'
import { t } from '../../i18n'

export function FollowModal({
  kind,
  foreignId: initialForeignId = '',
  name: initialName = '',
  initialMediaType,
  onClose,
}: {
  kind: Follow['kind']
  foreignId?: string
  name?: string
  initialMediaType: BookMediaType
  onClose: () => void
}) {
  const isList = kind === 'list'
  const [address, setForeignId] = useState(initialForeignId)
  const [source, setSource] = useState<'apple' | 'openlibrary' | 'hardcover'>('apple')
  const [country, setCountry] = useState('us')
  const [chart, setChart] = useState('top-paid')
  const [size, setSize] = useState('10')
  const [name, setName] = useState(initialName)
  const [mediaType, setMediaType] = useState(initialMediaType)
  const [newOnly, setNewOnly] = useState(!isList)
  const [folder, setFolder] = useState<number | ''>('')
  const [profile, setProfile] = useState<number | ''>('')
  const [tags, setTags] = useState('')
  const folders = useBookRootFolders(mediaType)
  const profiles = useBookProfiles(mediaType)
  const client = useQueryClient()
  const isChart = isList && source === 'apple'
  const foreignId = isChart ? chartUrl(countryCode(country), mediaType, chart, size) : address
  const rootFolderId = folder || folders.data?.[0]?.id
  const qualityProfileId = profile || profiles.data?.[0]?.id

  const follow = useMutation({
    mutationFn: () =>
      post<Follow>('/follow', {
        kind,
        foreignId,
        name,
        mediaType,
        rootFolderId,
        qualityProfileId,
        newOnly,
        tags,
      }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: followsKey })
      void client.invalidateQueries({ queryKey: booksKey })
      onClose()
    },
  })

  return (
    <Modal
      title={isList ? t('Add Import List') : t('Follow {name}', { name })}
      onClose={onClose}
      footer={
        <>
          <Button onClick={onClose}>{t('Cancel')}</Button>
          <Button
            variant="primary"
            busy={follow.isPending}
            disabled={
              !rootFolderId ||
              !qualityProfileId ||
              !name.trim() ||
              !foreignId.trim() ||
              (isChart && !/^[a-z]{2}$/.test(countryCode(country)))
            }
            onClick={() => follow.mutate()}
          >
            {isList ? t('Add') : t('Follow')}
          </Button>
        </>
      }
    >
      {follow.error && <Alert kind="danger">{follow.error.message}</Alert>}
      {folders.data?.length === 0 && (
        <Alert kind="warning">
          {t('Add a root folder for {items} under Settings → Media Management first.', {
            items: mediaLabels[mediaType].plural.toLowerCase(),
          })}
        </Alert>
      )}
      {isList && (
        <>
          <FormGroup label={t('Name')}>
            {(id) => <TextInput id={id} value={name} onChange={(e) => setName(e.target.value)} />}
          </FormGroup>
          <FormGroup label={t('Source')}>
            {(id) => (
              <SelectInput
                id={id}
                value={source}
                onChange={(e) => setSource(e.target.value as typeof source)}
              >
                <option value="apple">{t('Apple Books chart')}</option>
                <option value="openlibrary">{t('Open Library reading list')}</option>
                <option value="hardcover">{t('Hardcover list')}</option>
              </SelectInput>
            )}
          </FormGroup>
        </>
      )}
      {isChart && (
        <>
          <FormGroup
            label={t('Country')}
            help={t('Two-letter code of the store, such as us, gb or no.')}
          >
            {(id) => (
              <TextInput
                id={id}
                value={country}
                maxLength={2}
                onChange={(e) => setCountry(e.target.value)}
              />
            )}
          </FormGroup>
          {mediaType === 'book' && (
            <FormGroup label={t('Chart')}>
              {(id) => (
                <SelectInput id={id} value={chart} onChange={(e) => setChart(e.target.value)}>
                  <option value="top-paid">{t('Top Paid')}</option>
                  <option value="top-free">{t('Top Free')}</option>
                </SelectInput>
              )}
            </FormGroup>
          )}
          <FormGroup label={t('Books on the Chart')}>
            {(id) => (
              <SelectInput id={id} value={size} onChange={(e) => setSize(e.target.value)}>
                <option>10</option>
                <option>25</option>
                <option>50</option>
              </SelectInput>
            )}
          </FormGroup>
        </>
      )}
      {isList && !isChart && (
        <>
          <FormGroup
            label={t('Address')}
            help={
              source === 'hardcover'
                ? t(
                    'A public list, such as https://hardcover.app/@name/lists/favorites. Needs Hardcover under Settings > Metadata.',
                  )
                : t(
                    'A public Open Library reading log or list, such as https://openlibrary.org/people/name/books/want-to-read',
                  )
            }
          >
            {(id) => (
              <TextInput
                id={id}
                type="url"
                value={address}
                onChange={(e) => setForeignId(e.target.value)}
              />
            )}
          </FormGroup>
        </>
      )}
      <FormGroup label={t('Media Type')}>
        {(id) => (
          <SelectInput
            id={id}
            value={mediaType}
            onChange={(e) => {
              setMediaType(e.target.value as BookMediaType)
              setFolder('')
              setProfile('')
            }}
          >
            <option value="book">{t('Books')}</option>
            <option value="audiobook">{t('Audiobooks')}</option>
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup
        label={t('Monitor')}
        help={
          isList
            ? newOnly
              ? t('Books put on the list from now on are added and searched for.')
              : t('Every book on the list is added and searched for right away.')
            : newOnly
              ? t('Books that are published from now on are added and searched for.')
              : t('Every known book is added and searched for right away.')
        }
      >
        {(id) => (
          <SelectInput
            id={id}
            value={newOnly ? 'new' : 'all'}
            onChange={(e) => setNewOnly(e.target.value === 'new')}
          >
            <option value="new">{t('New Books')}</option>
            <option value="all">{t('All Books')}</option>
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label={t('Root Folder')}>
        {(id) => (
          <SelectInput
            id={id}
            value={rootFolderId ?? ''}
            onChange={(e) => setFolder(Number(e.target.value))}
          >
            {folders.data?.map((f) => (
              <option key={f.id} value={f.id}>
                {f.path}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <FormGroup label={t('Quality Profile')}>
        {(id) => (
          <SelectInput
            id={id}
            value={qualityProfileId ?? ''}
            onChange={(e) => setProfile(Number(e.target.value))}
          >
            {profiles.data?.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </SelectInput>
        )}
      </FormGroup>
      <TagInput value={tags} onChange={setTags} help={t('Given to the books that are added.')} />
    </Modal>
  )
}
