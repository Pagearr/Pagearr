import type { BookMediaType } from '../books/bookTypes'

export const countryCode = (value: string) => value.trim().toLowerCase()

/** Address of one of Apple's public charts. */
export const chartUrl = (country: string, mediaType: BookMediaType, chart: string, size: string) =>
  `https://rss.marketingtools.apple.com/api/v2/${country}/${
    mediaType === 'audiobook'
      ? `audio-books/top/${size}/audio-books`
      : `books/${chart}/${size}/books`
  }.json`
