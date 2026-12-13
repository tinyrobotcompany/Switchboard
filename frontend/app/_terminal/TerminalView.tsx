'use client'

import '@xterm/xterm/css/xterm.css'
import { useEffect, useRef, useState, type DragEvent, type ReactNode } from 'react'
import AppearanceMenu from './AppearanceMenu'
import FindBar, { type Matches } from './FindBar'
import { findKey, openLink, searchDecorations } from './tools'
import { fontOf, onMac, terminalOptions, textSizeKey, themeOf, useAppearance, type Appearance } from './appearance'
import { dropImages, sendImage } from './drop'
import { openTerminal, type TerminalStatus } from './socket'
import { chosenEditor, editorLink, filePathsIn, resolvePath } from './fileLinks'

/**
 * One agent terminal, live and typeable (PRD CTL-02), shown beside the sidebar. A hidden terminal stays connected, so
 * Simon can move between agents without losing any; `onEnded` tells the page when the agent has ended.
 */
export default function TerminalView({ id, title, agent, directory, needsYou = false, visible, onEnded, actions }: {
  id: string
  title: string
  /** The agent's folder: paths it prints relative to it open from there (issue #156). */
  directory?: string
  /** Which agent runs here, shown by its colour on the header (Simon, 2026-12-12). */
  agent?: 'claudeCode' | 'codex'
  /** The agent is waiting for Simon: said in words, and the terminal frame pulses. */
  needsYou?: boolean
  visible: boolean
  onEnded: () => void
  /** What the page offers for this agent, shown in the terminal's header (for example, ending it). */
  actions?: ReactNode
}) {
  const container = useRef<HTMLDivElement>(null)
  const [status, setStatus] = useState<TerminalStatus>('connecting')
  const shown = useRef<() => void>(() => {})
  const paste = useRef<(text: string) => void>(() => {})
  const [dragging, setDragging] = useState(false)
  const [dropProblem, setDropProblem] = useState<string | null>(null)
  const isVisible = useRef(visible)
  const ended = useRef(onEnded)
  const folder = useRef(directory)
  const [appearance, changeAppearance] = useAppearance(id)
  const opensWith = useRef(appearance)
  // The open terminal, given the appearance Simon chooses while it runs.
  const restyle = useRef<(appearance: Appearance) => void>(() => {})
  // The terminal's search, and the find bar over it (Simon, 2026-12-12).
  const searcher = useRef<{ find(term: string, direction: 'next' | 'previous', typing: boolean): void; clear(): void; focus(): void } | null>(null)
  const [finding, setFinding] = useState(false)
  const [matches, setMatches] = useState<Matches>(null)
  const decorations = useRef(searchDecorations(themeOf(appearance).colors))
  useEffect(() => {
    ended.current = onEnded
    folder.current = directory
  }, [onEnded, directory])

  useEffect(() => {
    // A hidden terminal has no size, so it is fitted to its space again, and takes the keys, when it is shown.
    isVisible.current = visible
    if (visible) shown.current()
  }, [visible])

  useEffect(() => {
    let stopped = false
    let stop = () => {}
    const opening = opensWith.current
    const font = fontFamilyOf(opening)
    // xterm.js measures one character once, so the font must be loaded first, or every line is laid out with the
    // fallback font's widths and drifts. xterm.js needs the browser, so it loads only here, never in the pre-render.
    Promise.all([
      import('@xterm/xterm'), import('@xterm/addon-fit'), import('@xterm/addon-search'), import('@xterm/addon-web-links'),
      import('@xterm/addon-unicode11'), fontLoaded(font),
    ]).then(([{ Terminal }, { FitAddon }, { SearchAddon }, { WebLinksAddon }, { Unicode11Addon }]) => {
      if (stopped || !container.current) return

      // allowProposedApi: the Unicode 11 widths are still a proposed API of xterm.js.
      const terminal = new Terminal({ ...terminalOptions(opening, font), cursorBlink: true, allowProposedApi: true,
        // Links printed as terminal hyperlinks (OSC 8), as Claude Code prints them: opened as the others, never through
        // xterm.js's own handler, which asks with a browser dialog.
        linkHandler: { activate: openLink, allowNonHttpProtocols: false },
      })
      const fit = new FitAddon()
      terminal.loadAddon(fit)
      // Emoji and other wide characters take the width agents expect, so lines stay aligned.
      terminal.loadAddon(new Unicode11Addon())
      terminal.unicode.activeVersion = '11'
      terminal.loadAddon(new WebLinksAddon(openLink))
      terminal.registerLinkProvider(fileLinks(terminal, () => folder.current))
      const search = new SearchAddon()
      terminal.loadAddon(search)
      search.onDidChangeResults(setMatches)
      searcher.current = {
        find: (term, direction, typing) => {
          const options = { incremental: typing, decorations: decorations.current }
          if (direction === 'next') search.findNext(term, options)
          else search.findPrevious(term, options)
        },
        clear: () => search.clearDecorations(),
        focus: () => terminal.focus(),
      }
      terminal.open(container.current)
      fit.fit()
      const close = openTerminal(WebSocket, window.location, id, terminal, (next) => {
        setStatus(next)
        // The agent ended and its terminal closed (issue #24), so the page has nothing left to show for it.
        if (typeof next === 'object' && next.ended) ended.current()
      })
      const refit = () => {
        if (isVisible.current) fit.fit() // A hidden terminal is fitted when it is shown again.
      }
      window.addEventListener('resize', refit)
      // Its own space changes without the window, as when a second terminal opens beside it (split view).
      const resized = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver(refit)
      resized?.observe(container.current)
      terminal.focus()
      const mac = onMac()
      terminal.attachCustomKeyEventHandler((event) => {
        if (findKey(event, mac)) {
          event.preventDefault()
          if (event.type === 'keydown') setFinding(true)
          return false
        }
        const textSize = textSizeKey(event, mac)
        if (!textSize) return true
        // The page would zoom instead: the terminal's own text changes, and the agent never gets the key.
        event.preventDefault()
        if (event.type === 'keydown') changeAppearance(textSize)
        return false
      })
      let styled = opening
      restyle.current = (next) => {
        styled = next
        const family = fontFamilyOf(next)
        // A new font is loaded before xterm.js measures it, as when the terminal opens.
        void fontLoaded(family).then(() => {
          if (stopped || styled !== next) return
          Object.assign(terminal.options, terminalOptions(next, family))
          refit()
        })
      }
      if (opensWith.current !== opening) restyle.current(opensWith.current) // Changed while the terminal opened.
      shown.current = () => {
        fit.fit()
        terminal.focus()
      }
      paste.current = (text) => {
        terminal.paste(text) // As a paste, so the agent reads the paths as dropped files, as in a native terminal.
        terminal.focus()
      }
      stop = () => {
        paste.current = () => {}
        restyle.current = () => {}
        searcher.current = null
        window.removeEventListener('resize', refit)
        resized?.disconnect()
        close()
        terminal.dispose()
      }
      // WebGL draws box and table lines itself, so they join up whatever the font. It is optional, so the terminal
      // opens with the default renderer and switches when, and if, the WebGL code arrives.
      import('@xterm/addon-webgl').then(({ WebglAddon }) => {
        if (stopped) return
        let webgl: { dispose(): void } | undefined
        try {
          const addon = new WebglAddon()
          webgl = addon
          addon.onContextLoss(() => addon.dispose())
          terminal.loadAddon(addon)
        } catch {
          webgl?.dispose() // No WebGL in this browser: free what was made and keep the default renderer.
        }
      }, () => {}) // Its code could not load: the default renderer keeps drawing.
    })

    return () => {
      stopped = true
      stop()
    }
  }, [id, changeAppearance])

  useEffect(() => {
    opensWith.current = appearance
    restyle.current(appearance)
    decorations.current = searchDecorations(themeOf(appearance).colors)
  }, [appearance])
  const background = themeOf(appearance).colors.background

  // Only files are taken: dragged text or links are left to the browser.
  const carriesFiles = (event: DragEvent) => Array.from(event.dataTransfer?.types ?? []).includes('Files')
  const dragOver = (event: DragEvent) => {
    if (!carriesFiles(event)) return
    event.preventDefault()
    event.dataTransfer.dropEffect = 'copy'
    setDragging(true)
  }
  const dragLeave = (event: DragEvent) => {
    if (!(event.relatedTarget instanceof Node && event.currentTarget.contains(event.relatedTarget))) setDragging(false)
  }
  const drop = (event: DragEvent) => {
    if (!carriesFiles(event)) return
    event.preventDefault()
    setDragging(false)
    if (status !== 'live') {
      // Its path would go nowhere: say so rather than keep an image the agent never gets (Codex review of #143).
      setDropProblem('The terminal is not connected, so the image was not given to the agent. Reload the page and drop it again.')
      return
    }
    setDropProblem(null)
    void dropImages(Array.from(event.dataTransfer.files), sendImage, (text) => paste.current(text)).then(setDropProblem)
  }

  return (
    <div className="flex h-full flex-col">
      <div
        data-testid="terminal-header"
        data-agent={agent}
        className={`flex items-center gap-3 whitespace-nowrap border-b border-line bg-surface px-5 py-2 ${agent ? `border-t-[3px] ${agentBorder[agent]}` : ''}`}
      >
        <span className="min-w-0 truncate font-semibold" title={title}>{title}</span>
        {needsYou && <span className="rounded-md bg-attn-tint px-2 py-0.5 text-[13px] font-semibold text-attn">Needs you</span>}
        <div className="flex-auto" />
        {dropProblem && <span role="alert" className="text-[13px] text-attn">{dropProblem}</span>}
        <StatusText status={status} />
        <AppearanceMenu terminal={id} />
        {actions}
      </div>
      <div
        data-testid="terminal-drop-area"
        data-needs-you={needsYou}
        className={`relative min-h-0 flex-1 p-2 ${needsYou ? 'outline outline-2 -outline-offset-2 outline-attn motion-safe:animate-frame-attention' : ''}`}
        style={{ backgroundColor: background }}
        onDragOver={dragOver}
        onDragLeave={dragLeave}
        onDrop={drop}
      >
        <div ref={container} data-testid="terminal" className="h-full w-full" />
        {finding && (
          <FindBar
            matches={matches}
            onFind={(term, direction, typing = false) => searcher.current?.find(term, direction, typing)}
            onClear={() => {
              setMatches(null)
              searcher.current?.clear()
            }}
            onClose={() => {
              setFinding(false)
              setMatches(null)
              searcher.current?.clear()
              searcher.current?.focus()
            }}
          />
        )}
        {dragging && (
          <div style={{ backgroundColor: `${background}cc` }} className="pointer-events-none absolute inset-2 flex items-center justify-center rounded-lg border-2 border-dashed border-accent text-[15px] font-semibold text-accent">
            Drop to give the image to the agent
          </div>
        )}
      </div>
    </div>
  )
}

const agentBorder = { claudeCode: 'border-t-claude', codex: 'border-t-codex' } as const

function StatusText({ status }: { status: TerminalStatus }) {
  if (typeof status === 'object') return <span className="text-[13px] text-attn">{status.closed}</span>

  return (
    <span className="flex items-center gap-1.5 text-[13px] text-muted">
      <span className={`size-2 rounded-full ${status === 'live' ? 'bg-ok' : 'bg-attn'}`} aria-hidden="true" />
      {status === 'live' ? 'Live' : 'Connecting…'}
    </span>
  )
}

/** The CSS font family the page layout loaded for the chosen font, or '' when it is not there. */
function fontFamilyOf(appearance: Appearance): string {
  return getComputedStyle(document.documentElement).getPropertyValue(fontOf(appearance).variable).trim()
}

/** How long the terminal waits for its font before opening anyway: a slow font must never keep it closed. */
const FontWaitMs = 1000

/**
 * Settles once the font's regular and bold faces are loaded, after one second at most, or at once when the browser
 * cannot load the font.
 */
function fontLoaded(font: string): Promise<unknown> {
  if (!font || typeof document.fonts?.load !== 'function') return Promise.resolve()
  let loading: Promise<unknown>
  try {
    loading = Promise.all([document.fonts.load(`13px ${font}`), document.fonts.load(`bold 13px ${font}`)]).catch(() => undefined)
  } catch {
    return Promise.resolve() // For example a font name the browser cannot read.
  }
  return Promise.race([loading, new Promise((resolve) => setTimeout(resolve, FontWaitMs))])
}

type LinkRange = { start: { x: number; y: number }; end: { x: number; y: number } }

/**
 * The file paths on a line of the terminal, as links that open in the editor chosen in Appearance (issue #156). The
 * choice is read when the line is hovered, so a change applies at once; with Don't open, nothing is a link. A path
 * relative to the agent's folder needs that folder.
 */
function fileLinks(
  terminal: { buffer: { active: { getLine(y: number): { translateToString(trimRight?: boolean): string } | undefined } } },
  folderOf: () => string | undefined,
) {
  return {
    provideLinks(y: number, callback: (links: { text: string; range: LinkRange; activate(): void }[] | undefined) => void) {
      const editor = chosenEditor()
      const directory = folderOf()
      const text = editor === 'none' ? undefined : terminal.buffer.active.getLine(y - 1)?.translateToString(true)
      const links = filePathsIn(text ?? '').flatMap((found) => {
        const file = found.path.startsWith('/') || directory ? resolvePath(found.path, directory ?? '/') : null
        const link = file && editorLink(editor, file, found.line, found.column)
        if (!link) return []
        // The editor's own link: the browser hands it to the editor and the page stays.
        return [{ text: found.text, range: { start: { x: found.start + 1, y }, end: { x: found.end, y } }, activate: () => window.open(link, '_self') }]
      })
      callback(links.length > 0 ? links : undefined)
    },
  }
}
