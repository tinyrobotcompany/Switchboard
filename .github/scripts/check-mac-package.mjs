// Checks a Mac release package on Linux before it is published (Simon, 2026-12-09: no Mac runner in the pipeline).
// The archive must hold what the Homebrew recipe installs, carry its version, and its Apple silicon server must carry a
// valid ad-hoc signature, which macOS requires before it runs a program on Apple silicon: every page hash in the
// signature's CodeDirectory is recomputed from the file.
//   node .github/scripts/check-mac-package.mjs <archive.tar.gz> <version> <arm64|x64>
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdtempSync, readFileSync, rmSync, statSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';

const CPU = { arm64: 0x0100000c, x64: 0x01000007 };
const CHIP_NAME = { arm64: 'Apple silicon', x64: 'Intel' };
const LC_CODE_SIGNATURE = 0x1d;
const HASHES = { 1: 'sha1', 2: 'sha256' };

/** Throws unless the program is a 64-bit Mach-O for the chip and, for Apple silicon, validly signed. */
export function checkSignature(file, chip) {
  if (file.length < 32 || file.readUInt32LE(0) !== 0xfeedfacf) throw new Error('The server is not a 64-bit Mac program.');
  const cpu = file.readUInt32LE(4);
  if (cpu !== CPU[chip]) {
    const actual = Object.keys(CPU).find((key) => CPU[key] === cpu);
    throw new Error(`The server is built for ${actual ? CHIP_NAME[actual] : `CPU 0x${cpu.toString(16)}`}, not ${CHIP_NAME[chip]}.`);
  }
  const signature = codeSignature(file);
  if (!signature) {
    if (chip === 'arm64') throw new Error('The Apple silicon server is not signed, so macOS would refuse to run it.');
    return;
  }
  verifyCodeDirectory(file, signature);
}

function codeSignature(file) {
  const count = file.readUInt32LE(16);
  let at = 32;
  for (let i = 0; i < count; i++) {
    const cmd = file.readUInt32LE(at);
    if (cmd === LC_CODE_SIGNATURE) return { offset: file.readUInt32LE(at + 8), size: file.readUInt32LE(at + 12) };
    at += file.readUInt32LE(at + 4);
  }
  return null;
}

function verifyCodeDirectory(file, { offset, size }) {
  if (offset + size > file.length || file.readUInt32BE(offset) !== 0xfade0cc0) throw new Error('The server signature is damaged.');
  const blobs = file.readUInt32BE(offset + 8);
  let cd = -1;
  for (let i = 0; i < blobs; i++) {
    if (file.readUInt32BE(offset + 12 + i * 8) === 0) cd = offset + file.readUInt32BE(offset + 16 + i * 8);
  }
  if (cd < 0 || file.readUInt32BE(cd) !== 0xfade0c02) throw new Error('The server signature has no code directory.');
  const hashOffset = file.readUInt32BE(cd + 16);
  const slots = file.readUInt32BE(cd + 28);
  const codeLimit = file.readUInt32BE(cd + 32);
  const hashSize = file.readUInt8(cd + 36);
  const algorithm = HASHES[file.readUInt8(cd + 37)];
  const page = 2 ** file.readUInt8(cd + 39);
  if (!algorithm) throw new Error('The server signature uses an unknown hash.');
  if (codeLimit !== offset) throw new Error('The server signature does not cover the whole program.');
  if (slots !== Math.ceil(codeLimit / page)) throw new Error('The server signature has the wrong number of pages.');
  for (let i = 0; i < slots; i++) {
    const actual = createHash(algorithm).update(file.subarray(i * page, Math.min((i + 1) * page, codeLimit))).digest();
    const expected = file.subarray(cd + hashOffset + i * hashSize, cd + hashOffset + (i + 1) * hashSize);
    if (!actual.equals(expected)) throw new Error(`The server signature does not match page ${i}: the program changed after signing.`);
  }
}

/** Throws unless the archive holds the files the recipe installs, the version and a runnable server for the chip. */
export function checkPackage(tarball, version, chip) {
  mkdirSync('.artifacts', { recursive: true });
  const dir = mkdtempSync(join(process.cwd(), '.artifacts/package-check-'));
  try {
    execFileSync('tar', ['-xzf', tarball, '-C', dir]);
    for (const path of ['bin/switchboard', 'libexec/switchboard-server', 'libexec/appsettings.json', 'share/switchboard/ui/index.html',
      'share/switchboard/VERSION', 'share/switchboard/LICENSE']) {
      if (!existsSync(join(dir, path))) throw new Error(`The package has no ${path}.`);
    }
    for (const path of ['bin/switchboard', 'libexec/switchboard-server']) {
      if (!(statSync(join(dir, path)).mode & 0o100)) throw new Error(`${path} is not executable.`);
    }
    const packaged = readFileSync(join(dir, 'share/switchboard/VERSION'), 'utf8').trim();
    if (packaged !== version) throw new Error(`share/switchboard/VERSION says ${packaged}, not ${version}.`);
    try { execFileSync('sh', ['-n', join(dir, 'bin/switchboard')], { stdio: 'pipe' }); } catch {
      throw new Error('The start command (bin/switchboard) is not a valid shell script.');
    }
    checkSignature(readFileSync(join(dir, 'libexec/switchboard-server')), chip);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [tarball, version, chip] = process.argv.slice(2);
  if (!tarball || !version || !CPU[chip]) {
    console.error('usage: node .github/scripts/check-mac-package.mjs <archive.tar.gz> <version> <arm64|x64>');
    process.exit(2);
  }
  try {
    checkPackage(tarball, version, chip);
    console.log(`${tarball}: complete, version ${version}, ${CHIP_NAME[chip]} server ${chip === 'arm64' ? 'validly signed' : 'present'}.`);
  } catch (error) {
    console.error(`${tarball}: ${error.message}`);
    process.exit(1);
  }
}
