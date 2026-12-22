import icon from '@resources/LA_ICON.ico?asset'
import { screen } from 'electron'
import { makeAutoObservable } from 'mobx'

import type { WindowManagerMainContext } from '..'
import { AuxWindowState } from '../aux-window/state'
import { BaseAkariWindow } from '../base-akari-window'

class TftWindowSettings {
  enabled = true
  pinned = true
  opacity = 1

  constructor() {
    makeAutoObservable(this)
  }
}

export class AkariTftWindow extends BaseAkariWindow<AuxWindowState, TftWindowSettings> {
  constructor(
    context: WindowManagerMainContext,
    private readonly _clientRunning: () => boolean
  ) {
    const settings = new TftWindowSettings()
    super(context, 'tft-window', new AuxWindowState(), settings, {
      baseWidth: 340,
      baseHeight: 340,
      minWidth: 340,
      minHeight: 340,
      htmlEntry: { path: 'aux-window.html', hash: '/tft' },
      rememberPosition: true,
      rememberSize: true,
      repositionWindowIfInvisible: true,
      settingSchema: { enabled: { default: settings.enabled } },
      browserWindowOptions: {
        title: 'League Akari - TFT',
        icon,
        show: false,
        frame: false,
        fullscreenable: false,
        maximizable: false
      }
    })
  }

  override async onInit() {
    await super.onInit()

    this._mobx.reaction(
      () =>
        this.settings.enabled &&
        this._clientRunning() &&
        this._windowManager.state.isManagerFinishedInit,
      (available) => {
        if (available) this.createWindow()
        else this.close(true)
      },
      { fireImmediately: true }
    )

    this._mobx.reaction(
      () => this.state.ready,
      (ready) => {
        if (ready && this.settings.enabled && this._clientRunning()) this.show(true)
      }
    )

    this._ipc.onCall(this._namespace, 'openMatchmakingSettings', () => {
      this._windowManager.mainWindow.showOrRestore()
      this._ipc.sendEvent(this._namespace, 'open-matchmaking-settings')
    })
  }

  protected override _createWindow() {
    const hasSavedPosition = !!this.state.bounds
    super._createWindow()
    if (!hasSavedPosition && this._window) {
      const { x, y, width } = screen.getDisplayNearestPoint(screen.getCursorScreenPoint()).workArea
      this._window.setPosition(Math.max(x, x + width - this._window.getBounds().width - 16), y + 16)
    }
  }

  protected override getSettingPropKeys() {
    return ['enabled'] as const
  }
}
