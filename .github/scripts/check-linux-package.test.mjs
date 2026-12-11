// The release checks each Linux package before publishing it (ADR-0009): its files, its version, a server built for the
// right architecture and, where the runner can run it, a server that starts and answers /api/health.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { chmodSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { checkElf, checkPackage, checkStarts } from './check-linux-package.mjs';

const X64 = 0x3e;
const ARM64 = 0xb7;

/** The first bytes of a Linux program: ELF magic, 64-bit, little-endian, an executable for the machine given. */
function elf({ machine = X64, bits = 2, endian = 1, magic = true } = {}) {
  const header = Buffer.alloc(64);
  if (magic) Buffer.from([0x7f, 0x45, 0x4c, 0x46]).copy(header, 0);
  header.writeUInt8(bits, 4);
  header.writeUInt8(endian, 5);
  header.writeUInt16LE(2, 16); // ET_EXEC
  header.writeUInt16LE(machine, 18);
  return header;
}

function scratch() {
  mkdirSync('.artifacts', { recursive: true });
  return mkdtempSync(join(process.cwd(), '.artifacts/linux-check-test-'));
}

/** A package as scripts/package.sh lays it out, with the server given; returns the archive's path. */
function archive({ server = elf(), version = '1.2.3', omit = [], executable = true } = {}) {
  const dir = scratch();
  const root = join(dir, 'package');
  const files = {
    'bin/switchboard': '#!/bin/sh\necho start\n',
    'libexec/switchboard-server': server,
    'libexec/appsettings.json': '{}',
    'share/switchboard/ui/index.html': '<html></html>',
    'share/switchboard/VERSION': `${version}\n`,
    'share/switchboard/LICENSE': 'licence',
  };
  for (const [path, content] of Object.entries(files)) {
    if (omit.includes(path)) continue;
    mkdirSync(join(root, path, '..'), { recursive: true });
    writeFileSync(join(root, path), content);
  }
  if (executable) {
    for (const path of ['bin/switchboard', 'libexec/switchboard-server']) if (!omit.includes(path)) chmodSync(join(root, path), 0o755);
  }
  const tarball = join(dir, 'switchboard.tar.gz');
  execFileSync('tar', ['-czf', tarball, '-C', root, 'bin', 'libexec', 'share']);
  return { tarball, dir };
}

test('a 64-bit Linux program for the architecture asked passes', () => {
  checkElf(elf({ machine: X64 }), 'x64');
  checkElf(elf({ machine: ARM64 }), 'arm64');
});

test('a program for the other architecture is refused, naming both', () => {
  assert.throws(() => checkElf(elf({ machine: ARM64 }), 'x64'), /built for arm64, not x64/);
  assert.throws(() => checkElf(elf({ machine: X64 }), 'arm64'), /built for x64, not arm64/);
  assert.throws(() => checkElf(elf({ machine: 0x28 }), 'arm64'), /built for machine 0x28, not arm64/);
});

test('anything but a 64-bit little-endian Linux program is refused', () => {
  assert.throws(() => checkElf(elf({ magic: false }), 'x64'), /not a Linux program/);
  assert.throws(() => checkElf(Buffer.from('#!/bin/sh\n'), 'x64'), /not a Linux program/);
  assert.throws(() => checkElf(Buffer.alloc(0), 'x64'), /not a Linux program/);
  assert.throws(() => checkElf(elf({ bits: 1 }), 'x64'), /not a 64-bit/);
  assert.throws(() => checkElf(elf({ endian: 2 }), 'x64'), /not little-endian/);
});

test('a complete package with its version and the right server passes', () => {
  const { tarball, dir } = archive();
  try {
    checkPackage(tarball, '1.2.3', 'x64');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a missing file, a program that cannot run, another version or another architecture is refused', () => {
  const cases = [
    [{ omit: ['share/switchboard/ui/index.html'] }, /no share\/switchboard\/ui\/index.html/],
    [{ omit: ['libexec/appsettings.json'] }, /no libexec\/appsettings.json/],
    [{ executable: false }, /bin\/switchboard is not executable/],
    [{ version: '1.2.4' }, /VERSION says 1.2.4, not 1.2.3/],
    [{ server: elf({ machine: ARM64 }) }, /built for arm64, not x64/],
  ];
  for (const [options, message] of cases) {
    const { tarball, dir } = archive(options);
    try {
      assert.throws(() => checkPackage(tarball, '1.2.3', 'x64'), message);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  }
});

/** A stand-in server: a Node program that serves /api/health on Switchboard__Port, as the real server does. */
const HEALTHY = `#!/usr/bin/env node
import http from 'node:http';
import fs from 'node:fs';
if (!process.argv.some((a) => a.startsWith('--Switchboard:UiRoot=')) || !fs.existsSync('appsettings.json')) process.exit(3);
http.createServer((req, res) => {
  if (req.url === '/api/health') { res.setHeader('content-type', 'application/json'); res.end('{"status":"ok"}'); }
  else { res.statusCode = 404; res.end(); }
}).listen(Number(process.env.Switchboard__Port), '127.0.0.1');
`;

test('a server that starts from libexec and answers /api/health passes, and is stopped afterwards', async () => {
  const { tarball, dir } = archive({ server: HEALTHY });
  try {
    const pid = await checkStarts(tarball, { timeoutMs: 10000 });
    assert.throws(() => process.kill(pid, 0), /ESRCH/, 'the server is still running after the check');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a server that exits at once is refused with what it printed', async () => {
  const { tarball, dir } = archive({ server: '#!/bin/sh\necho "cannot start: missing library" >&2\nexit 1\n' });
  try {
    await assert.rejects(checkStarts(tarball, { timeoutMs: 10000 }), /exited with 1[\s\S]*cannot start: missing library/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a server that never answers /api/health is refused after the time allowed, and stopped', async () => {
  const { tarball, dir } = archive({ server: '#!/bin/sh\nexec sleep 30\n' });
  try {
    await assert.rejects(checkStarts(tarball, { timeoutMs: 1500 }), /did not answer \/api\/health within 1.5 seconds/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
