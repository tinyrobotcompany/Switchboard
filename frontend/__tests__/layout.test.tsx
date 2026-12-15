import { expect, test, vi } from 'vitest'
import { renderToStaticMarkup } from 'react-dom/server'
import { readFileSync } from 'node:fs'
import RootLayout, { metadata } from '../app/layout'

// next/font/google only works inside the Next.js compiler; tests get stand-in fonts.
vi.mock('next/font/google', () => ({
  Inter: () => ({ variable: 'font-inter' }),
  JetBrains_Mono: () => ({ variable: 'font-jetbrains' }),
  Fira_Code: () => ({ variable: 'font-fira' }),
  IBM_Plex_Mono: () => ({ variable: 'font-plex' }),
}))

test('the interface uses the system font and keeps all selectable terminal fonts', () => {
  const html = renderToStaticMarkup(<RootLayout params={Promise.resolve({})}><p>child</p></RootLayout>)
  // The terminal fonts Simon can choose (Simon, 2026-12-12), served by Switchboard too.
  expect(html).toMatch(/^<html lang="en" class="font-jetbrains font-fira font-plex dark/)
  expect(html).toContain('font-sans')
  const styles = readFileSync(`${import.meta.dirname}/../app/globals.css`, 'utf8')
  expect(styles).toMatch(/--font-sans:\s*system-ui,\s*sans-serif;/)
  expect(html).toContain('<p>child</p>')
})

test('the browser tab is titled Switchboard', () => {
  expect(metadata.title).toBe('Switchboard')
})
