// Provisional mark (concept A, "page into sound"); replaced when the final logo is chosen.
export function LogoMark({ size = 32 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 64 64" aria-hidden="true">
      <defs>
        <linearGradient id="pagearr-mark" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#8b5cf6" />
          <stop offset="1" stopColor="#5b21b6" />
        </linearGradient>
      </defs>
      <rect width="64" height="64" rx="14" fill="url(#pagearr-mark)" />
      <path d="M12 19c6-3 13-3 19 1v27c-6-4-13-4-19-1z" fill="#fff" />
      <g fill="none" stroke="#fff" strokeWidth="4" strokeLinecap="round">
        <path d="M36 25a9 9 0 0 1 0 14" />
        <path d="M42 20a16 16 0 0 1 0 24" opacity=".85" />
        <path d="M48 15a23 23 0 0 1 0 34" opacity=".6" />
      </g>
    </svg>
  )
}
