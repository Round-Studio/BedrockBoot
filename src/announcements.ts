type Translation = { title: string, websiteTitle?: string, content: string }
type Target = { channel: string, minVersion?: string, maxVersion?: string, version?: string }
type Action = { url: string, labels: Record<string, string> }
type Entry = {
  id: string
  publishedAt: string
  expiresAt?: string | null
  showOnWebsite: boolean
  severity: string
  category?: string
  targets: Target[]
  translations: Record<string, Translation>
  actions?: Action[]
}

const localize = <T>(values: Record<string, T>, locale: string) =>
  values[locale] ?? values['zh-CN'] ?? values['en-US'] ?? Object.values(values)[0]

function trustedLink(url: string) {
  try {
    const link = new URL(url)
    return link.protocol === 'https:' && !link.username && !link.password &&
      ['https://github.com', 'https://bb.roundstudio.top', 'https://afdian.com'].includes(link.origin)
  } catch {
    return false
  }
}

function targetLabel(target: Target, t: (key: string) => string) {
  const { channel, version, minVersion, maxVersion } = target
  if (!['beta', 'release', 'preview'].includes(channel)) return ''
  const range = version ?? [minVersion && '≥ ' + minVersion, maxVersion && '≤ ' + maxVersion]
    .filter(Boolean).join(' · ')
  return [t('announcement.' + channel), range].filter(Boolean).join(' ')
}

// Match the launcher's offset-aware timestamp format. Reject invalid dates instead
// of silently normalizing e.g. February 30 to March 2 in the browser.
export function expiryTime(value: unknown): number {
  if (value == null) return Infinity
  if (typeof value !== 'string') return NaN
  const match = /^(\d{4}-\d{2}-\d{2})T([01]\d|2[0-3]):[0-5]\d(?::[0-5]\d(?:\.\d{1,7})?)?(?:Z|[+-](?:(?:0\d|1[0-3]):[0-5]\d|14:00))$/.exec(value)
  if (!match || value.startsWith('0000-')) return NaN
  const date = new Date(match[1] + 'T00:00:00Z')
  if (!Number.isFinite(date.getTime()) || !date.toISOString().startsWith(match[1]!)) return NaN
  return Date.parse(value)
}

export function websiteAnnouncements(feed: unknown, locale: string, t: (key: string) => string, now = Date.now()) {
  const data = feed as { schemaVersion: number, announcements: Entry[] }
  if (data?.schemaVersion !== 1 || !Array.isArray(data.announcements)) return []
  return data.announcements.flatMap(entry => {
    if (entry?.showOnWebsite !== true || typeof entry.id !== 'string' || !entry.id.trim() ||
        !['normal', 'notice', 'important', 'critical'].includes(entry.severity) ||
        !Number.isFinite(Date.parse(entry.publishedAt))) return []
    const expiresAt = expiryTime(entry.expiresAt)
    if (!(expiresAt > now)) return []
    const text = localize(entry.translations ?? {}, locale)
    if (typeof text?.title !== 'string' || typeof text.content !== 'string') return []
    const targets = Array.isArray(entry.targets) ? entry.targets.filter(Boolean)
      .map(target => targetLabel(target, t)).filter(Boolean) : []
    const actions = Array.isArray(entry.actions) ? entry.actions.flatMap(action => {
      if (!action || !trustedLink(action.url)) return []
      const label = localize(action.labels ?? {}, locale)
      return typeof label === 'string' && label ? [{ url: action.url, label }] : []
    }) : []
    const lines = text.content.split(/\r?\n/).filter(line => line.trim()).map(line => ({
      heading: line.startsWith('#'),
      parts: line.replace(/^#+\s*/, '').replace(/^- /, '•  ').split('**'),
    }))
    const type = entry.category === 'changelog' ? 'changelog' : entry.severity
    return [{
      id: entry.id, publishedAt: entry.publishedAt, expiresAt, type, severity: entry.severity,
      date: new Date(entry.publishedAt).toLocaleDateString(locale),
      title: typeof text.websiteTitle === 'string' && text.websiteTitle.trim() ? text.websiteTitle : text.title,
      lines, targets, actions,
    }]
  }).sort((a, b) => Date.parse(b.publishedAt) - Date.parse(a.publishedAt))
}

/** The feed is already newest first. Changelogs have their own slot, regardless of severity. */
export function latestPerType(notices: ReturnType<typeof websiteAnnouncements>) {
  const seen = new Set<string>()
  return notices.filter(notice => {
    if (seen.has(notice.type)) return false
    seen.add(notice.type)
    return true
  })
}
