import { createRouter, createWebHashHistory } from 'vue-router'

const router = createRouter({
  history: createWebHashHistory(),
  routes: [
    {
      path: '/',
      component: () => import('@aux-window/views/Indicator.vue')
    },
    {
      path: '/tft',
      name: 'tft-lounge',
      component: () => import('@aux-window/views/TftLounge.vue')
    }
  ]
})

export { router }
