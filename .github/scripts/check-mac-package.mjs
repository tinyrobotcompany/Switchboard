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
  const read = reader(file);
  if (file.length < 32 || read.u32le(0) !== 0xfeedfacf) throw new Error('The server is not a 64-bit Mac program.');
  const cpu = read.u32le(4);
  if (cpu !== CPU[chip]) {
    const actual = Object.keys(CPU).find((key) => CPU[key] === cpu);
    throw new Error(`The server is built for ${actual ? CHIP_NAME[actual] : `CPU 0x${cpu.toString(16)}`}, not ${CHIP_NAME[chip]}.`);
  }
  const signature = codeSignature(read);
  if (!signature) {
    if (chip === 'arm64') throw new Error('The Apple silicon server is not signed, so macOS would refuse to run it.');
    return;
  }
  verifySignature(file, read, signature);
}

/** Bounded reads: anything past the end of the program is a damaged signature, never a bare RangeError. */
function reader(file) {
  const within = (at, size) => {
    if (!Number.isInteger(at) || at < 0 || at + size > file.length) throw new Error('The server signature is damaged: it points past the end of the program.');
    return at;
  };
  return {
    within,
    u8: (at) => file.readUInt8(within(at, 1)),
    u32le: (at) => file.readUInt32LE(within(at, 4)),
    u32be: (at) => file.readUInt32BE(within(at, 4)),
  };
}

function codeSignature(read) {
  const count = read.u32le(16);
  let at = 32;
  for (let i = 0; i < count; i++) {
    const cmd = read.u32le(at);
    const size = read.u32le(at + 4);
    if (size < 8) throw new Error('The server is damaged: a load command has no size.');
    if (cmd === LC_CODE_SIGNATURE) return { offset: read.u32le(at + 8), size: read.u32le(at + 12) };
    at += size;
  }
  return null;
}

function verifySignature(file, read, { offset, size }) {
  const damaged = (what) => new Error(`The server signature is damaged: ${what}.`);
  read.within(offset, size);
  if (read.u32be(offset) !== 0xfade0cc0) throw damaged('no signature blob');
  const length = read.u32be(offset + 4);
  if (length > size) throw damaged('its length exceeds the space the program gives it');
  const blobs = new Map();
  const count = read.u32be(offset + 8);
  for (let i = 0; i < count; i++) {
    const blob = offset + read.u32be(offset + 16 + i * 8);
    const blobLength = read.u32be(blob + 4);
    if (blob + blobLength > offset + length) throw damaged('a part of it lies outside it');
    blobs.set(read.u32be(offset + 12 + i * 8), { at: blob, length: blobLength });
  }
  const directory = blobs.get(0);
  if (!directory || read.u32be(directory.at) !== 0xfade0c02) throw damaged('no code directory');
  const cd = directory.at;
  const hashOffset = read.u32be(cd + 16);
  const special = read.u32be(cd + 24);
  const slots = read.u32be(cd + 28);
  const codeLimit = read.u32be(cd + 32);
  const hashSize = read.u8(cd + 36);
  const algorithm = HASHES[read.u8(cd + 37)];
  const page = 2 ** read.u8(cd + 39);
  if (!algorithm) throw new Error('The server signature uses an unknown hash.');
  if (hashOffset < special * hashSize || hashOffset + slots * hashSize > directory.length) throw damaged('its hash table lies outside the code directory');
  if (codeLimit !== offset) throw new Error('The server signature does not cover the whole program.');
  if (slots !== Math.ceil(codeLimit / page)) throw new Error('The server signature has the wrong number of pages.');
  const hashAt = (slot) => cd + hashOffset + slot * hashSize; // Special slots count down from -1.
  for (let i = 0; i < slots; i++) {
    const actual = createHash(algorithm).update(file.subarray(i * page, Math.min((i + 1) * page, codeLimit))).digest();
    if (!actual.equals(file.subarray(hashAt(i), hashAt(i) + hashSize))) {
      throw new Error(`The server signature does not match page ${i}: the program changed after signing.`);
    }
  }
  // Embedded parts with a special slot (requirements 2, entitlements 5 and 7) must match their hash in the directory.
  for (const slot of [2, 5, 7]) {
    const blob = blobs.get(slot);
    if (!blob || slot > special) continue;
    const actual = createHash(algorithm).update(file.subarray(blob.at, blob.at + blob.length)).digest();
    if (!actual.equals(file.subarray(hashAt(-slot), hashAt(-slot) + hashSize))) {
      throw new Error(`The server signature does not match special slot ${slot}: its requirements or entitlements changed.`);
    }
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
