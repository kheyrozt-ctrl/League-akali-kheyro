export type TftReadyCheckMode = 'off' | 'notify' | 'auto'

export const TFT_MAX_ACCEPT_DELAY_SECONDS = 5

export type TftReadyCheckStatus =
  | 'off'
  | 'waitingForClient'
  | 'waiting'
  | 'searching'
  | 'found'
  | 'accepting'
  | 'buttonUnavailable'
  | 'cancelled'
  | 'calibrationArmed'
  | 'calibrationFailed'
  | 'calibrated'
  | 'shortcutUnavailable'
  | 'clickSent'
  | 'confirmationMissing'
  | 'accepted'
  | 'expired'
  | 'error'

export interface TftReadyCheckView {
  status: TftReadyCheckStatus
  expiresAt: number | null
  autoAcceptAt: number | null
  canAccept: boolean
}
