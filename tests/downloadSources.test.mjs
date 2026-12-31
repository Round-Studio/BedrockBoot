import assert from 'node:assert/strict'
import test from 'node:test'
import { checkSource, downloadItems, downloadSources } from '../src/downloadSources.ts'

const route = 'Round-Studio/BedrockBoot/releases/download/v2.1.11.102/BedrockBoot%20win.exe'
const file = 'https://github.com/' + route
const signal = new AbortController().signal

const linux = { name: 'BedrockBoot-x86_64-linux.AppImage', browser_download_url: 'linux' }
const windows = { name: 'BedrockBoot-x86_64-win.exe', browser_download_url: 'windows' }

test('Windows browsers see Windows first without changing release data or download targets', () => {
  const assets = [linux, windows]
  const items = downloadItems(assets, 'Mozilla/5.0 (Windows NT 10.0; Win64; x64)')
  assert.deepEqual(items.map(item => item.platform), ['Windows', 'Linux', 'macOS'])
  assert.equal(items[0].asset, windows)
  assert.equal(items[1].asset, linux)
  assert.deepEqual(assets, [linux, windows])
})

test('other browsers keep the published order and unrelated files have no platform label', () => {
  const checksum = { name: 'BedrockBoot-x86_64-win.exe.sha256', browser_download_url: 'checksum' }
  const assets = [linux, windows, checksum]
  for (const ua of ['Mozilla/5.0 (X11; Linux x86_64)', 'Mozilla/5.0 (iPhone; CPU iPhone OS)', '']) {
    const items = downloadItems(assets, ua)
    assert.deepEqual(items.map(item => item.asset), [...assets, null])
    assert.deepEqual(items.map(item => item.platform), ['Linux', 'Windows', undefined, 'macOS'])
  }
})

test('macOS stays a placeholder until the release contains a real installer', () => {
  const ua = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7)'
  const checksum = { name: 'BedrockBoot.dmg.sha256', browser_download_url: 'checksum' }
  const pending = downloadItems([linux, windows, checksum], ua)
  assert.deepEqual(pending.at(-1), { platform: 'macOS', asset: null })
  for (const name of ['BedrockBoot.dmg', 'BedrockBoot.PKG']) {
    const installer = { name, browser_download_url: 'mac' }
    const items = downloadItems([linux, installer, windows], ua)
    assert.deepEqual(items.map(item => item.platform), ['Linux', 'macOS', 'Windows'])
    assert.equal(items[1].asset, installer)
  }
})

test('uses the selected file, preserving escaped characters and route-only mirror syntax', () => {
  const sources = downloadSources(file)
  assert.equal(sources[0].url, file)
  assert.deepEqual(sources.slice(1, 4).map(s => s.name), ['Round Studio', 'Tianpao（天跑）', 'Tiouo'])
  assert.equal(sources[3].host, 'gh.tiouo.cc')
  assert.equal(sources[1].url, 'https://github1.roundstudio.top/' + file)
  assert.equal(new Set(sources.map(s => s.url)).size, 8)
  for (const { host, url, status } of sources.slice(1)) {
    assert.equal(status, 'checking')
    assert.equal(url, `https://${host}/${host === 'gh.tiouo.cc' ? route : file}`)
  }
})

test('only Round Studio has a donation link', () => {
  const donations = downloadSources(file).filter(source => source.donationUrl)
  assert.deepEqual(donations.map(source => [source.host, source.donationUrl]), [
    ['github1.roundstudio.top', 'https://afdian.com/a/yjq666'],
  ])
})

test('never forwards signed links, other repositories or non-release URLs', () => {
  for (const url of [file + '?token=test', file + '#fragment', file.replace('BedrockBoot', 'Other'),
    file.replace('github.com', 'github.com.invalid'), file.replace('download', 'tag'), 'javascript:alert(1)']) {
    assert.deepEqual(downloadSources(url), [])
  }
})

test('checks headers only and rejects empty, mismatched and error responses', async t => {
  let response
  const fetch = t.mock.method(globalThis, 'fetch', async () => response)
  for (const [status, type, length, expected] of [
    [200, 'application/octet-stream', 64, 'available'],
    [200, 'application/octet-stream', 0, 'unavailable'],
    [200, 'application/octet-stream', 100, 'unavailable'],
    [200, 'text/html; charset=UTF-8', 64, 'unavailable'],
    [200, 'text/plain', 64, 'unavailable'],
    [200, 'application/json', 64, 'unavailable'],
    [404, 'text/plain', 64, 'unavailable'],
    [503, 'text/plain', 64, 'unavailable'],
  ]) {
    response = new Response(null, { status, headers: { 'Content-Type': type, 'Content-Length': String(length) } })
    assert.equal(await checkSource(file, 64, signal), expected)
  }
  for (const call of fetch.mock.calls) {
    const [url, options] = call.arguments
    assert.equal(url, file)
    assert.equal(options.method, 'HEAD')
    assert.equal(options.credentials, 'omit')
  }
})

test('when HEAD is rejected, asks for one byte and cancels even if Range is ignored', async t => {
  let cancelled = 0
  const fetch = t.mock.method(globalThis, 'fetch', async (_url, options) => {
    if (options.method === 'HEAD') return new Response(null, { status: 405 })
    const stream = new ReadableStream({ cancel() { cancelled++ } })
    return new Response(stream, { status: 200, headers: { 'Content-Length': '64' } })
  })
  assert.equal(await checkSource(file, 64, signal), 'available')
  assert.equal(fetch.mock.calls[1].arguments[1].headers.Range, 'bytes=0-0')
  assert.equal(cancelled, 1)
})

test('CORS failures and timeouts do not disable a source', async t => {
  t.mock.method(globalThis, 'fetch', async () => { throw new TypeError('Failed to fetch') })
  assert.equal(await checkSource(file, undefined, signal), 'unknown')
  assert.equal(await checkSource(file, undefined, AbortSignal.abort()), 'timeout')
})
