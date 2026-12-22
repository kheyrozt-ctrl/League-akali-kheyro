<template>
  <NRadioGroup
    :aria-label="t('AutoGameflow.tft.mode')"
    :value="store.settings.tftReadyCheckMode"
    @update:value="(value) => shard.setTftReadyCheckMode(value as TftReadyCheckMode)"
    size="small"
  >
    <NRadioButton value="off">{{ t('AutoGameflow.tft.off') }}</NRadioButton>
    <NRadioButton value="notify">{{ t('AutoGameflow.tft.notify') }}</NRadioButton>
    <NRadioButton value="auto">{{ t('AutoGameflow.tft.auto') }}</NRadioButton>
  </NRadioGroup>
</template>

<script setup lang="ts">
import { useInstance } from '@renderer-shared/shards'
import { AutoGameflowRenderer } from '@renderer-shared/shards/auto-gameflow'
import { useAutoGameflowStore } from '@renderer-shared/shards/auto-gameflow/store'
import type { TftReadyCheckMode } from '@shared/types/tft-ready-check'
import { useTranslation } from 'i18next-vue'
import { NRadioButton, NRadioGroup } from 'naive-ui'

const { t } = useTranslation()
const store = useAutoGameflowStore()
const shard = useInstance(AutoGameflowRenderer)
</script>
