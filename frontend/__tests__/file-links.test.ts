import { act, renderHook } from '@testing-library/react'
import { beforeEach, describe, expect, test } from 'vitest'
import {
  Editors, editorLink, filePathsIn, forgetEditor, readEditor, resolvePath, useEditor,
} from '../app/_terminal/fileLinks'

const Folder = '/Users/example/Projects/demo'

beforeEach(() => {
  localStorage.clear()
  forgetEditor()
})

describe('the file paths in a terminal line (issue #156)', () => {
  test.each([
    ['Edited frontend/app/page.tsx', 'frontend/app/page.tsx', undefined, undefined],
    ['⏺ Update(frontend/app/page.tsx:12)', 'frontend/app/page.tsx', 12, undefined],
    ['at backend/Session.cs:214:9 in ToSnapshot', 'backend/Session.cs', 214, 9],
    ['see /Users/example/Projects/demo/README.md', '/Users/example/Projects/demo/README.md', undefined, undefined],
    ['wrote ~/.claude/settings.json', '~/.claude/settings.json', undefined, undefined],
    ['./scripts/test.sh failed', './scripts/test.sh', undefined, undefined],
    ['../other/notes.md', '../other/notes.md', undefined, undefined],
    ['Session.cs:42 is the line', 'Session.cs', 42, undefined],
    ['"src/a-b_c.test.tsx"', 'src/a-b_c.test.tsx', undefined, undefined],
  ])('in %j it finds %s', (text, path, line, column) => {
    const [found] = filePathsIn(text)
    expect(found).toEqual({ path, line, column, start: text.indexOf(path), end: text.indexOf(path) + found.text.length, text: found.text })
    expect(text.slice(found.start, found.end)).toBe(found.text)
  })

  test('the line and column are part of the link', () => {
    expect(filePathsIn('at backend/Session.cs:214:9 in')[0].text).toBe('backend/Session.cs:214:9')
  })

  test.each([
    'https://github.com/tinyrobotcompany/Switchboard/pull/155.diff',
    'Switchboard v0.43.0 is out',
    'e.g. and/or i.e.',
    'README.md',
    'Running 412 tests in 3.5 s',
    'a ratio of 1/2.5',
  ])('in %j it finds none', (text) => {
    expect(filePathsIn(text)).toEqual([])
  })

  test('it finds every path on a line', () => {
    expect(filePathsIn('a/b.ts and c/d.ts').map((found) => found.path)).toEqual(['a/b.ts', 'c/d.ts'])
  })
})

describe('where a path points (issue #156)', () => {
  test('a relative path is in the agent\'s folder', () => {
    expect(resolvePath('frontend/app/page.tsx', Folder)).toBe('/Users/example/Projects/demo/frontend/app/page.tsx')
    expect(resolvePath('./scripts/test.sh', Folder)).toBe('/Users/example/Projects/demo/scripts/test.sh')
    expect(resolvePath('../other/notes.md', Folder)).toBe('/Users/example/Projects/other/notes.md')
  })

  test('an absolute path stays as it is, tidied', () => {
    expect(resolvePath('/Users/example/a/./b/../c.md', Folder)).toBe('/Users/example/a/c.md')
  })

  test('~ is the home folder the agent\'s folder is in', () => {
    expect(resolvePath('~/.claude/settings.json', Folder)).toBe('/Users/example/.claude/settings.json')
    expect(resolvePath('~/notes.md', '/home/example/work')).toBe('/home/example/notes.md')
    expect(resolvePath('~/notes.md', '/opt/work')).toBeNull() // No home folder to go by.
  })
})

describe('the editors (issue #156)', () => {
  test('are offered by name, with Don\'t open first', () => {
    expect(Editors.map((editor) => [editor.id, editor.name])).toEqual([
      ['none', "Don't open"], ['vscode', 'VS Code'], ['cursor', 'Cursor'], ['zed', 'Zed'], ['idea', 'IntelliJ IDEA'],
    ])
  })

  test('each opens the file at its line through its own link', () => {
    const file = '/Users/example/My Projects/a.ts'
    expect(editorLink('vscode', file, 12, 3)).toBe('vscode://file/Users/example/My%20Projects/a.ts:12:3')
    expect(editorLink('cursor', file, 12)).toBe('cursor://file/Users/example/My%20Projects/a.ts:12')
    expect(editorLink('zed', file)).toBe('zed://file/Users/example/My%20Projects/a.ts')
    expect(editorLink('idea', file, 12)).toBe('idea://open?file=%2FUsers%2Fexample%2FMy%20Projects%2Fa.ts&line=12')
    expect(editorLink('none', file, 12)).toBeNull()
  })
})

describe('the chosen editor (issue #156)', () => {
  test('is none until chosen, and anything unreadable is none', () => {
    expect(readEditor(null)).toBe('none')
    expect(readEditor('"emacs"')).toBe('none')
    expect(readEditor('{not json')).toBe('none')
    expect(readEditor('"zed"')).toBe('zed')
  })

  test('is kept in this browser across reloads, for every terminal', () => {
    const first = renderHook(() => useEditor())
    act(() => first.result.current[1]('cursor'))
    expect(first.result.current[0]).toBe('cursor')
    expect(localStorage.getItem('switchboard.editor')).toBe('"cursor"')

    forgetEditor() // As a reload does.
    expect(renderHook(() => useEditor()).result.current[0]).toBe('cursor')
  })
})
