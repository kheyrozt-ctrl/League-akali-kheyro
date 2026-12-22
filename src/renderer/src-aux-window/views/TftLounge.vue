<template>
  <main class="tft-lounge">
    <section class="match-status">
      <span class="main-text" role="status">{{ statusText }}</span>
      <span v-if="matchSeconds !== null" class="countdown">
        {{ t('TftWindow.confirmWithin', { seconds: matchSeconds.toFixed(1) }) }}
      </span>
      <NFlex justify="center" v-if="readyCheck.canAccept || readyCheck.autoAcceptAt !== null">
        <NButton
          v-if="readyCheck.canAccept"
          size="tiny"
          type="primary"
          secondary
          @click="gameflow.acceptTftMatch()"
        >
          {{ t('Lounge.autoAccept.acceptButton') }}
        </NButton>
        <NButton
          v-if="readyCheck.autoAcceptAt !== null"
          size="tiny"
          secondary
          @click="gameflow.cancelTftAutoAccept()"
        >
          {{ t('Lounge.autoAccept.cancelButton') }}
        </NButton>
      </NFlex>
    </section>
    <NCard size="small">
      <NFlex vertical>
        <TftReadyCheckMode />
        <NFlex justify="space-between" align="center">
          <NButton size="tiny" secondary @click="gameflow.armTftCalibration()">
            {{ calibrationLabel }}
          </NButton>
          <NButton size="tiny" secondary @click="wm.tftWindow.openMatchmakingSettings()">
            {{ t('StandaloneTftClient.settings') }}
          </NButton>
        </NFlex>
      </NFlex>
    </NCard>
  </main>
</template>

<script setup lang="ts">
import TftReadyCheckMode from '@renderer-shared/components/TftReadyCheckMode.vue'
import { useInstance } from '@renderer-shared/shards'
import { AutoGameflowRenderer } from '@renderer-shared/shards/auto-gameflow'
import { useAutoGameflowStore } from '@renderer-shared/shards/auto-gameflow/store'
import { WindowManagerRenderer } from '@renderer-shared/shards/window-manager'
import { useIntervalFn } from '@vueuse/core'
import { useTranslation } from 'i18next-vue'
import { NButton, NCard, NFlex } from 'naive-ui'
import { computed, ref, watch } from 'vue'

const { t } = useTranslation()
const store = useAutoGameflowStore()
const gameflow = useInstance(AutoGameflowRenderer)
const wm = useInstance(WindowManagerRenderer)
const readyCheck = computed(() => store.tftReadyCheck)
const now = ref(Date.now())
const clock = useIntervalFn(
  () => {
    now.value = Date.now()
  },
  100,
  {
    immediate: false,
    immediateCallback: true
  }
)

watch(
  () => readyCheck.value.expiresAt !== null,
  (counting) => (counting ? clock.resume() : clock.pause()),
  { immediate: true }
)

const matchSeconds = computed(() =>
  readyCheck.value.expiresAt === null
    ? null
    : Math.max(0, (readyCheck.value.expiresAt - now.value) / 1000)
)
const statusText = computed(() => {
  const { autoAcceptAt, status } = readyCheck.value
  if (autoAcceptAt !== null && autoAcceptAt > now.value) {
    return t('Lounge.autoAccept.acceptIn', {
      seconds: ((autoAcceptAt - now.value) / 1000).toFixed(1)
    })
  }
  return t(`AutoGameflow.tft.status.${status}`)
})

const calibrationLabel = computed(() => {
  if (readyCheck.value.status === 'calibrationArmed') return t('AutoGameflow.tft.cancelCalibration')
  return t(
    store.tftAcceptConfigured ? 'AutoGameflow.tft.recalibrate' : 'AutoGameflow.tft.calibrate'
  )
})
</script>

<style lang="less" scoped>
.tft-lounge {
  display: flex;
  flex-direction: column;
  height: 100%;
  padding: 12px;
  box-sizing: border-box;
}

.match-status {
  display: flex;
  flex: 1;
  flex-direction: column;
  justify-content: center;
  align-items: center;
  text-align: center;
  gap: 10px;
}

.main-text {
  font-size: 16px;
  font-weight: 600;
}

.countdown {
  font-size: 12px;
  opacity: 0.75;
  font-variant-numeric: tabular-nums;
}

.n-card {
  padding: 6px 0;
}
</style>
