<template>
  <div id="aux-window-frame">
    <SetupInAppScope />
    <AuxWindowTitleBar :tft="route.name === 'tft-lounge'" />
    <div class="content">
      <RouterView v-slot="{ Component }">
        <KeepAlive>
          <component :is="Component" />
        </KeepAlive>
      </RouterView>
    </div>
  </div>
</template>

<script setup lang="ts">
import { SetupInAppScope } from '@renderer-shared/shards/setup-in-app-scope/comp'
import { useRoute } from 'vue-router'

import AuxWindowTitleBar from './components/AuxWindowTitleBar.vue'

const route = useRoute()
</script>

<style lang="less">
#aux-window-frame {
  height: 100%;
  display: flex;
  flex-direction: column;
  min-width: var(--app-min-width);
  min-height: var(--app-min-height);

  > .content {
    height: 0;
    flex: 1;
    overflow: hidden;
  }
}
</style>
