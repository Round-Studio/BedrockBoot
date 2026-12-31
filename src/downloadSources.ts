export interface ReleaseAsset {
  name: string
  browser_download_url: string
  size?: number
}

function platformFor(name: string) {
  if (/\.exe$/i.test(name)) return 'Windows'
  if (/\.AppImage$/i.test(name)) return 'Linux'
  if (/\.(dmg|pkg)$/i.test(name)) return 'macOS'
}

export function downloadItems(assets: ReleaseAsset[], userAgent: string) {
  const items = assets.map(asset => ({ asset, platform: platformFor(asset.name) }))
  if (/\bWindows\b/i.test(userAgent)) {
    items.sort((a, b) => Number(b.platform === 'Windows') - Number(a.platform === 'Windows'))
  }
  if (items.some(item => item.platform === 'macOS')) return items
  return [...items, { asset: null, platform: 'macOS' as const }]
}

export type SourceStatus = 'checking' | 'available' | 'unavailable' | 'unknown' | 'timeout'

export type VersionProbe = { version: string, elapsedMs: number } | 'checking' | 'unknown' | 'timeout'
export type StableVersions = Record<string, VersionProbe>

interface Mirror {
  host: string
  name?: string
  donationUrl?: string
}

export interface DownloadSource extends Mirror {
  url: string
  status: SourceStatus
}

// 与启动器的 SourceList.UpdateDownloadSources 保持一致。
const mirrors: Mirror[] = [
  { host: 'github1.roundstudio.top', name: 'Round Studio', donationUrl: 'https://afdian.com/a/yjq666' },
  { host: 'gh.tianpao.top', name: 'Tianpao（天跑）' },
  { host: 'gh.tiouo.cc', name: 'Tiouo' },
  { host: 'gh-proxy.com' },
  { host: 'gh-proxy.net' },
  { host: 'gh-proxy.org' },
  { host: 'gitproxy.click' },
]

function sourceUrls(url: string, route: string) {
  return [
    { host: 'github.com', url },
    ...mirrors.map(mirror => ({
      ...mirror,
      url: `https://${mirror.host}/${mirror.host === 'gh.tiouo.cc' ? route : url}`,
    })),
  ]
}

export function versionSources(path: 'info/release' | 'info/preview' | `changelog/${string}.md`) {
  const file = 'refs/heads/version/' + path
  return sourceUrls(
    'https://raw.githubusercontent.com/Round-Studio/BedrockBoot/' + file,
    'Round-Studio/BedrockBoot/raw/' + file,
  )
}

export function downloadSources(url: string): DownloadSource[] {
  // 只将本仓库的公开发布文件交给镜像，不转发带签名或查询参数的链接。
  if (!/^https:\/\/github\.com\/Round-Studio\/BedrockBoot\/releases\/download\/[^/?#]+\/[^/?#]+$/i.test(url)) {
    return []
  }

  const route = url.slice('https://github.com/'.length)
  return sourceUrls(url, route).map(source => ({ ...source, status: 'checking' }))
}

export function displayStatus(source: DownloadSource, versions: StableVersions) {
  if (source.status === 'unavailable') return { status: 'unavailable' }
  const probe = versions[source.host]
  if (!probe || typeof probe === 'string') return { status: probe ?? 'checking' }
  const unverified = source.status === 'unknown' || source.status === 'timeout'
  return { status: unverified ? 'reachable' : source.status, elapsedMs: probe.elapsedMs }
}

export async function checkSource(url: string, size: number | undefined, signal: AbortSignal): Promise<SourceStatus> {
  const options: RequestInit = {
    signal,
    cache: 'no-store',
    credentials: 'omit',
    referrerPolicy: 'no-referrer',
  }

  try {
    let response = await fetch(url, { ...options, method: 'HEAD' })
    if (response.status === 405 || response.status === 501) {
      // 部分镜像不支持 HEAD。只请求一个字节，即使服务器忽略 Range 也立即停止读取。
      response = await fetch(url, { ...options, headers: { Range: 'bytes=0-0' } })
      void response.body?.cancel().catch(() => {})
    }

    const type = response.headers.get('content-type') ?? ''
    const length = response.headers.get('content-length')
    if ((response.status !== 200 && response.status !== 206) || length === '0' ||
        /text\/html|application\/(xhtml\+xml|json)/i.test(type)) {
      return 'unavailable'
    }
    if (/\.(exe|AppImage)$/i.test(url) && /^text\//i.test(type)) return 'unavailable'
    if (response.status === 200 && size && length && Number(length) !== size) {
      return 'unavailable'
    }
    return 'available'
  } catch {
    // 跨域限制和网络故障都会让 fetch 抛出 TypeError，不能据此判定下载链接失效。
    return signal.aborted ? 'timeout' : 'unknown'
  }
}
