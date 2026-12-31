<script setup lang="ts">
import { computed, onMounted, onUnmounted, shallowRef, watchEffect } from 'vue'
import { currentLocale, t } from '../../i18n'
import { latestPerType, websiteAnnouncements } from '../../announcements'

const props = defineProps<{ archive?: boolean }>()
const feed = shallowRef<unknown>()
const state = shallowRef<'loading' | 'empty' | 'error'>('loading')
const now = shallowRef(Date.now())
const refreshTime = () => { now.value = Date.now() }
const notices = computed(() => {
  const all = websiteAnnouncements(feed.value, currentLocale.value, t, now.value)
  return props.archive ? all : latestPerType(all)
})
// Keep the full feed so the next newest item can take an expired item's place.
watchEffect(onCleanup => {
  const next = notices.value.reduce((end, item) => Math.min(end, item.expiresAt), Infinity)
  if (!Number.isFinite(next)) return
  const timer = setTimeout(refreshTime, Math.min(60_000, Math.max(1, next - Date.now())))
  onCleanup(() => clearTimeout(timer))
})
const controller = new AbortController()

onMounted(async () => {
  document.addEventListener('visibilitychange', refreshTime)
  const timer = setTimeout(() => controller.abort(), 8000)
  try {
    const response = await fetch(import.meta.env.BASE_URL + 'announcements.json', {
      signal: controller.signal, cache: 'no-cache',
    })
    if (!response.ok) throw new Error(String(response.status))
    feed.value = await response.json()
    refreshTime()
    state.value = 'empty'
  } catch {
    state.value = 'error'
  } finally {
    clearTimeout(timer)
  }
})
onUnmounted(() => {
  document.removeEventListener('visibilitychange', refreshTime)
  controller.abort()
})
</script>

<template>
  <section v-if="archive || notices.length" class="announcements" aria-labelledby="notices-title">
    <div class="section-heading">
      <h1 v-if="archive" id="notices-title">{{ t('announcement.archive') }}</h1>
      <template v-else>
        <h2 id="notices-title">{{ t('announcement.title') }}</h2>
        <router-link to="/announcements" class="view-all">
          {{ t('announcement.viewAll') }}
          <svg viewBox="0 0 16 16" width="15" height="15" aria-hidden="true">
            <path d="M2 8h12m-5-5 5 5-5 5" fill="none" stroke="currentColor" stroke-width="1.6" />
          </svg>
        </router-link>
      </template>
    </div>
    <div v-if="!notices.length" role="status">{{ t('announcement.' + state) }}</div>
    <details v-for="(notice, i) of notices" :key="notice.id" :open="i === 0" :class="notice.type">
      <summary>
        <span class="badge">{{ t('announcement.' + notice.type) }}</span>
        <strong>{{ notice.title }}</strong>
        <time :datetime="notice.publishedAt">{{ notice.date }}</time>
      </summary>
      <div class="body">
        <div v-if="notice.targets.length" class="targets">
          <span v-for="target in notice.targets" :key="target">{{ target }}</span>
        </div>
        <div v-for="(line, row) of notice.lines" :key="row" :class="{ heading: line.heading }">
          <span v-for="(part, n) of line.parts" :key="n" :class="{ bold: n % 2 }">{{ part }}</span>
        </div>
        <a v-for="action of notice.actions" :key="action.url" :href="action.url"
           target="_blank" rel="noopener noreferrer">{{ action.label }} ↗</a>
      </div>
    </details>
  </section>
</template>

<style scoped>
.announcements { margin: 0 auto 3rem; max-width: 850px; overflow-wrap: anywhere; }
.section-heading {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 10px;
  flex-wrap: wrap;
  margin-bottom: 1rem;
}
h1, h2 { margin: 0; }
h2 { font-size: 1.35rem; }
.view-all {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  color: inherit;
  font-weight: 600;
  font-size: .9rem;
  padding: 6px 0;
}
.view-all:hover { text-decoration: underline; text-underline-offset: 4px; }
details {
  --tone: #368de5;
  margin-bottom: 12px;
  border: 1px solid color-mix(in srgb, currentColor 14%, transparent);
  border-radius: 16px;
  background: color-mix(in srgb, var(--background-color) 88%, transparent);
}
.changelog { --tone: #9166df; }
.notice { --tone: #15996f; }
.important { --tone: #e49213; }
.critical { --tone: #ed4a52; }
summary {
  padding: 18px 20px;
  display: grid;
  grid-template-columns: auto 1fr auto auto;
  align-items: center;
  gap: 12px;
  cursor: pointer;
}
summary::-webkit-details-marker { display: none; }
summary::after {
  content: '';
  width: 7px;
  height: 7px;
  border: solid currentColor;
  border-width: 0 2px 2px 0;
  transform: rotate(45deg);
}
details[open] summary::after { transform: rotate(225deg); }
.badge, .targets span {
  padding: 4px 10px;
  border-radius: 8px;
  font-size: .84rem;
  background: color-mix(in srgb, var(--tone) 17%, transparent);
}
.badge::before {
  content: '';
  display: inline-block;
  margin-right: 7px;
  width: 8px;
  height: 8px;
  background: var(--tone);
  border-radius: 50%;
}
time { opacity: .74; font-size: .86rem; }
.body { padding: 0 20px 18px; line-height: 1.7; }
.targets { display: flex; gap: 8px; flex-wrap: wrap; margin-bottom: 12px; }
.targets span { background: color-mix(in srgb, currentColor 7%, transparent); }
.heading, .bold { font-weight: 700; }
.heading, .body a { margin-top: 10px; }
.body a { display: block; color: inherit; text-decoration: underline; }
@media (max-width: 600px) {
  summary { grid-template-columns: auto 1fr auto; gap: 10px; padding: 14px; }
  summary strong { grid-row: 2; grid-column: 1 / -1; }
  .body { padding: 0 14px 14px; }
}
</style>
