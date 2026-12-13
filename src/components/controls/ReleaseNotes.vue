<script setup lang="ts">
import { onBeforeUnmount, ref, useId } from 'vue'
import { t } from '../../i18n'
import { loadChanges, type Release } from '../../releaseData'

const props = defineProps<{ release: Release }>()
const panelId = useId()
const expanded = ref(false)
const changes = ref<string[]>([])
const error = ref(false)
let request: AbortController | undefined

async function load() {
  const controller = new AbortController()
  request = controller
  error.value = false
  try {
    const items = await loadChanges(props.release, controller.signal)
    if (!controller.signal.aborted) changes.value = items
  } catch {
    if (!controller.signal.aborted) error.value = true
  }
}

function toggle() {
  expanded.value = !expanded.value
  if (!expanded.value) request?.abort()
  else if (!changes.value.length) load()
}

onBeforeUnmount(() => request?.abort())
</script>

<template>
  <div class="notes-actions">
    <button type="button" :aria-expanded="expanded" :aria-controls="panelId" @click="toggle">
      <svg width="14" height="14" viewBox="0 0 16 16" aria-hidden="true">
        <path d="m3 6 5 5 5-5" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" />
      </svg>
      {{ t(expanded ? 'release.collapse' : 'release.expand') }}
    </button>
    <a :href="release.html_url" target="_blank" rel="noopener noreferrer" class="release-link">
      {{ t('release.viewNotes') }}
    </a>
  </div>
  <div v-show="expanded" :id="panelId" class="changes" aria-live="polite">
    <ul v-if="changes.length" tabindex="0">
      <li v-for="(change, index) in changes" :key="index">{{ change }}</li>
    </ul>
    <div v-else-if="error">
      {{ t('release.changesFailed') }}
      <button type="button" class="border-btn" @click="load">{{ t('release.retry') }}</button>
    </div>
    <span v-else-if="expanded">{{ t('release.changesLoading') }}</span>
  </div>
</template>

<style scoped>
.notes-actions {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
}

.notes-actions button,
.release-link {
  display: flex;
  align-items: center;
  min-height: 40px;
  padding: 0;
  color: inherit;
  font: inherit;
  font-size: 14px;
}

.notes-actions button {
  gap: 6px;
  font-weight: 500;
  text-align: left;
  background: transparent;
}

.notes-actions svg {
  flex: none;
  transition: transform 0.16s ease-in-out;
}

[aria-expanded="true"] svg {
  transform: rotate(180deg);
}

.release-link {
  text-align: right;
  opacity: 0.8;
}

.notes-actions button:hover,
.release-link:hover {
  text-decoration: underline;
}

.changes {
  margin-top: 8px;
  padding-top: 12px;
  border-top: 1px solid color-mix(in srgb, currentColor 18%, transparent);
  font-size: 14px;
  line-height: 1.65;
  overflow-wrap: anywhere;
}

.changes ul {
  margin: 0;
  padding: 0 8px 0 1.4em;
  max-height: min(22rem, 50vh);
  overflow-y: auto;
}

.changes li + li {
  margin-top: 6px;
}

.changes li::marker {
  color: #4caf50;
}
</style>
