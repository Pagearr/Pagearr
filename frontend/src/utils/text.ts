import { language } from '../i18n'

/** Descriptions from metadata sources contain Markdown and link lists; show readable plain text. */
export function plainText(value: string | null | undefined): string {
  if (!value) return ''
  return value
    .replaceAll('\r', '')
    .replace(/^\s*\[[^\]]+\]:\s*\S+.*$/gm, '')
    .replace(/!?\[([^\]]*)\](?:\([^)]*\)|\[[^\]]*\])/g, '$1')
    .replace(/^\s*(?:[-*_]\s*){3,}$/gm, '')
    .replace(/^#{1,6}\s+/gm, '')
    .replace(/(\*\*|__)(?=\S)(.*?\S)\1/g, '$2')
    .replace(/(?<![\w*])\*(?=\S)([^*\n]*\S)\*(?![\w*])/g, '$1')
    .replace(/(?<!\w)_(?=\S)([^_\n]*\S)_(?!\w)/g, '$1')
    .replace(/\n{3,}/g, '\n\n')
    .trim()
}

/** "eng", "nor" or "en" as a readable name; the code itself when it is unknown. */
export function languageName(code: string | null | undefined): string | null {
  if (!code) return null
  try {
    return new Intl.DisplayNames([language], { type: 'language' }).of(code) ?? code
  } catch {
    return code
  }
}
