// The Pagearr mark: a folded page shaped as a P. Same artwork as Logo/Pagearr.svg.
export function LogoMark({ size = 32 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 64 64" aria-hidden="true">
      <defs>
        <linearGradient id="pagearr-mark" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stopColor="#9b6cf6" />
          <stop offset="1" stopColor="#5b21b6" />
        </linearGradient>
      </defs>
      <circle cx="32" cy="32" r="32" fill="url(#pagearr-mark)" />
      <path
        fill="#fff"
        fillRule="evenodd"
        d="M19 13H35L45 23V30A12 12 0 0 1 33 42H27V51H19ZM27 26H32A5 5 0 0 1 32 36H27Z"
      />
      <path fill="#d9cbff" d="M35 13V23H45Z" />
      <path fill="#5b21b6" opacity=".35" d="M35 23H45L43 25H35Z" />
    </svg>
  )
}
