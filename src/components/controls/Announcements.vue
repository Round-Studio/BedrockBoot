<script setup lang="ts">
import { computed, onMounted, onUnmounted, shallowRef } from 'vue'
import { currentLocale, t } from '../../i18n'
import { websiteAnnouncements } from '../../announcements'

const feed = shallowRef<unknown>()
const notices = computed(() => websiteAnnouncements(feed.value, currentLocale.value, t))
const controller = new AbortController()

onMounted(async () => {
  const timer = setTimeout(() => controller.abort(), 8000)
  try {
    const response = await fetch(import.meta.env.BASE_URL + 'announcements.json', {
      signal: controller.signal, cache: 'no-cache',
    })
    if (response.ok) feed.value = await response.json()
  } catch {
    // The home page remains usable while the feed is unavailable.
  } finally {
    clearTimeout(timer)
  }
})
onUnmounted(() => controller.abort())
</script>

<template>
  <section v-if="notices.length" class="announcements" aria-labelledby="notices-title">
    <h2 id="notices-title">{{ t('announcement.title') }}</h2>
    <details v-for="(notice, i) of notices" :key="notice.id" :open="i === 0" :class="notice.severity">
      <summary>
        <span class="badge">{{ t('announcement.' + notice.severity) }}</span>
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
h2 { font-size: 1.35rem; margin: 0 0 1rem; }
details {
  --tone: #368de5;
  margin-bottom: 12px;
  border: 1px solid color-mix(in srgb, currentColor 14%, transparent);
  border-radius: 16px;
  background: color-mix(in srgb, var(--background-color) 88%, transparent);
}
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
