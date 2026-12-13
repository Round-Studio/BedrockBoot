<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import { checkSource, displayStatus, downloadSources, type DownloadSource, type ReleaseAsset } from '../../downloadSources'
import type { ReleaseClient } from '../../releaseData'
import { t } from '../../i18n'

const props = defineProps<{ asset: ReleaseAsset, client: ReleaseClient }>()
const emit = defineEmits<{ close: [] }>()
const dialog = ref<HTMLDialogElement | null>(null)
const sources = ref<DownloadSource[]>([])
const rows = computed(() => sources.value.map(source => ({
  ...source,
  ...displayStatus(source, props.client.stableVersions),
  donationLabel: t('mirror.donateTo').replace('{name}', source.name ?? source.host),
})))
let controller: AbortController | undefined

async function checkAll(remeasure = false) {
  if (remeasure) props.client.recheckVersions()
  controller?.abort()
  const request = new AbortController()
  controller = request
  const timer = window.setTimeout(() => request.abort(), 6000)

  // 每轮使用独立列表，上一轮的迟到响应不会覆盖新的检测结果。
  sources.value = downloadSources(props.asset.browser_download_url)
  try {
    await Promise.all(sources.value.map(async source => {
      source.status = await checkSource(source.url, props.asset.size, request.signal)
    }))
  } finally {
    clearTimeout(timer)
  }
}

onMounted(() => {
  dialog.value?.showModal()
  checkAll()
})

onBeforeUnmount(() => controller?.abort())
</script>

<template>
  <dialog
    ref="dialog"
    class="mirror-dialog"
    :aria-label="t('mirror.title')"
    @click.self="dialog?.close()"
    @close="emit('close')"
  >
    <div class="panel">
      <header>
        <h2>{{ t('mirror.title') }}</h2>
        <button type="button" class="close" :aria-label="t('mirror.close')" @click="dialog?.close()">
          <svg width="18" height="18" viewBox="0 0 18 18" aria-hidden="true">
            <path d="m4 4 10 10M4 14 14 4" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" />
          </svg>
        </button>
      </header>
      <p class="filename">{{ asset.name }}</p>
      <div class="sources" aria-live="polite">
        <div v-for="source in rows" :key="source.host" class="source-row">
          <a
            class="source-link"
            :href="source.status === 'unavailable' ? undefined : source.url"
            :aria-disabled="source.status === 'unavailable'"
            :download="asset.name"
            target="_blank"
            rel="noopener noreferrer"
          >
            <span class="status-dot" :class="source.status" aria-hidden="true"></span>
            <span v-if="source.host === 'github.com'">{{ t('mirror.direct') }}</span>
            <span v-else-if="source.name" class="named-source">
              {{ source.name }}
              <small>{{ source.host }}</small>
            </span>
            <span v-else>{{ source.host }}</span>
            <span class="status">
              {{ source.elapsedMs != null ? source.elapsedMs + ' ms' : t('mirror.' + source.status) }}
            </span>
          </a>
          <a
            v-if="source.donationUrl"
            class="donate"
            :href="source.donationUrl"
            :aria-label="source.donationLabel"
            :title="source.donationLabel"
            target="_blank"
            rel="noopener noreferrer"
          >
            <svg width="17" height="17" viewBox="0 0 24 24" aria-hidden="true">
              <path d="M12 21 3.7 12.7a5.8 5.8 0 0 1 8.2-8.2l.1.1.1-.1a5.8 5.8 0 0 1 8.2 8.2Z"
                fill="none" stroke="currentColor" stroke-width="1.8" stroke-linejoin="round" />
            </svg>
            <span>{{ t('mirror.donate') }}</span>
          </a>
        </div>
      </div>
      <p v-if="!sources.length">{{ t('mirror.invalid') }}</p>
      <template v-else>
        <p>{{ t('mirror.hint') }}</p>
        <button type="button" class="border-btn" @click="checkAll(true)">{{ t('mirror.retry') }}</button>
      </template>
    </div>
  </dialog>
</template>

<style scoped>
.mirror-dialog {
  box-sizing: border-box;
  width: min(440px, 92vw);
  max-height: 90vh;
  max-height: 90dvh;
  padding: 0;
  color: var(--text-color);
  background: var(--background-color);
  border: 0;
  border-radius: 16px;
  box-shadow: 0 16px 60px #0003;
  overscroll-behavior: contain;
}

.mirror-dialog::backdrop {
  background: rgb(0 0 0 / 0.45);
}

.panel {
  padding: clamp(16px, 4vw, 24px);
}

header,
.source-link {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

h2 {
  margin: 0;
  font-size: 20px;
}

.close {
  display: grid;
  place-items: center;
  width: 36px;
  height: 36px;
  flex: none;
  border-radius: 50%;
}

p {
  margin: 14px 0;
  font-size: 13px;
  line-height: 1.5;
  font-weight: 400;
  color: color-mix(in srgb, currentColor 75%, transparent);
}

.filename {
  margin-top: 4px;
  overflow-wrap: anywhere;
  font-weight: 500;
}

.sources {
  display: grid;
  gap: 6px;
}

.source-row {
  display: flex;
  gap: 6px;
}

.source-row:first-child {
  padding-bottom: 10px;
  margin-bottom: 4px;
  border-bottom: 1px solid color-mix(in srgb, currentColor 24%, transparent);
}

.source-row a {
  min-height: 44px;
  padding: 0 12px;
  font-weight: 500;
  font-size: 14px;
  color: inherit;
  border-radius: 8px;
  border: 1px solid color-mix(in srgb, currentColor 16%, transparent);
}

.source-link {
  flex: 1;
  min-width: 0;
  overflow-wrap: anywhere;
}

.source-link[href]:hover,
.source-link[href]:focus-visible {
  background: color-mix(in srgb, #4caf50 10%, transparent);
  border-color: #4caf50;
}

.source-link[aria-disabled="true"] {
  cursor: not-allowed;
}

.source-row .donate {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  box-sizing: border-box;
  min-width: 44px;
  padding: 0 10px;
  font-size: 13px;
}

.donate svg {
  color: #e45278;
}

.source-row .donate:hover,
.source-row .donate:focus-visible {
  background-color: #e4527814;
  border-color: #e45278;
}

@media (max-width: 369px) {
  .donate span {
    display: none;
  }

  .source-row .source-link {
    padding: 0 8px;
    gap: 4px;
  }
}

.named-source small {
  display: block;
  font-size: 11px;
  font-weight: 400;
  opacity: 0.75;
}

.status {
  flex: none;
  margin-inline-start: auto;
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}

.status-dot {
  flex: none;
  width: 8px;
  height: 8px;
  border-radius: 50%;
  background: #929a96;
}

.available {
  background: #39ac52;
}

.unavailable {
  background: #e05151;
}

.reachable {
  background: #438bca;
}

.unknown,
.timeout {
  background: #df9c32;
}

.border-btn {
  width: 100%;
  min-height: 40px;
}

@media (max-height: 680px) {
  .mirror-dialog {
    max-height: 96dvh;
  }

  .panel {
    padding: 12px;
  }

  h2 {
    font-size: 17px;
  }

  p {
    margin: 8px 0;
  }

  .sources {
    gap: 4px;
  }

  .source-row:first-child {
    padding-bottom: 7px;
    margin-bottom: 3px;
  }
}
</style>
