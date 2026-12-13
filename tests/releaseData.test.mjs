import assert from 'node:assert/strict'
import test from 'node:test'
import { displayStatus, versionSources } from '../src/downloadSources.ts'
import { changesFromMarkdown, createReleaseClient, loadChanges } from '../src/releaseData.ts'

const api = 'https://api.github.com/repos/Round-Studio/BedrockBoot/releases'
const tag = 'v2.1.11.102'
const metadata = { tag_name: tag, published_at: '2026-12-05', prerelease: false, assets: [{ name: 'app.exe' }] }

test('both channels start together, share GitHub API and show results before slow sources finish', async t => {
  const client = createReleaseClient({})
  let resolveApi
  const delayedApi = new Promise(resolve => { resolveApi = resolve })
  const fetch = t.mock.method(globalThis, 'fetch', async url => {
    if (url === api) return delayedApi
    if (url.includes('gh.tianpao.top')) return new Response('<html>Blocked</html>')
    return new Response(url.endsWith('/release') ? '2.1.11.99' : '2026.12.13.0645')
  })
  const stable = []
  const preview = []
  const loaded = Promise.all([
    client.loadRelease(false, data => stable.push(data)),
    client.loadRelease(true, data => preview.push(data)),
  ])
  const urls = fetch.mock.calls.map(call => call.arguments[0])
  assert.equal(new Set(urls).size, 17)
  assert.equal(urls.filter(url => url === api).length, 1)
  assert.ok(urls.includes('https://gh.tiouo.cc/Round-Studio/BedrockBoot/raw/refs/heads/version/info/release'))
  await new Promise(resolve => setImmediate(resolve))
  assert.equal(stable[0].tag_name, 'v2.1.11.99')
  assert.equal(preview[0].tag_name, 'v2026.12.13.0645')
  resolveApi(Response.json([metadata]))
  await loaded
  assert.deepEqual(stable.at(-1), metadata)
  assert.equal(client.stableVersions['gh.tiouo.cc'].version, '2.1.11.99')
  assert.ok(Number.isInteger(client.stableVersions['gh.tiouo.cc'].elapsedMs))
  assert.equal(client.stableVersions['gh.tianpao.top'], 'unknown')
  client.dispose()
})

test('a mirror can supply a build during API rate limiting, but HTML cannot become a version', async t => {
  const client = createReleaseClient({})
  let result
  t.mock.method(globalThis, 'fetch', async url => {
    if (url === api) return new Response('', { status: 429 })
    return new Response(url.startsWith('https://github1.roundstudio.top/') && url.endsWith('/release')
      ? '2.1.11.102' : '<html>Loading</html>')
  })
  await client.loadRelease(false, data => { result = data })
  assert.equal(result.tag_name, tag)
  assert.ok(result.assets.every(asset => asset.browser_download_url.includes('/download/' + tag + '/')))
  await assert.rejects(client.loadRelease(true, () => {}))
})

test('shows only measured times, keeping unverified files distinct and failed downloads disabled', () => {
  const host = 'gh.tiouo.cc'
  const versions = { [host]: { version: '2.1.11.102', elapsedMs: 158 } }
  const file = { host, status: 'available' }
  assert.deepEqual(displayStatus(file, versions), { status: 'available', elapsedMs: 158 })
  assert.deepEqual(displayStatus({ host, status: 'unavailable' }, versions), { status: 'unavailable' })
  for (const status of ['unknown', 'timeout']) {
    assert.deepEqual(displayStatus({ host, status }, versions), { status: 'reachable', elapsedMs: 158 })
    assert.deepEqual(displayStatus(file, { [host]: status }), { status })
  }
})

test('rechecking times the full response body, ignores older results and fetches only stable versions', async t => {
  const client = createReleaseClient({})
  let finish
  const original = new Promise(resolve => { finish = resolve })
  let now = 100
  t.mock.method(performance, 'now', () => now)
  const fetch = t.mock.method(globalThis, 'fetch', async () => original)
  const first = client.loadRelease(false, () => {})
  let read
  const body = new Promise(resolve => { read = resolve })
  fetch.mock.mockImplementation(async () => ({ ok: true, headers: new Headers(), text: () => body }))
  const retry = client.recheckVersions()
  assert.equal(client.stableVersions['github.com'], 'checking')
  assert.equal(fetch.mock.calls.length, 17)
  assert.ok(fetch.mock.calls.slice(9).every(call => call.arguments[0].endsWith('/info/release')))
  await new Promise(resolve => setImmediate(resolve))
  now += 125.6
  read('2.1.11.102')
  await retry
  now += 500
  finish({ ok: true, headers: new Headers(), text: async () => '2.1.11.99' })
  await first
  for (const result of Object.values(client.stableVersions)) {
    assert.deepEqual(result, { version: '2.1.11.102', elapsedMs: 126 })
  }
  client.dispose()
})

const markdown = `# BedrockBoot v2.1.11.102 正式版
- 构建时间: 2026-12-05
- 提交 Hash: abcdef12
自上一正式版以来的更新内容：
- fix(ui): 修复进度条 (#155) (45443833)
- 支持代理`

test('summary removes build metadata, rejects a different build or an HTML error page', () => {
  assert.deepEqual(changesFromMarkdown(markdown, '2.1.11.102'), ['修复进度条 (#155)', '支持代理'])
  assert.throws(() => changesFromMarkdown(markdown, '2.1.11.103'))
  assert.throws(() => changesFromMarkdown('<html>error\n- login', '2.1.11.102'))
  assert.throws(() => changesFromMarkdown('404: Not Found', '2.1.11.102'))
})

test('starts all nine summary requests, ignores a mismatched API body and cancels slow requests', async t => {
  let cancelled = false
  const fetch = t.mock.method(globalThis, 'fetch', async (url, { signal }) => {
    if (url.startsWith(api)) return Response.json({ tag_name: 'v1.0.0', body: '- wrong' })
    if (url.startsWith('https://gh.tiouo.cc/')) return new Response(markdown)
    if (url.startsWith('https://raw.githubusercontent.com/')) {
      return new Promise((_, reject) => signal.addEventListener('abort', () => {
        cancelled = true
        reject(signal.reason)
      }))
    }
    return new Response('<html>error</html>')
  })
  const changes = loadChanges(metadata, new AbortController().signal)
  assert.deepEqual(fetch.mock.calls.map(call => call.arguments[0]), [
    api + '/tags/' + tag, ...versionSources('changelog/2.1.11.102.md').map(s => s.url),
  ])
  assert.deepEqual(await changes, ['修复进度条 (#155)', '支持代理'])
  assert.ok(cancelled)
})

test('release body works when all raw sources fail', async t => {
  t.mock.method(globalThis, 'fetch', async url => url.startsWith(api)
    ? Response.json({ ...metadata, body: '**本次更新内容**\n- feat: 新功能' })
    : new Response('Not Found', { status: 404 }))
  assert.deepEqual(await loadChanges(metadata, new AbortController().signal), ['新功能'])
})
