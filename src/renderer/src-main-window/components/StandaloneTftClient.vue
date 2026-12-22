<template>
  <div class="standalone-tft">
    <span class="client-title">{{ t('StandaloneTftClient.running') }}</span>
    <span class="client-mode">{{
      t(`StandaloneTftClient.${agfs.settings.tftReadyCheckMode}`)
    }}</span>
    <div class="client-actions">
      <NButton
        type="primary"
        secondary
        size="small"
        @click="router.push({ name: 'automation', params: { section: 'auto-gameflow' } })"
      >
        {{ t('StandaloneTftClient.settings') }}
      </NButton>
      <NButton v-if="tws.ready" secondary size="small" @click="wm.tftWindow.show()">
        {{ t('TftWindow.show') }}
      </NButton>
    </div>
  </div>
</template>

<script setup lang="ts">
import { useInstance } from '@renderer-shared/shards'
import { useAutoGameflowStore } from '@renderer-shared/shards/auto-gameflow/store'
import { WindowManagerRenderer } from '@renderer-shared/shards/window-manager'
import { useTftWindowStore } from '@renderer-shared/shards/window-manager/store'
import { useTranslation } from 'i18next-vue'
import { NButton } from 'naive-ui'
import { useRouter } from 'vue-router'

const { t } = useTranslation()
const agfs = useAutoGameflowStore()
const tws = useTftWindowStore()
const wm = useInstance(WindowManagerRenderer)
const router = useRouter()
</script>

<style lang="less" scoped>
.standalone-tft {
  display: flex;
  flex-direction: column;
  align-items: flex-start;
  gap: 8px;
}

.client-title {
  font-weight: bold;
}

.client-mode {
  font-size: 13px;
}

.client-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}
</style>
