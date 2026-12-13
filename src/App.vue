<script setup lang="ts">
import { watchEffect } from 'vue'
import { useRoute } from 'vue-router'
import { currentLocale, t } from './i18n'
import TopBar from './components/bar/TopBar.vue'
import FootBar from './components/bar/FootBar.vue'

const route = useRoute()
watchEffect(() => {
  document.documentElement.lang = currentLocale.value
  const page = route.meta.titleKey
  document.title = typeof page === 'string'
    ? `${t(page)} | ${t('siteTitle')}`
    : `${t('siteTitle')} | ${t('home.tagline')}`
})
</script>

<template>
  <div class="page-container">
    <top-bar />
    <main class="main-content">
      <router-view />
    </main>
    <foot-bar />
  </div>
</template>
<style>

.page-container {
  background-color: color-mix(in srgb, var(--background-color) 50%, transparent);
  display: flex;
  flex-direction: column;
  min-height: 100vh;
}

.main-content {
  flex: 1 0 auto;
  width: 100%;
  padding-top: 128px;
  padding-bottom: 96px;
  box-sizing: border-box;
}
</style>
