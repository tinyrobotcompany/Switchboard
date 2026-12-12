'use client'

import { useEffect, useId, useRef, useState } from 'react'
import {
  CursorStyles, DefaultAppearance, Fonts, MaxFontSize, MinFontSize, Themes, biggerText, onMac, smallerText, useAppearance,
  type CursorStyle, type FontId,
} from './appearance'

const CursorNames: Record<CursorStyle, string> = { block: 'Block', bar: 'Bar', underline: 'Underline' }

/**
 * The Appearance button of a terminal's header and the panel it opens (Simon, 2026-12-12). Every change applies at
 * once to every terminal, and is kept in this browser.
 */
export default function AppearanceMenu() {
  const [open, setOpen] = useState(false)
  const [appearance, change] = useAppearance()
  const button = useRef<HTMLButtonElement>(null)
  const panel = useRef<HTMLDivElement>(null)
  const id = useId()

  useEffect(() => {
    if (!open) return
    const outside = (event: PointerEvent) => {
      const target = event.target as Node
      if (!panel.current?.contains(target) && !button.current?.contains(target)) setOpen(false)
    }
    document.addEventListener('pointerdown', outside)
    return () => document.removeEventListener('pointerdown', outside)
  }, [open])

  const close = () => {
    setOpen(false)
    button.current?.focus()
  }
  // The panel opens only in the browser, after a click, so the pre-rendered page never needs this.
  const shortcut = open && onMac() ? '⌘' : 'Ctrl'
  const sizeButton = 'rounded border border-line bg-raised px-2.5 py-1 text-text hover:border-accent disabled:opacity-40'

  return (
    <div className="relative">
      <button
        ref={button}
        type="button"
        aria-expanded={open}
        aria-controls={id}
        onClick={() => setOpen((now) => !now)}
        className="rounded border border-line px-2.5 py-1 text-[13px] text-muted hover:border-accent hover:text-text"
      >
        Appearance
      </button>
      {open && (
        <div
          ref={panel}
          id={id}
          role="dialog"
          aria-label="Terminal appearance"
          onKeyDown={(event) => {
            if (event.key === 'Escape') close()
          }}
          className="absolute right-0 top-full z-20 mt-2 w-80 space-y-4 rounded-lg border border-line bg-surface p-4 text-[13px] shadow-xl"
        >
          <fieldset>
            <legend className="mb-2 font-semibold">Theme</legend>
            <div className="grid grid-cols-2 gap-2">
              {Themes.map((theme) => (
                <label
                  key={theme.id}
                  className="flex cursor-pointer items-center gap-2 rounded border border-line p-2 has-[:checked]:border-accent has-[:focus-visible]:outline has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-accent"
                >
                  <input
                    type="radio"
                    name={`${id}-theme`}
                    className="sr-only"
                    checked={appearance.theme === theme.id}
                    onChange={() => change({ theme: theme.id })}
                  />
                  <span
                    aria-hidden="true"
                    className="flex h-6 w-10 items-center justify-center gap-0.5 rounded border border-line"
                    style={{ background: theme.colors.background }}
                  >
                    {[theme.colors.red, theme.colors.green, theme.colors.blue].map((color) => (
                      <span key={color} className="size-1.5 rounded-full" style={{ background: color }} />
                    ))}
                  </span>
                  {theme.name}
                </label>
              ))}
            </div>
          </fieldset>

          <div>
            <div className="mb-2 font-semibold" id={`${id}-size`}>Text size</div>
            <div className="flex items-center gap-2" role="group" aria-labelledby={`${id}-size`}>
              <button type="button" aria-label="Smaller text" className={sizeButton}
                disabled={appearance.fontSize <= MinFontSize} onClick={() => change(smallerText)}>A−</button>
              <span className="w-12 text-center tabular-nums" aria-live="polite">{appearance.fontSize} px</span>
              <button type="button" aria-label="Larger text" className={sizeButton}
                disabled={appearance.fontSize >= MaxFontSize} onClick={() => change(biggerText)}>A+</button>
              <button type="button" className="ml-auto text-muted underline-offset-2 hover:text-text hover:underline"
                disabled={appearance.fontSize === DefaultAppearance.fontSize}
                onClick={() => change({ fontSize: DefaultAppearance.fontSize })}>Default size</button>
            </div>
            <p className="mt-1.5 text-muted">In the terminal: {shortcut} + and {shortcut} −, {shortcut} 0 for the default.</p>
          </div>

          <label className="block">
            <span className="mb-2 block font-semibold">Font</span>
            <select
              value={appearance.font}
              onChange={(event) => change({ font: event.target.value as FontId })}
              className="w-full rounded border border-line bg-raised px-2 py-1.5 text-text"
            >
              {Fonts.map((font) => <option key={font.id} value={font.id}>{font.name}</option>)}
            </select>
          </label>

          <fieldset>
            <legend className="mb-2 font-semibold">Cursor</legend>
            <div className="flex gap-2">
              {CursorStyles.map((cursor) => (
                <label key={cursor} className="flex cursor-pointer items-center gap-1.5">
                  <input type="radio" name={`${id}-cursor`} checked={appearance.cursor === cursor}
                    onChange={() => change({ cursor })} className="accent-[var(--accent)]" />
                  {CursorNames[cursor]}
                </label>
              ))}
            </div>
          </fieldset>

          <p className="text-muted">For every terminal, in this browser.</p>
        </div>
      )}
    </div>
  )
}
