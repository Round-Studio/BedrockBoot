import { ref } from 'vue'
import { zhCN } from './locales/zh-CN'
import { zhTW } from './locales/zh-TW'
import { enUS } from './locales/en-US'

export type LocaleCode = 'zh-CN' | 'zh-TW' | 'en-US'

export const locales: { code: LocaleCode; label: string }[] = [
  { code: 'zh-CN', label: '中文（简体）' },
  { code: 'zh-TW', label: '中文（繁体）' },
  { code: 'en-US', label: 'English (US)' },
]

const messages: Record<LocaleCode, typeof zhCN> = {
  'zh-CN': zhCN,
  'zh-TW': zhTW,
  'en-US': enUS,
}

const STORAGE_KEY = 'bedrockboot.locale'
const AUTO = 'auto' as const
export type LocaleSetting = LocaleCode | typeof AUTO

const isLocaleCode = (value: string): value is LocaleCode =>
  Object.prototype.hasOwnProperty.call(messages, value)

// 根据系统/浏览器语言检测：zh-TW / zh_HK / zh-Hant / 粤语 → 繁体，en-* → 英语
const systemLocale = (): LocaleCode => {
  const candidates = navigator.languages ?? [navigator.language]
  for (const lang of candidates) {
    const lower = lang.toLowerCase().replace(/_/g, '-')
    if (lower.startsWith('zh')) {
      if (lower.includes('hant') || lower.includes('yue') || /-(tw|hk|mo)(-|$)/.test(lower)) {
        return 'zh-TW'
      }
      return 'zh-CN'
    }
    if (lower.startsWith('en')) return 'en-US'
  }
  return 'zh-CN'
}

const readSaved = (): LocaleSetting | null => {
  try {
    const saved = localStorage.getItem(STORAGE_KEY)
    if (saved && (saved === AUTO || isLocaleCode(saved))) return saved
  } catch {
    // localStorage 不可用时忽略
  }
  return null
}

const resolveLocale = (): LocaleCode => {
  const saved = readSaved()
  // 手动选择过的语言优先，否则跟随系统
  if (saved && saved !== AUTO) return saved
  return systemLocale()
}

export const autoMode = ref<boolean>(readSaved() === null || readSaved() === AUTO)
export const currentLocale = ref<LocaleCode>(resolveLocale())

export const setLocale = (setting: LocaleSetting) => {
  try {
    localStorage.setItem(STORAGE_KEY, setting)
  } catch {
    // localStorage 不可用时忽略
  }
  if (setting === AUTO) {
    autoMode.value = true
    currentLocale.value = systemLocale()
  } else {
    autoMode.value = false
    currentLocale.value = setting
  }
  document.documentElement.lang = currentLocale.value
}

// 初始化 <html lang>
document.documentElement.lang = currentLocale.value

const resolve = (obj: unknown, path: string): string | undefined =>
  path
    .split('.')
    .reduce<any>((acc, key) => (acc == null ? undefined : acc[key]), obj)

// 翻译函数：模板中调用 t() 会跟踪 currentLocale，切换语言后自动更新
export const t = (key: string): string => {
  return (
    resolve(messages[currentLocale.value], key) ??
    resolve(messages['zh-CN'], key) ?? // 缺失键回退到基准语言
    key
  )
}
