import { expect, test, vi } from 'vitest'
import { renderToStaticMarkup } from 'react-dom/server'
import RootLayout, { metadata } from '../app/layout'

// next/font/google only works inside the Next.js compiler; tests get stand-in fonts.
vi.mock('next/font/google', () => ({
  Inter: () => ({ variable: 'font-inter' }),
  JetBrains_Mono: () => ({ variable: 'font-jetbrains' }),
  Fira_Code: () => ({ variable: 'font-fira' }),
  IBM_Plex_Mono: () => ({ variable: 'font-plex' }),
}))

test('the root layout wraps the page in an English, dark html document with the mockup fonts', () => {
  const html = renderToStaticMarkup(<RootLayout params={Promise.resolve({})}><p>child</p></RootLayout>)
  // The terminal fonts Simon can choose (Simon, 2026-12-12), served by Switchboard too.
  expect(html).toMatch(/^<html lang="en" class="font-inter font-jetbrains font-fira font-plex dark/)
  expect(html).toContain('<p>child</p>')
})

test('the browser tab is titled Switchboard', () => {
  expect(metadata.title).toBe('Switchboard')
})
