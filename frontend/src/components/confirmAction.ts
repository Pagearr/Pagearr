type Request = {
  title: string
  message: string
  confirmLabel: string
  danger?: boolean
}
export type PendingConfirm = Request & { resolve: (ok: boolean) => void }

let show: ((pending: PendingConfirm) => void) | null = null

/** ConfirmHost registers itself here. */
export const setConfirmHost = (host: typeof show) => {
  show = host
}

/** Sonarr's ConfirmModal as a promise: `if (await confirmAction({ ... }))`. */
export const confirmAction = (request: Request) =>
  new Promise<boolean>((resolve) => (show ? show({ ...request, resolve }) : resolve(false)))
