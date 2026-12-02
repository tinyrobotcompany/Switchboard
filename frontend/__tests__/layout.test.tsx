import { expect, test, vi } from 'vitest'
import { renderToStaticMarkup } from 'react-dom/server'
import RootLayout from '../app/layout'

// next/font/google only works inside the Next.js compiler; tests get stand-in fonts.
vi.mock('next/font/google', () => ({
  Geist: () => ({ variable: 'font-sans' }),
  Geist_Mono: () => ({ variable: 'font-mono' }),
}))

test('the root layout wraps the page in an English html document', () => {
  const html = renderToStaticMarkup(<RootLayout params={Promise.resolve({})}><p>child</p></RootLayout>)
  expect(html).toMatch(/^<html lang="en" class="font-sans font-mono/)
  expect(html).toContain('<p>child</p>')
})
