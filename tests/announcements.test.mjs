import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { expiryTime, latestPerType, websiteAnnouncements } from '../src/announcements.ts'

const feed = JSON.parse(readFileSync(new URL('../public/announcements.json', import.meta.url), 'utf8'))
const list = (data, locale = 'zh-CN') => websiteAnnouncements(data, locale, key => key.split('.')[1])

test('the published feed has unique IDs, valid ranges and explicit visibility', () => {
  assert.equal(feed.schemaVersion, 1)
  assert.equal(new Set(feed.announcements.map(a => a.id)).size, feed.announcements.length)
  for (const item of feed.announcements) {
    assert.ok(!Number.isNaN(expiryTime(item.expiresAt)), item.id + ' has an invalid expiresAt')
    assert.ok(item.id.trim() && Number.isFinite(Date.parse(item.publishedAt)))
    assert.ok(['normal', 'notice', 'important', 'critical'].includes(item.severity))
    assert.equal(typeof item.showOnWebsite, 'boolean')
    assert.equal(typeof item.showInLauncher, 'boolean')
    if (item.category === 'changelog') {
      assert.equal(item.severity, 'normal')
      assert.ok(item.targets.length && item.targets.every(target => target.version))
      for (const translation of Object.values(item.translations)) assert.ok(translation.websiteTitle?.trim())
    }
    for (const target of item.targets) {
      assert.ok(['preview', 'release', 'beta'].includes(target.channel))
      for (const key of Object.keys(target).filter(k => k !== 'channel')) {
        assert.ok(['version', 'minVersion', 'maxVersion'].includes(key))
        assert.match(target[key], /^\d+\.\d+\.\d+\.\d+$/)
      }
      assert.ok(!target.version || !(target.minVersion || target.maxVersion))
    }
    for (const locale of ['zh-CN', 'en-US']) {
      assert.ok(item.translations[locale].content && item.translations[locale].title)
      for (const action of item.actions ?? []) assert.ok(action.labels[locale])
    }
  }
  const now = Date.now()
  const publicIds = feed.announcements.filter(a => a.showOnWebsite && expiryTime(a.expiresAt) > now).map(a => a.id)
  assert.deepEqual(websiteAnnouncements(feed, 'zh-CN', key => key, now).map(a => a.id).sort(), publicIds.sort())
})

test('website visibility ignores launcher targeting and preserves version formatting', () => {
  const first = { id: 'warning', showOnWebsite: true, publishedAt: '2026-12-26T03:50:46+08:00',
    severity: 'important', targets: [{ channel: 'preview', maxVersion: '2026.12.20.0603' },
      { channel: 'beta', maxVersion: '2.1.11.102' }],
    translations: { 'zh-CN': { title: '公告', content: '正文' }, 'en-US': { title: 'Notice', content: 'Body' } } }
  const hidden = { ...first, id: 'changelog', severity: 'notice', showOnWebsite: false, showInLauncher: true }
  const data = { schemaVersion: 1, announcements: [first, hidden] }
  assert.deepEqual(list(data).map(item => item.id), ['warning'])
  assert.deepEqual(list(data)[0].targets, ['preview ≤ 2026.12.20.0603', 'beta ≤ 2.1.11.102'])
  assert.equal(list(data, 'en-US')[0].title, 'Notice')
  assert.equal(list(data, 'unknown')[0].title, '公告')

  const release = 'https://github.com/Round-Studio/BedrockBoot/releases'
  const newer = { ...first, id: 'newer', severity: 'notice', showInLauncher: false, publishedAt: '2026-12-27T00:00:00Z',
    actions: [release, 'javascript:alert(1)', 'https://github.com.example.com', 'file:///tmp']
      .map(url => ({ url, labels: { 'zh-CN': 'x' } })) }
  const notices = list({ ...data, announcements: [null, {}, first, newer, { ...first, showOnWebsite: 'true' }] })
  assert.deepEqual(notices.map(item => item.id), ['newer', first.id])
  assert.equal(notices[0].severity, 'notice')
  assert.deepEqual(notices[0].actions.map(a => a.url), [release])
  assert.deepEqual(list(null), [])
  assert.deepEqual(list({ ...data, schemaVersion: 2 }), [])
})

test('home keeps the newest of each type, and the archive retains older public entries', () => {
  const entry = (id, day, severity = 'normal', category = 'announcement') => ({
    id, severity, category, publishedAt: '2026-12-2' + day + 'T00:00:00Z', showOnWebsite: true,
    translations: { 'zh-CN': { title: '感谢更新', websiteTitle: '预览版已发布', content: '更新内容' } },
  })
  const data = { schemaVersion: 1, announcements: [
    entry('previous', 1), entry('latest', 4), entry('other', 3, 'important'),
    entry('notes', 5, 'normal', 'changelog'), entry('old-notes', 2, 'normal', 'changelog'),
    { ...entry('hidden', 6), showOnWebsite: false },
  ] }
  const all = list(data)
  const home = latestPerType(all)
  assert.deepEqual(home.map(item => item.id), ['notes', 'latest', 'other'])
  assert.deepEqual(all.map(item => item.id), ['notes', 'latest', 'other', 'old-notes', 'previous'])
  assert.equal(home[0].type, 'changelog')
  assert.equal(home[0].title, '预览版已发布')
})

test('Afdian buttons require the exact HTTPS origin and no credentials', () => {
  const url = 'https://afdian.com/a/yjq666'
  const actions = [url, 'http://afdian.com/', 'https://afdian.com.invalid/', 'https://user@afdian.com',
    'https://afdian.com:8000', 'blob:https://afdian.com/test'].map(url => ({ url, labels: { 'zh-CN': '打开爱发电' } }))
  const item = { id: 'link', showOnWebsite: true, severity: 'notice', publishedAt: '2026-12-31T00:00:00Z',
    translations: { 'zh-CN': { title: '标题', content: '正文' } }, actions }
  assert.deepEqual(list({ schemaVersion: 1, announcements: [item] })[0].actions, [{ url, label: '打开爱发电' }])
})

test('expired items leave both lists at the exact instant and reveal the preceding notice', () => {
  const item = { id: 'older', showOnWebsite: true, severity: 'normal', publishedAt: '2026-12-30T00:00:00Z',
    translations: { 'zh-CN': { title: '标题', content: '正文' } } }
  const newer = { ...item, id: 'newer', publishedAt: '2026-12-31T13:00:00+08:00', expiresAt: '2027-01-01T00:00:00+08:00' }
  const data = { schemaVersion: 1, announcements: [item, newer, { ...newer, id: 'bad', expiresAt: 'oops' }] }
  const at = Date.parse('2026-12-31T16:00:00Z')
  const before = websiteAnnouncements(data, 'zh-CN', key => key, at - 1)
  const after = websiteAnnouncements(data, 'zh-CN', key => key, at)
  assert.deepEqual(before.map(x => x.id), ['newer', 'older'])
  assert.deepEqual(latestPerType(before).map(x => x.id), ['newer'])
  assert.deepEqual(after.map(x => x.id), ['older'])
  assert.deepEqual(latestPerType(after).map(x => x.id), ['older'])
  assert.equal(expiryTime(null), Infinity)
  for (const value of ['2027-02-30T00:00:00Z', '2027-01-01T00:00:00', '2027-01-01', '', false]) {
    assert.ok(Number.isNaN(expiryTime(value)))
  }
})
