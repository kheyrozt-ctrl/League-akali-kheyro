import {
  TFT_MAX_ACCEPT_DELAY_SECONDS,
  TftReadyCheckMode,
  TftReadyCheckStatus,
  TftReadyCheckView
} from '@shared/types/tft-ready-check'
import { app, globalShortcut } from 'electron'
import { execFile } from 'node:child_process'
import { join } from 'node:path'
import { promisify } from 'node:util'

import { TFT_READY_CHECK_TIMEOUT, TftLogTail } from './tft-log'

const run = promisify(execFile)
const POLL_INTERVAL = 200
const CAPTURE_SHORTCUT = 'Ctrl+Alt+F8'
const TEMPLATE = /^\d{2,5}\|\d{2,5}\|\d{1,5}\|\d{1,5}\|[A-Za-z0-9+/]{3072}$/

interface PendingMatch {
  at: number
  expires: number
  autoAcceptAt: number
  attempted: boolean
  autoCancelled: boolean
  manualRequested: boolean
}

export class TftReadyCheck {
  private _mode: TftReadyCheckMode = 'off'
  private _status: TftReadyCheckStatus = 'waitingForClient'
  private _monitor?: AbortController
  private _pollTimer?: NodeJS.Timeout
  private _captureTimer?: NodeJS.Timeout
  private _match?: PendingMatch
  private _attempting?: PendingMatch
  private _reminding = false

  constructor(
    private readonly _setView: (view: TftReadyCheckView) => void,
    private readonly _getTemplate: () => string,
    private readonly _getDelay: () => number,
    private readonly _saveTemplate: (template: string) => Promise<void>,
    private readonly _logError: (message: string) => void,
    private readonly _setReminder: (visible: boolean) => void
  ) {}

  setMode(mode: TftReadyCheckMode) {
    if (mode === this._mode) return
    if (this._mode === 'auto' && this._match) this._match.autoCancelled = true
    this._mode = mode
    if (mode === 'off' && this._reminding) {
      this._setReminder(false)
      this._reminding = false
    }
    this._setStatus()
  }

  private _availableMatch() {
    const match = this._match
    return match &&
      !match.attempted &&
      !this._attempting &&
      !this._captureTimer &&
      Date.now() < match.expires &&
      this._getTemplate()
      ? match
      : undefined
  }

  private _setStatus(status = this._status) {
    this._status = status
    const match = this._availableMatch()
    this._setView({
      status,
      expiresAt: this._match?.expires ?? null,
      autoAcceptAt:
        match && this._mode === 'auto' && !match.autoCancelled && !match.manualRequested
          ? match.autoAcceptAt
          : null,
      canAccept: !!match && !match.manualRequested
    })
  }

  setClientRunning(running: boolean) {
    if (!running) {
      this.stop()
      return
    }
    if (this._monitor) return

    if (process.platform !== 'win32' || !process.env.LOCALAPPDATA) {
      this._setStatus('error')
      return
    }

    this._monitor = new AbortController()
    const { signal } = this._monitor
    const tail = new TftLogTail(join(process.env.LOCALAPPDATA, 'TFT', 'Saved', 'Logs', 'TFT.log'))
    const started = Date.now()
    let lastMatch = started
    let hadLog = false
    this._setStatus('waitingForClient')

    const poll = async () => {
      try {
        const events = await tail.read()
        if (signal.aborted) return
        if (!events) {
          this._clearMatch()
          if (!this._captureTimer) this._setStatus('waitingForClient')
          hadLog = false
          return
        }

        if (!hadLog && !this._captureTimer) this._setStatus('waiting')
        hadLog = true
        const now = Date.now()
        for (const event of events) {
          if (event.at < started || event.at > now + 1000) continue
          if (event.type === 'found') {
            if (event.at <= lastMatch || event.at + TFT_READY_CHECK_TIMEOUT <= now) continue
            lastMatch = event.at
            this._clearMatch()
            const delay = this._getDelay()
            const seconds = Number.isFinite(delay)
              ? Math.min(TFT_MAX_ACCEPT_DELAY_SECONDS, delay)
              : 2
            this._match = {
              at: event.at,
              expires: event.at + TFT_READY_CHECK_TIMEOUT,
              autoAcceptAt: event.at + Math.max(450, seconds * 1000),
              attempted: this._captureTimer !== undefined,
              autoCancelled: false,
              manualRequested: false
            }
            this._setStatus(this._captureTimer ? 'calibrationArmed' : 'found')
          } else if (!this._match || event.at >= this._match.at) {
            this._clearMatch()
            if (!this._captureTimer) {
              const status =
                event.type === 'accepted'
                  ? 'accepted'
                  : event.type === 'searching'
                    ? 'searching'
                    : 'waiting'
              this._setStatus(status)
            }
          }
        }

        const match = this._match
        if (!match) return
        if (now >= match.expires) {
          this._clearMatch()
          this._setStatus(this._captureTimer ? 'calibrationArmed' : 'expired')
          return
        }

        if (this._captureTimer || match.attempted) return
        const template = this._getTemplate()
        if (!this._reminding && (this._mode === 'notify' || (this._mode === 'auto' && !template))) {
          this._setStatus(this._mode === 'notify' ? 'found' : 'needsCalibration')
          this._reminding = true
          this._setReminder(true)
        }

        const autoDue = this._mode === 'auto' && !match.autoCancelled && now >= match.autoAcceptAt
        const manual = match.manualRequested
        if (!template || now - match.at < 450 || (!autoDue && !manual)) return

        this._attempting = match
        this._setStatus('accepting')
        try {
          const result = await this._runHelper('accept', match.expires, signal, template)
          if (signal.aborted || this._match !== match) return
          match.manualRequested = false
          if (result === 'posted') {
            match.attempted = true
            this._status = 'clickSent'
          } else if (manual) {
            this._status = 'buttonUnavailable'
          }
        } finally {
          if (this._attempting === match) this._attempting = undefined
          if (!signal.aborted && this._match === match) this._setStatus()
        }
      } catch (error) {
        if (!signal.aborted) {
          this._clearMatch()
          if (hadLog)
            this._logError(
              `Monitoring failed (${(error as NodeJS.ErrnoException).code ?? 'unknown'})`
            )
          if (!this._captureTimer) this._setStatus('error')
          hadLog = false
        }
      } finally {
        if (!signal.aborted) this._pollTimer = setTimeout(poll, POLL_INTERVAL)
      }
    }
    void poll()
  }

  acceptManually() {
    const match = this._availableMatch()
    if (!match || match.manualRequested) return
    match.manualRequested = true
    this._setStatus('accepting')
  }

  cancelAutoAccept() {
    const match = this._availableMatch()
    if (!match || match.manualRequested || this._mode !== 'auto' || match.autoCancelled) return
    match.autoCancelled = true
    this._setStatus('cancelled')
  }

  armCalibration() {
    if (!this._monitor || this._attempting) return
    if (this._captureTimer) {
      this._cancelCalibration()
      this._setStatus('waiting')
      return
    }

    const { signal } = this._monitor
    const registered = globalShortcut.register(CAPTURE_SHORTCUT, () => {
      void this._capture(signal)
    })
    if (!registered) {
      this._setStatus('shortcutUnavailable')
      return
    }

    // Never auto-click the ready check used for calibration.
    if (this._match) this._match.attempted = true
    this._captureTimer = setTimeout(() => {
      this._cancelCalibration()
      this._setStatus('calibrationFailed')
    }, 120_000)
    this._setStatus('calibrationArmed')
  }

  private async _capture(signal: AbortSignal) {
    if (signal.aborted || !this._captureTimer || !this._match) return
    const { expires } = this._match
    this._cancelCalibration()
    try {
      const template = await this._runHelper('capture', expires, signal)
      if (signal.aborted) return
      if (!TEMPLATE.test(template)) {
        this._setStatus('calibrationFailed')
        return
      }
      await this._saveTemplate(template)
      if (!signal.aborted) this._setStatus('calibrated')
    } catch (error) {
      if (signal.aborted) return
      this._logError(`Calibration failed (${(error as NodeJS.ErrnoException).code ?? 'unknown'})`)
      this._setStatus('error')
    }
  }

  private _runHelper(
    command: 'capture' | 'accept',
    expires: number,
    signal: AbortSignal,
    template?: string
  ) {
    const dir = app.isPackaged ? process.resourcesPath : join(app.getAppPath(), 'out')
    return run(
      join(dir, 'tft-ready-check.exe'),
      [command, String(expires), ...(template ? [template] : [])],
      { signal, windowsHide: true, timeout: 1650, maxBuffer: 8 * 1024 }
    ).then(({ stdout }) => stdout.trim())
  }

  private _cancelCalibration() {
    if (!this._captureTimer) return
    clearTimeout(this._captureTimer)
    this._captureTimer = undefined
    globalShortcut.unregister(CAPTURE_SHORTCUT)
  }

  private _clearMatch() {
    this._match = undefined
    if (this._reminding) {
      this._reminding = false
      this._setReminder(false)
    }
  }

  stop() {
    this._monitor?.abort()
    this._monitor = undefined
    clearTimeout(this._pollTimer)
    this._pollTimer = undefined
    this._cancelCalibration()
    this._clearMatch()
    this._attempting = undefined
    this._setStatus('waitingForClient')
  }
}
