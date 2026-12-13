import assert from 'node:assert/strict'
import test from 'node:test'
import { checkSource, downloadSources } from '../src/downloadSources.ts'

const route = 'Round-Studio/BedrockBoot/releases/download/v2.1.11.102/BedrockBoot%20win.exe'
const file = 'https://github.com/' + route
const signal = new AbortController().signal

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
