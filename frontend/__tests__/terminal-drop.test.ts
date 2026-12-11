import { describe, expect, test } from 'vitest'
import { dropImages, typedPath } from '../app/_terminal/drop'

function image(name: string, type = 'image/png') {
  return new File([new Uint8Array([1, 2, 3])], name, { type })
}

function answer(status: number, body: unknown) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

describe('dropping images on an agent', () => {
  test('a path is typed as a native terminal types it, with spaces and quotes escaped', () => {
    expect(typedPath('/Users/simon/.switchboard/drops/a1.png')).toBe('/Users/simon/.switchboard/drops/a1.png')
    expect(typedPath("/Users/Simon Holmes/it's (1).png")).toBe("/Users/Simon\\ Holmes/it\\'s\\ \\(1\\).png")
  })

  test('each image is sent, and all their paths are pasted at once, as a native terminal does', async () => {
    const sent: File[] = []
    const pasted: string[] = []
    const red = image('red.png')
    const blue = image('blue.jpg', 'image/jpeg')

    const problem = await dropImages(
      [red, blue],
      async (file) => { sent.push(file); return answer(201, { path: `/drops/${sent.length}.png` }) },
      (text) => pasted.push(text),
    )

    expect(problem).toBeNull()
    expect(sent).toEqual([red, blue])
    expect(pasted).toEqual(['/drops/1.png /drops/2.png '])
  })

  test('only images are sent; without any, the page says what can be dropped', async () => {
    const sent: File[] = []
    const pasted: string[] = []

    const problem = await dropImages(
      [new File(['x'], 'notes.txt', { type: 'text/plain' })],
      async (file) => { sent.push(file); return answer(201, { path: '/drops/1.png' }) },
      (text) => pasted.push(text),
    )

    expect(problem).toBe('Only images can be dropped on an agent.')
    expect(sent).toEqual([])
    expect(pasted).toEqual([])
  })

  test("Switchboard's refusal is shown, and the images it kept are still pasted", async () => {
    const pasted: string[] = []
    let calls = 0

    const problem = await dropImages(
      [image('ok.png'), image('huge.png')],
      async () => (++calls === 1
        ? answer(201, { path: '/drops/1.png' })
        : answer(413, { error: 'Images over 20 MB cannot be dropped on an agent.' })),
      (text) => pasted.push(text),
    )

    expect(problem).toBe('Images over 20 MB cannot be dropped on an agent.')
    expect(pasted).toEqual(['/drops/1.png '])
  })

  test('when Switchboard cannot be reached, the page says so and pastes nothing', async () => {
    const pasted: string[] = []

    const problem = await dropImages([image('red.png')], async () => { throw new TypeError('Failed to fetch') }, (text) => pasted.push(text))

    expect(problem).toBe('The image could not be sent to Switchboard. Is it still running?')
    expect(pasted).toEqual([])
  })

  test('an answer without a path or an error is still reported', async () => {
    const problem = await dropImages([image('red.png')], async () => new Response('oops', { status: 500 }), () => {})

    expect(problem).toBe('The image could not be sent to Switchboard. Is it still running?')
  })
})
