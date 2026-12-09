// The release checks a Mac package on Linux before publishing it (Simon, 2026-12-09: no Mac runner in the pipeline).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, writeFileSync, chmodSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { checkPackage, checkSignature } from './check-mac-package.mjs';

const ARM64 = 0x0100000c;
const X64 = 0x01000007;
const PAGE = 4096;

/** A minimal 64-bit Mach-O program, ad-hoc signed the way Apple's tools and .NET sign one. */
function program({ cpu = ARM64, signed = true, tamper = false, body = 3 * PAGE + 100 } = {}) {
  const header = Buffer.alloc(32 + 16);
  header.writeUInt32LE(0xfeedfacf, 0);
  header.writeUInt32LE(cpu, 4);
  header.writeUInt32LE(2, 12); // MH_EXECUTE
  header.writeUInt32LE(signed ? 1 : 0, 16);
  header.writeUInt32LE(signed ? 16 : 0, 20);
  const code = Buffer.concat([header, Buffer.alloc(body, 7)]);
  if (!signed) return code;
  const slots = Math.ceil(code.length / PAGE);
  const cdHeader = 88;
  const cd = Buffer.alloc(cdHeader + slots * 32);
  cd.writeUInt32BE(0xfade0c02, 0);
  cd.writeUInt32BE(cd.length, 4);
  cd.writeUInt32BE(0x20400, 8);
  cd.writeUInt32BE(0x2, 12); // adhoc
  cd.writeUInt32BE(cdHeader, 16); // hashOffset
  cd.writeUInt32BE(0, 24); // nSpecialSlots
  cd.writeUInt32BE(slots, 28);
  cd.writeUInt32BE(code.length, 32); // codeLimit
  cd.writeUInt8(32, 36);
  cd.writeUInt8(2, 37); // SHA-256
  cd.writeUInt8(12, 39); // 4 KiB pages
  for (let i = 0; i < slots; i++) {
    createHash('sha256').update(code.subarray(i * PAGE, Math.min((i + 1) * PAGE, code.length))).digest().copy(cd, cdHeader + i * 32);
  }
  const blob = Buffer.alloc(12 + 8);
  blob.writeUInt32BE(0xfade0cc0, 0);
  blob.writeUInt32BE(blob.length + cd.length, 4);
  blob.writeUInt32BE(1, 8);
  blob.writeUInt32BE(0, 12); // CodeDirectory slot
  blob.writeUInt32BE(blob.length, 16);
  code.writeUInt32LE(0x1d, 32); // LC_CODE_SIGNATURE
  code.writeUInt32LE(16, 36);
  code.writeUInt32LE(code.length, 40);
  code.writeUInt32LE(blob.length + cd.length, 44);
  // The signature hashes the load command too, so it is filled in before hashing: recompute.
  for (let i = 0; i < slots; i++) {
    createHash('sha256').update(code.subarray(i * PAGE, Math.min((i + 1) * PAGE, code.length))).digest().copy(cd, cdHeader + i * 32);
  }
  if (tamper) code[PAGE + 5] ^= 0xff;
  return Buffer.concat([code, blob, cd]);
}

function archive({ version = '1.2.3', chip = 'arm64', server = program(), skip = [], launcher = '#!/bin/sh\nexec true\n' } = {}) {
  const dir = mkdtempSync(join(process.cwd(), '.artifacts/tmp-check-'));
  const root = join(dir, 'pkg');
  const files = {
    'bin/switchboard': launcher,
    'libexec/switchboard-server': server,
    'libexec/appsettings.json': '{}',
    'share/switchboard/ui/index.html': '<html></html>',
    'share/switchboard/VERSION': `${version}\n`,
    'share/switchboard/LICENSE': 'licence',
  };
  for (const [path, content] of Object.entries(files)) {
    if (skip.includes(path)) continue;
    mkdirSync(join(root, path, '..'), { recursive: true });
    writeFileSync(join(root, path), content);
  }
  for (const exe of ['bin/switchboard', 'libexec/switchboard-server']) if (!skip.includes(exe)) chmodSync(join(root, exe), 0o755);
  const tarball = join(dir, `switchboard-${version}-macos-${chip}.tar.gz`);
  execFileSync('tar', ['-czf', tarball, '-C', root, 'bin', 'libexec', 'share']);
  return { tarball, done: () => rmSync(dir, { recursive: true, force: true }) };
}

mkdirSync('.artifacts', { recursive: true });

test('a correctly ad-hoc signed Apple silicon program passes', () => {
  assert.doesNotThrow(() => checkSignature(program(), 'arm64'));
});

test('an Apple silicon program without a signature is refused, as macOS would refuse to run it', () => {
  assert.throws(() => checkSignature(program({ signed: false }), 'arm64'), /not signed/);
});

test('a program changed after signing is refused', () => {
  assert.throws(() => checkSignature(program({ tamper: true }), 'arm64'), /page 1/);
});

test('a program for the other chip is refused', () => {
  assert.throws(() => checkSignature(program({ cpu: X64 }), 'arm64'), /Intel/);
  assert.throws(() => checkSignature(program(), 'x64'), /Apple silicon/);
});

test('an Intel program needs no signature', () => {
  assert.doesNotThrow(() => checkSignature(program({ cpu: X64, signed: false }), 'x64'));
});

test('a complete package of the right version passes', () => {
  const pkg = archive();
  try { assert.doesNotThrow(() => checkPackage(pkg.tarball, '1.2.3', 'arm64')); } finally { pkg.done(); }
});

test('a package with a missing file, the wrong version or a broken start command is refused', () => {
  for (const [options, message] of [
    [{ skip: ['share/switchboard/ui/index.html'] }, /index\.html/],
    [{ skip: ['libexec/appsettings.json'] }, /appsettings/],
    [{ version: '1.2.4' }, /VERSION/],
    [{ launcher: '#!/bin/sh\nif then\n' }, /start command/],
    [{ server: program({ signed: false }) }, /not signed/],
  ]) {
    const pkg = archive(options);
    try { assert.throws(() => checkPackage(pkg.tarball, '1.2.3', 'arm64'), message); } finally { pkg.done(); }
  }
});
