<script setup lang="ts">
import { computed, ref, onMounted } from 'vue'
import { currentLocale, t } from '../../i18n'
import { downloadItems, type ReleaseAsset } from '../../downloadSources'
import type { Release, ReleaseClient } from '../../releaseData'
import DownloadMirrors from './DownloadMirrors.vue'
import ReleaseNotes from './ReleaseNotes.vue'

const props = defineProps<{
  prerelease?: boolean
  client: ReleaseClient
}>()

const release = ref<Release | null>(null)
const loading = ref(true)
const error = ref(false)
const selected = ref<ReleaseAsset | null>(null)
const downloads = computed(() => downloadItems(release.value?.assets ?? [], navigator.userAgent))

const formatDate = (dateStr: string) => {
  const date = new Date(dateStr)
  return date.toLocaleDateString(currentLocale.value, {
    year: 'numeric',
    month: 'long',
    day: 'numeric'
  })
}

const formatSize = (bytes: number) => {
  if (bytes < 1024) return bytes + ' B'
  if (bytes < 1024 * 1024) return (bytes / 1024).toFixed(1) + ' KB'
  return (bytes / (1024 * 1024)).toFixed(1) + ' MB'
}

async function loadRelease() {
  loading.value = true
  error.value = false
  try {
    await props.client.loadRelease(Boolean(props.prerelease), data => {
      release.value = data
      loading.value = false
    })
  } catch {
    loading.value = false
    error.value = true
  }
}

onMounted(loadRelease)
</script>

<template>
  <div class="release-container">
    <div v-if="loading" class="release-loading">
      <div class="loading-spinner"></div>
      <p>{{ t('release.loading') }}</p>
    </div>

    <div v-else-if="error" class="release-error">
      <p>{{ t('release.loadFailed') }}</p>
      <button @click="loadRelease">{{ t('release.retry') }}</button>
    </div>

    <div v-else-if="!release" class="release-empty">
      <p>{{ t('release.noRelease') }}</p>
    </div>

    <div v-else class="release-item">
      <div class="release-header">
        <div class="release-title">
          <h2>{{ release.name || release.tag_name }}</h2>
          <span v-if="release.name && release.name !== release.tag_name" class="release-tag">{{ release.tag_name }}</span>
        </div>
        <span v-if="release.published_at" class="release-date">{{ formatDate(release.published_at) }}</span>
      </div>

      <div class="release-assets">
        <h3>{{ t('release.download') }}</h3>
        <div class="asset-list">
          <button
            v-for="{ asset, platform } in downloads"
            :key="asset?.browser_download_url ?? platform"
            class="asset-item"
            type="button"
            :disabled="!asset"
            :aria-haspopup="asset ? 'dialog' : undefined"
            @click="selected = asset"
          >
            <img v-if="platform === 'Windows'" class="asset-icon" src="../../assets/Windows.svg" alt="" />
            <img v-else-if="platform === 'Linux'" class="asset-icon" src="../../assets/Linux.svg" alt="" />
            <svg v-else-if="platform === 'macOS'" class="asset-icon" viewBox="0 0 32 32" aria-hidden="true">
              <path fill="currentColor" d="M16.3 8C16 4.8 18.8 1.6 22.3 1c.3 3.2-2.7 7-6 7ZM27.5 11.3
                c-2.4 1.5-3.6 3.5-3.6 6.1 0 3 1.8 5.2 4.4 6.4-1 2.6-3.6 7.2-6.5 7.2-1.8 0-3.1-1.2-5.4-1.2
                -2.2 0-3.6 1.2-5.3 1.2C7.7 31 3 23.3 3 17.1 3 11.8 6.5 8 11.2 8c2 0 4 1.4 5.2 1.4
                1.3 0 3.6-1.5 5.9-1.5 2.3 0 4.2 1.2 5.2 3.4Z" />
            </svg>
            <svg v-else class="asset-icon" viewBox="0 0 24 24" aria-hidden="true">
              <path d="M12 3v12m-5-5 5 5 5-5M4 15v5h16v-5" fill="none" stroke="currentColor"
                stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" />
            </svg>
            <span class="asset-label">
              <span class="asset-name">{{ platform ?? asset?.name }}</span>
              <small v-if="platform" class="asset-subtitle">{{ asset ? asset.name : t('release.comingSoon') }}</small>
            </span>
            <span v-if="asset?.size != null" class="asset-size">{{ formatSize(asset.size) }}</span>
            <svg v-if="asset" class="asset-chevron" width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
              <path d="m6 3 5 5-5 5" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" />
            </svg>
          </button>
        </div>
      </div>

      <ReleaseNotes :key="release.tag_name" :release="release" />
    </div>
    <DownloadMirrors v-if="selected" :asset="selected" :client="client" @close="selected = null" />
  </div>
</template>

<style scoped>
.release-container {
  width: 100%;
  max-width: 1200px;
  margin: 0 auto;
  padding: 20px 0;
}

.release-loading {
  display: flex;
  flex-direction: column;
  align-items: center;
  justify-content: center;
  padding: 60px 20px;
  gap: 16px;
}

.loading-spinner {
  width: 40px;
  height: 40px;
  border: 3px solid var(--hover-color);
  border-top-color: var(--text-color);
  border-radius: 50%;
  animation: spin 0.8s linear infinite;
}

@keyframes spin {
  to {
    transform: rotate(360deg);
  }
}

.release-loading p {
  margin: 0;
  font-size: 16px;
  font-weight: 400;
}

.release-error {
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 60px 20px;
  gap: 16px;
}

.release-error p {
  margin: 0;
  font-size: 16px;
  font-weight: 400;
}

.release-error button {
  padding: 8px 24px;
  border: 1px solid var(--text-color);
  border-radius: 4px;
  font-size: 14px;
  color: var(--text-color);
  background: transparent;
}

.release-empty {
  text-align: center;
  padding: 60px 20px;
}

.release-empty p {
  margin: 0;
  font-size: 16px;
  font-weight: 400;
  opacity: 0.6;
}

.release-item {
  backdrop-filter: blur(10px);
  background-color: color-mix(in srgb, var(--background-color) 80%, transparent);
  box-shadow: 0 -2px 8px rgba(0, 0, 0, 0.1);
  border-radius: 8px;
  padding: 24px;
  transition: all 0.16s ease-in-out;
}

.release-item:hover {
  border-color: color-mix(in srgb, var(--hover-color) 80%, transparent);
}

.release-header {
  display: flex;
  justify-content: space-between;
  align-items: flex-start;
  flex-wrap: wrap;
  gap: 12px;
  margin-bottom: 16px;
}

.release-title {
  min-width: 0;
  overflow-wrap: anywhere;
  display: flex;
  align-items: center;
  gap: 12px;
  flex-wrap: wrap;
}

.release-title h2 {
  margin: 0;
  font-size: 22px;
  font-weight: 600;
}

.release-tag {
  font-size: 13px;
  padding: 2px 10px;
  border-radius: 12px;
  background-color: var(--hover-color);
  font-weight: 500;
  font-family: monospace;
}

.release-date {
  font-size: 14px;
  opacity: 0.6;
  white-space: nowrap;
}

.release-assets {
  margin: 16px 0 12px;
}

.release-assets h3 {
  font-size: 15px;
  font-weight: 600;
  margin: 0 0 10px 0;
  opacity: 0.8;
}

.asset-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.asset-item {
  display: grid;
  grid-template-columns: auto minmax(0, 1fr) auto auto;
  grid-template-areas: "icon label size arrow";
  align-items: center;
  column-gap: 14px;
  font-family: inherit;
  text-align: left;
  padding: 12px 16px;
  border: 1px solid var(--hover-color);
  border-radius: 8px;
  color: var(--text-color);
  text-decoration: none;
  transition: all 0.16s ease-in-out;
}

.asset-item:enabled:hover {
  background-color: var(--hover-color);
  border-color: color-mix(in srgb, var(--hover-color) 80%, transparent);
}

.asset-item:disabled {
  cursor: default;
  background: transparent;
  border-style: dashed;
  color: color-mix(in srgb, var(--text-color) 75%, transparent);
}

.asset-icon {
  grid-area: icon;
  width: 32px;
  height: 32px;
}

.asset-label {
  grid-area: label;
  display: grid;
  gap: 3px;
  line-height: 1.35;
  overflow-wrap: anywhere;
}

.asset-name {
  font-size: 16px;
  font-weight: 600;
}

.asset-subtitle {
  font-size: 12px;
  opacity: 0.75;
}

.asset-chevron {
  grid-area: arrow;
  opacity: 0.6;
}

.asset-size {
  grid-area: size;
  font-size: 12px;
  opacity: 0.6;
  font-family: monospace;
}

@media (max-width: 768px) {
  .release-item {
    padding: 16px;
  }

  .release-header {
    flex-direction: column;
    align-items: flex-start;
  }

  .release-title h2 {
    font-size: 18px;
  }

  .release-date {
    font-size: 13px;
  }

  .asset-item {
    grid-template-columns: auto minmax(0, 1fr) auto;
    grid-template-areas:
      "icon label arrow"
      "icon size  arrow";
    column-gap: 8px;
    padding: 10px;
  }

  .asset-icon {
    width: 28px;
    height: 28px;
  }

  .asset-size {
    margin-top: 3px;
  }
}

@media (max-width: 400px) {
  .release-item {
    padding: 12px;
  }
}
</style>
