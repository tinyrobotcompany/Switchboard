import { expect, test, vi } from 'vitest'
import { renderToStaticMarkup } from 'react-dom/server'
import RootLayout, { metadata } from '../app/layout'

// next/font/google only works inside the Next.js compiler; tests get stand-in fonts.
vi.mock('next/font/google', () => ({
  Inter: () => ({ variable: 'font-inter' }),
  JetBrains_Mono: () => ({ variable: 'font-jetbrains' }),
}))

test('the root layout wraps the page in an English, dark html document with the mockup fonts', () => {
  const html = renderToStaticMarkup(<RootLayout params={Promise.resolve({})}><p>child</p></RootLayout>)
  expect(html).toMatch(/^<html lang="en" class="font-inter font-jetbrains dark/)
  expect(html).toContain('<p>child</p>')
})

test('the browser tab is titled Switchboard', () => {
  expect(metadata.title).toBe('Switchboard')
})
