import { versionSources, type ReleaseAsset, type StableVersions, type VersionProbe } from './downloadSources.ts'

const api = 'https://api.github.com/repos/Round-Studio/BedrockBoot/releases'
const releases = 'https://github.com/Round-Studio/BedrockBoot/releases'
const versionPattern = /^\d{1,8}(?:\.\d{1,8}){1,3}$/

export interface Release {
  name?: string
  tag_name: string
  published_at?: string
  html_url: string
  assets: ReleaseAsset[]
  body?: string
}

interface ApiRelease extends Release {
  prerelease: boolean
  published_at: string
  draft: boolean
}

async function readText(url: string, signal: AbortSignal) {
  const controller = new AbortController()
  const abort = () => controller.abort()
  signal.throwIfAborted()
  signal.addEventListener('abort', abort, { once: true })
  const timer = setTimeout(abort, 6000)
  try {
    const response = await fetch(url, {
      signal: controller.signal,
      credentials: 'omit',
      referrerPolicy: 'no-referrer',
      cache: 'no-store',
    })
    if (!response.ok || /text\/html/i.test(response.headers.get('content-type') ?? '')) {
      throw new Error('Invalid response')
    }
    return (await response.text()).trim()
  } finally {
    clearTimeout(timer)
    signal.removeEventListener('abort', abort)
  }
}

async function probeVersion(url: string, signal: AbortSignal): Promise<VersionProbe> {
  const start = performance.now()
  try {
    const version = (await readText(url, signal)).replace(/^["']|["']$/g, '')
    if (!versionPattern.test(version)) return 'unknown'
    return { version, elapsedMs: Math.round(performance.now() - start) }
  } catch (error) {
    return error instanceof Error && error.name === 'AbortError' ? 'timeout' : 'unknown'
  }
}

function fromVersion(version: string): Release {
  const tag = 'v' + version
  return {
    tag_name: tag,
    html_url: `${releases}/tag/${tag}`,
    assets: ['BedrockBoot-x86_64-linux.AppImage', 'BedrockBoot-x86_64-win.exe'].map(name => ({
      name,
      browser_download_url: `${releases}/download/${tag}/${name}`,
    })),
  }
}

// 同一下载页的两个通道共用一次 Releases API 请求，正式版探测结果供两个下载弹窗复用。
export function createReleaseClient(stableVersions: StableVersions) {
  const page = new AbortController()
  let pending: Promise<ApiRelease[]> | undefined
  let recheck: AbortController | undefined
  let stableRun = 0

  function releaseList() {
    pending ??= readText(api, page.signal).then(text => JSON.parse(text) as ApiRelease[])
      .finally(() => { pending = undefined })
    return pending
  }

  function loadVersions(preview: boolean, signal: AbortSignal, accept?: (release: Release, official: boolean) => void) {
    const run = preview ? undefined : ++stableRun
    return versionSources(preview ? 'info/preview' : 'info/release').map(async ({ host, url }) => {
      if (!preview) stableVersions[host] = 'checking'
      const probe = await probeVersion(url, signal)
      if (signal.aborted) return
      // 手动重测不打断页面的版本查询，也不允许旧请求覆盖新的耗时。
      if (run === stableRun) stableVersions[host] = probe
      if (typeof probe === 'object') accept?.(fromVersion(probe.version), host === 'github.com')
    })
  }

  function recheckVersions() {
    recheck?.abort()
    recheck = new AbortController()
    return Promise.allSettled(loadVersions(false, recheck.signal))
  }

  async function loadRelease(preview: boolean, publish: (release: Release) => void) {
    let current: { tag: string, official: boolean } | undefined
    // 首个有效结果即可展示。直连优先于第三方缓存，同级取较新版本，同版本补全 API 元数据。
    function accept(release: Release, official: boolean) {
      if (page.signal.aborted) return
      if (current) {
        if (current.official && !official) return
        if (current.official === official) {
          const order = release.tag_name.localeCompare(current.tag, 'en', { numeric: true })
          if (order < 0 || (order === 0 && !release.published_at)) return
        }
      }
      current = { tag: release.tag_name, official }
      publish(release)
    }

    const github = releaseList().then(list => {
      const latest = list
        .filter(r => !r.draft && r.prerelease === preview && /^v/i.test(r.tag_name)
          && versionPattern.test(r.tag_name.slice(1)) && r.assets?.length)
        .sort((a, b) => Date.parse(b.published_at) - Date.parse(a.published_at))[0]
      if (latest) accept(latest, true)
    })

    const versions = loadVersions(preview, page.signal, accept)
    await Promise.allSettled([github, ...versions])
    if (!current && !page.signal.aborted) throw new Error('No valid release')
  }

  function dispose() {
    page.abort()
    recheck?.abort()
  }
  return { loadRelease, stableVersions, recheckVersions, dispose }
}

export type ReleaseClient = ReturnType<typeof createReleaseClient>

// Release Body 和 version/changelog 都使用发布工作流生成的 Markdown 列表。
export function changesFromMarkdown(markdown: string, version: string): string[] {
  const text = markdown.trim()
  const heading = text.match(/^#+\s+BedrockBoot\s+v?([\d.]+)/i)
  if (/^(?:<|404|Not Found)/i.test(text) || (heading && heading[1] !== version)) {
    throw new Error('Invalid changelog')
  }
  const changes = text.split(/\r?\n/)
    .map(line => line.trim())
    .filter(line => /^[-*+]\s+/.test(line))
    .map(line => line.slice(1).trim())
    .filter(line => !/^(构建时间|提交\s*Hash)\s*[:：]/i.test(line))
    .map(line => line
      .replace(/^(feat|fix|opt|refactor|chore|docs|style|test|perf)(\([^)]*\))?!?:\s*/i, '')
      .replace(/\s*\([0-9a-f]{7,40}\)$/i, '')
      .trim())
    .filter(Boolean)
  if (!changes.length) throw new Error('Empty changelog')
  return changes
}

export async function loadChanges(release: Release, signal: AbortSignal) {
  const tag = release.tag_name
  const version = tag.slice(1)
  if (!versionPattern.test(version)) throw new Error('Invalid tag')
  const batch = new AbortController()
  const abort = () => batch.abort()
  signal.throwIfAborted()
  signal.addEventListener('abort', abort, { once: true })
  try {
    const github = readText(`${api}/tags/${tag}`, batch.signal).then(text => {
      const data: ApiRelease = JSON.parse(text)
      if (data.tag_name !== tag || !data.body) throw new Error('Missing release notes')
      return changesFromMarkdown(data.body, version)
    })
    const logs = versionSources(`changelog/${version}.md`).map(({ url }) =>
      readText(url, batch.signal).then(text => changesFromMarkdown(text, version)))
    return await Promise.any([github, ...logs])
  } catch (error) {
    if (signal.aborted || !release.body) throw error
    return changesFromMarkdown(release.body, version)
  } finally {
    abort()
    signal.removeEventListener('abort', abort)
  }
}
