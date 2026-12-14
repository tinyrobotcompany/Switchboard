import { describe, expect, test } from 'vitest'
import { execFileSync } from 'node:child_process'
import { existsSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { dropFiles, sendFile, typedPath } from '../app/_terminal/drop'

function image(name: string, type = 'image/png') {
  return new File([new Uint8Array([1, 2, 3])], name, { type })
}

function answer(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

describe('dropping files on an agent', () => {
  test('a path is typed as a native terminal types it, with spaces and quotes escaped', () => {
    expect(typedPath('/Users/simon/.switchboard/drops/a1.png')).toBe('/Users/simon/.switchboard/drops/a1.png')
    expect(typedPath("/Users/Simon Holmes/it's (1).png")).toBe("/Users/Simon\\ Holmes/it\\'s\\ \\(1\\).png")
  })

  // Codex review of #163: files keep their own names now, so a name can hold any shell character. Typed as a native
  // terminal types it, a real shell must read it back as exactly one path, the same path, and run nothing.
  test.each([
    'PRD & notes.md',
    'a;b|c<d>e.md',
    '$(touch pwned) `touch pwned` ${HOME}.md',
    "it's \"quoted\" (1) [x] {y} *?!#~.md",
    'back\\slash and\ttab.md',
  ])('a path to "%s" is read back by a shell as that one path, with nothing run', (name) => {
    const path = `/tmp/drops/abc/${name}`

    const read = execFileSync('sh', ['-c', `printf '%s\\0' ${typedPath(path)}`], { cwd: tmpdir() }).toString().split('\0').slice(0, -1)

    expect(read).toEqual([path])
    expect(existsSync(join(tmpdir(), 'pwned'))).toBe(false)
  })

  test('each file is sent, and all their paths are pasted at once, as a native terminal does', async () => {
    const sent: File[] = []
    const pasted: string[] = []
    const red = image('red.png')
    const blue = image('blue.jpg', 'image/jpeg')

    const problem = await dropFiles(
      [red, blue],
      async (file) => { sent.push(file); return answer(201, { path: `/drops/${sent.length}.png` }) },
      (text) => pasted.push(text),
    )

    expect(problem).toBeNull()
    expect(sent).toEqual([red, blue])
    expect(pasted).toEqual(['/drops/1.png /drops/2.png '])
  })

  // Codex review of #143: the browser's type for a dropped file can be empty or generic, depending on where it comes
  // from, so Switchboard judges each file by its bytes and the page sends them all.
  test.each(['', 'application/octet-stream', 'text/plain'])('a file the browser types as "%s" is still sent, for Switchboard to judge', async (type) => {
    const sent: File[] = []
    const pasted: string[] = []
    const file = new File([new Uint8Array([0x89, 0x50])], 'photo.png', { type })

    const problem = await dropFiles([file], async (each) => { sent.push(each); return answer(201, { path: '/drops/1.png' }) }, (text) => pasted.push(text))

    expect(problem).toBeNull()
    expect(sent).toEqual([file])
    expect(pasted).toEqual(['/drops/1.png '])
  })

  // Issue #162: any file, such as a .md, is sent with its own name, which Switchboard cleans and keeps.
  test('a file is sent with its own name, encoded for the address', async () => {
    const calls: { url: string; init?: RequestInit }[] = []
    const real = globalThis.fetch
    globalThis.fetch = (async (url: string, init?: RequestInit) => { calls.push({ url, init }); return answer(201, { path: '/drops/a/PRD.md' }) }) as typeof fetch
    try {
      await sendFile(new File(['# Plan'], 'PRD & notes #1.md', { type: 'text/markdown' }))
    } finally {
      globalThis.fetch = real
    }

    expect(calls).toHaveLength(1)
    expect(calls[0].url).toBe('/api/drops?name=PRD%20%26%20notes%20%231.md')
    expect(calls[0].init?.method).toBe('POST')
  })

  test('a drop without any file sends nothing and pastes nothing', async () => {
    const pasted: string[] = []

    const problem = await dropFiles([], async () => answer(201, { path: '/drops/1.png' }), (text) => pasted.push(text))

    expect(problem).toBeNull()
    expect(pasted).toEqual([])
  })

  test("Switchboard's refusal is shown, and the files it kept are still pasted", async () => {
    const pasted: string[] = []
    let calls = 0

    const problem = await dropFiles(
      [image('ok.png'), image('huge.png')],
      async () => (++calls === 1
        ? answer(201, { path: '/drops/1.png' })
        : answer(413, { error: 'Files over 20 MB cannot be dropped on an agent.' })),
      (text) => pasted.push(text),
    )

    expect(problem).toBe('Files over 20 MB cannot be dropped on an agent.')
    expect(pasted).toEqual(['/drops/1.png '])
  })

  test('when Switchboard cannot be reached, the page says so and pastes nothing', async () => {
    const pasted: string[] = []

    const problem = await dropFiles([image('red.png')], async () => { throw new TypeError('Failed to fetch') }, (text) => pasted.push(text))

    expect(problem).toBe('The file could not be sent to Switchboard. Is it still running?')
    expect(pasted).toEqual([])
  })

  test('an answer without a path or an error is still reported', async () => {
    const problem = await dropFiles([image('red.png')], async () => new Response('oops', { status: 500 }), () => {})

    expect(problem).toBe('The file could not be sent to Switchboard. Is it still running?')
  })
})
