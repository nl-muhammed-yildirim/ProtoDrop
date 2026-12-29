import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

import { afterEach, describe, expect, it } from 'vitest'

import i18n from './core/i18n/init'
import { formatDocumentTitle } from './core/i18n/useDocumentTitle'
import { ROUTE_TITLE_KEYS, titleKeyForRoute, type RouteTitleKey } from './routeTitle'
import enBundle from './core/i18n/locales/en.json'
import nlBundle from './core/i18n/locales/nl.json'
import frBundle from './core/i18n/locales/fr.json'
import esBundle from './core/i18n/locales/es.json'
import ptBundle from './core/i18n/locales/pt.json'
import itBundle from './core/i18n/locales/it.json'
import deBundle from './core/i18n/locales/de.json'
import trBundle from './core/i18n/locales/tr.json'

const bundles: Record<string, Record<string, string>> = {
  en: enBundle, nl: nlBundle, fr: frBundle, es: esBundle, pt: ptBundle, it: itBundle, de: deBundle, tr: trBundle,
}

const UUID = '0a1b2c3d-0a1b-0a1b-0a1b-0a1b2c3d4e5f'
const COLLECTION_ID = '0a1b2c3d0a1b0a1b0a1b0a1b2c3d4e5f'
const LINK = 'ab3def5g'
const ORG_ID = '0a1b2c3d0a1b0a1b0a1b0a1b2c3d4e5f'

afterEach(async () => { await i18n.changeLanguage('en') })

// [pathname, search, signedIn, expected key] — one row per App branch, signed-in and signed-out variants (AC-060-3.1/3.2).
const MATRIX: Array<[string, string, boolean, RouteTitleKey]> = [
  ['/unsubscribe/tok', '', false, 'app.title.unsubscribe'],
  ['/unsubscribe/tok', '', true, 'app.title.unsubscribe'],
  ['/auth', '?ml=abc', false, 'app.title.signIn'],
  ['/auth', '?ml=abc', true, 'app.title.signIn'],
  ['/auth', '', false, 'app.title.notFound'],
  ['/account/profile', '', true, 'app.title.profile'],
  ['/account/profile', '', false, 'app.title.signIn'],
  ['/account/plan', '', true, 'app.title.plan'],
  ['/account/plan', '', false, 'app.title.signIn'],
  ['/files', '', true, 'app.title.files'],
  ['/files', '', false, 'app.title.notFound'],
  [`/resend/${UUID}`, '', true, 'app.title.resend'],
  [`/resend/${UUID}`, '', false, 'app.title.notFound'],
  ['/admin/overview', '', true, 'app.title.adminOverview'],
  ['/admin/transfers', '', true, 'app.title.adminTransfers'],
  ['/admin/users', '', true, 'app.title.adminUsers'],
  ['/admin/flags', '', true, 'app.title.adminFlags'],
  ['/admin/suppressions', '', true, 'app.title.adminSuppressions'],
  ['/admin/erasures', '', true, 'app.title.adminErasures'],
  ['/admin/overview', '', false, 'app.title.notFound'],
  ['/admin/erasures', '', false, 'app.title.notFound'],
  ['/admin', '', true, 'app.title.notFound'],
  ['/org/new', '', true, 'app.title.newOrg'],
  ['/org/new', '', false, 'app.title.signIn'],
  [`/org/${ORG_ID}`, '', true, 'app.title.org'],
  [`/org/${ORG_ID}`, '', false, 'app.title.signIn'],
  [`/org/${ORG_ID}/members`, '', true, 'app.title.org'],
  [`/org/${ORG_ID}/members`, '', false, 'app.title.signIn'],
  [`/org/${ORG_ID}/audit`, '', true, 'app.title.org'],
  [`/org/${ORG_ID}/audit`, '', false, 'app.title.signIn'],
  [`/org/${ORG_ID}/workspaces`, '', true, 'app.title.org'],
  [`/org/${ORG_ID}/workspaces`, '', false, 'app.title.signIn'],
  ['/orgs/invite', '', true, 'app.title.orgInvite'],
  ['/orgs/invite', '', false, 'app.title.orgInvite'],
  ['/collections/new', '', true, 'app.title.newCollection'],
  ['/albums/new', '', true, 'app.title.newAlbum'],
  ['/albums/new', '', false, 'app.title.signIn'],
  ['/documents/new', '', true, 'app.title.newDocument'],
  ['/documents/new', '', false, 'app.title.signIn'],
  ['/sign/abcd2345', '', true, 'app.title.documentTracking'],
  ['/sign/abcd2345', '', false, 'app.title.signIn'],
  [`/sign/abcd2345/sign/${'a'.repeat(64)}`, '', false, 'app.title.sign'],
  [`/sign/abcd2345/sign/${'a'.repeat(64)}`, '', true, 'app.title.sign'],
  ['/collections/new', '', false, 'app.title.signIn'],
  [`/collections/${COLLECTION_ID}`, '', true, 'app.title.collection'],
  [`/collections/${COLLECTION_ID}`, '', false, 'app.title.signIn'],
  ['/account', '', true, 'app.title.profile'],
  ['/account/', '', true, 'app.title.profile'],
  ['/account/', '', false, 'app.title.signIn'],
  ['/account/unknown', '', true, 'app.title.signIn'],
  ['/account', '', false, 'app.title.signIn'],
  [`/collect/${LINK}`, '', false, 'app.title.collect'],
  [`/collect/${LINK}`, '', true, 'app.title.collect'],
  [`/t/${LINK}`, '', false, 'app.title.recipient'],
  [`/t/${LINK}`, '', true, 'app.title.recipient'],
  [`/album/${LINK}`, '', false, 'app.title.album'],
  [`/album/${LINK}`, '', true, 'app.title.album'],
  [`/album/${LINK}/contribute/${'a'.repeat(64)}`, '', false, 'app.title.contribute'],
  [`/album/${LINK}/contribute/${'a'.repeat(64)}`, '', true, 'app.title.contribute'],
  [`/albums/${'0'.repeat(32)}`, '', true, 'app.title.albumDetail'],
  [`/albums/${'0'.repeat(32)}`, '', false, 'app.title.signIn'],
  ['/', '', false, 'app.title.home'],
  ['/', '', true, 'app.title.home'],
  ['/no-such-page', '', false, 'app.title.notFound'],
  ['/no-such-page', '', true, 'app.title.notFound'],
]

describe('titleKeyForRoute (AC-060-3.1, AC-060-3.2, EC-060-3.2)', () => {
  it.each(MATRIX)('%s %s signedIn=%s -> %s', (pathname, search, signedIn, expected) => {
    expect(titleKeyForRoute(pathname, search, signedIn)).toBe(expected)
  })

  it('the matrix covers every key except the render-error one', () => {
    const covered = new Set(MATRIX.map((r) => r[3]))
    for (const key of ROUTE_TITLE_KEYS) {
      if (key === 'app.title.error') continue
      expect(covered.has(key), key).toBe(true)
    }
  })
})

describe('title keys in every locale', () => {
  it.each(Object.keys(bundles))('%s has every key, non-empty, no interpolation, never wa.web', (lng) => {
    for (const key of ROUTE_TITLE_KEYS) {
      const value = bundles[lng][key]
      expect(value, `${lng}:${key}`).toBeTruthy()
      expect(value).not.toContain('{{')
      expect(value).not.toContain('wa.web')
    }
  })

  it('en values are pairwise distinct so navigation always changes the title (AC-060-3.2)', () => {
    const values = ROUTE_TITLE_KEYS.map((k) => bundles.en[k])
    expect(new Set(values).size).toBe(values.length)
  })
})

describe('no transfer data in a title (AC-060-3.3)', () => {
  it.each(Object.keys(bundles))('%s recipient and collect titles are generic', async (lng) => {
    await i18n.changeLanguage(lng)
    for (const path of [`/t/${LINK}`, `/collect/${LINK}`]) {
      const title = formatDocumentTitle(titleKeyForRoute(path, '', false))
      expect(title).toMatch(/^[^{}]+ - ProtoDrop$/)
      expect(title).not.toContain(LINK)
    }
  })
})

describe('index.html (AC-060-3.1)', () => {
  it('static title is ProtoDrop, never wa.web', () => {
    const html = readFileSync(fileURLToPath(new URL('../index.html', import.meta.url)), 'utf8')
    expect(html).toContain('<title>ProtoDrop</title>')
    expect(html).not.toContain('wa.web')
  })
})
