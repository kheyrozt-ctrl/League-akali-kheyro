import { open } from 'node:fs/promises'

const LOG_BATCH_SIZE = 128 * 1024
export const TFT_READY_CHECK_TIMEOUT = 9_000

const lobbyMessage =
  /^\[(\d{4})\.(\d{2})\.(\d{2})-(\d{2})\.(\d{2})\.(\d{2}):(\d{3})\]\[\s*\d+\]TFT: \[Standalone\] TFTLobbySubsystem_\d+: (.*)$/

export interface TftLobbyEvent {
  at: number
  type: 'searching' | 'found' | 'accepted' | 'closed'
}

export function parseTftLobbyEvent(line: string): TftLobbyEvent | undefined {
  const message = lobbyMessage.exec(line)
  if (!message) return undefined

  const [, year, month, day, hour, minute, second, millis, body] = message
  const at = Date.UTC(+year, +month - 1, +day, +hour, +minute, +second, +millis)

  if (body === 'Match found, showing AFK Check Modal') return { at, type: 'found' }
  if (body === 'Accepted match') return { at, type: 'accepted' }
  if (body === 'Player started matchmaking') return { at, type: 'searching' }
  if (
    body === 'Player exited matchmaking' ||
    body === 'Leaving lobby and resetting all subsystem state.' ||
    body.startsWith('Party Member declined AFK Check.')
  ) {
    return { at, type: 'closed' }
  }
  return undefined
}

export class TftLogTail {
  private _identity: string | undefined
  private _offset = 0
  private _partial = Buffer.alloc(0)
  private _skipFirstLine = false
  private _initialized = false

  constructor(private readonly _path: string) {}

  async read(): Promise<TftLobbyEvent[] | undefined> {
    const file = await open(this._path, 'r').catch((error: NodeJS.ErrnoException) => {
      if (error.code !== 'ENOENT') throw error
    })
    if (!file) {
      this._initialized = true
      this._identity = undefined
      return
    }

    try {
      const { ino, birthtimeMs, size } = await file.stat()
      const identity = `${ino}:${birthtimeMs}`
      if (!this._initialized || this._identity !== identity || size < this._offset) {
        this._offset = this._initialized ? Math.max(0, size - LOG_BATCH_SIZE) : size
        this._skipFirstLine = this._offset > 0
        if (this._skipFirstLine) {
          const previous = Buffer.alloc(1)
          await file.read(previous, 0, 1, this._offset - 1)
          this._skipFirstLine = previous[0] !== 10
        }
        this._partial = Buffer.alloc(0)
        this._identity = identity
        this._initialized = true
      }

      if (size - this._offset > LOG_BATCH_SIZE) {
        this._offset = size - LOG_BATCH_SIZE
        this._partial = Buffer.alloc(0)
        this._skipFirstLine = true
      }

      const bytesToRead = size - this._offset
      if (bytesToRead <= 0) return []

      const chunk = Buffer.alloc(bytesToRead)
      const { bytesRead } = await file.read(chunk, 0, bytesToRead, this._offset)
      this._offset += bytesRead
      const data = Buffer.concat([this._partial, chunk.subarray(0, bytesRead)])
      const lastNewline = data.lastIndexOf(10)

      if (lastNewline === -1) {
        this._partial = data.length <= LOG_BATCH_SIZE ? data : Buffer.alloc(0)
        this._skipFirstLine ||= data.length > LOG_BATCH_SIZE
        return []
      }

      this._partial = Buffer.from(data.subarray(lastNewline + 1))
      const lines = data
        .subarray(0, lastNewline + 1)
        .toString('utf8')
        .split(/\r?\n/)
      if (this._skipFirstLine) lines.shift()
      this._skipFirstLine = false
      return lines.flatMap((line) => parseTftLobbyEvent(line) ?? [])
    } finally {
      await file.close()
    }
  }
}
