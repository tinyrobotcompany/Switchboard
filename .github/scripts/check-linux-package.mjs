// Checks a Linux release package before it is published (ADR-0009): the files the installers use, its version, a server
// built for the right architecture and, with --start, a server that starts from the package and answers /api/health.
// --start needs a runner of the package's own architecture.
//   node .github/scripts/check-linux-package.mjs <archive.tar.gz> <version> <x64|arm64> [--start]
import { execFileSync, spawn } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, statSync } from 'node:fs';
import { createServer } from 'node:net';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';

const MACHINE = { x64: 0x3e, arm64: 0xb7 };
const FILES = ['bin/switchboard', 'libexec/switchboard-server', 'libexec/appsettings.json', 'share/switchboard/ui/index.html',
  'share/switchboard/VERSION', 'share/switchboard/LICENSE'];

/** Throws unless the file is a 64-bit little-endian Linux program for the architecture. */
export function checkElf(file, arch) {
  if (file.length < 20 || file.readUInt32BE(0) !== 0x7f454c46) throw new Error('The server is not a Linux program.');
  if (file.readUInt8(4) !== 2) throw new Error('The server is not a 64-bit Linux program.');
  if (file.readUInt8(5) !== 1) throw new Error('The server is not little-endian.');
  const machine = file.readUInt16LE(18);
  if (machine !== MACHINE[arch]) {
    const actual = Object.keys(MACHINE).find((key) => MACHINE[key] === machine) ?? `machine 0x${machine.toString(16)}`;
    throw new Error(`The server is built for ${actual}, not ${arch}.`);
  }
}

function unpack(tarball) {
  mkdirSync('.artifacts', { recursive: true });
  const dir = mkdtempSync(join(process.cwd(), '.artifacts/linux-package-check-'));
  execFileSync('tar', ['-xzf', tarball, '-C', dir]);
  return dir;
}

/** Throws unless the archive holds every file, executable where needed, the version and a server for the architecture. */
export function checkPackage(tarball, version, arch) {
  const dir = unpack(tarball);
  try {
    for (const path of FILES) if (!existsSync(join(dir, path))) throw new Error(`The package has no ${path}.`);
    for (const path of ['bin/switchboard', 'libexec/switchboard-server']) {
      if (!(statSync(join(dir, path)).mode & 0o100)) throw new Error(`${path} is not executable.`);
    }
    const packaged = readFileSync(join(dir, 'share/switchboard/VERSION'), 'utf8').trim();
    if (packaged !== version) throw new Error(`share/switchboard/VERSION says ${packaged}, not ${version}.`);
    try { execFileSync('sh', ['-n', join(dir, 'bin/switchboard')], { stdio: 'pipe' }); } catch {
      throw new Error('The start command (bin/switchboard) is not a valid shell script.');
    }
    checkElf(readFileSync(join(dir, 'libexec/switchboard-server')), arch);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

function freePort() {
  return new Promise((resolve, reject) => {
    const server = createServer();
    server.once('error', reject);
    server.listen(0, '127.0.0.1', () => { const { port } = server.address(); server.close(() => resolve(port)); });
  });
}

/**
 * Starts the packaged server as the start command does (from libexec/, with the packaged page), with its own state
 * folder, and waits for /api/health. Stops it either way. Resolves to the server's process id.
 */
export async function checkStarts(tarball, { timeoutMs = 30000 } = {}) {
  const dir = unpack(tarball);
  const port = await freePort();
  const server = spawn(join(dir, 'libexec/switchboard-server'), [`--Switchboard:UiRoot=${join(dir, 'share/switchboard/ui')}`], {
    cwd: join(dir, 'libexec'),
    env: { ...process.env, Switchboard__Port: String(port), Switchboard__StateDirectory: join(dir, 'state'), Switchboard__UpdateCheck: 'false' },
    stdio: ['ignore', 'pipe', 'pipe'],
  });
  let output = '';
  server.stdout.on('data', (chunk) => { output += chunk; });
  server.stderr.on('data', (chunk) => { output += chunk; });
  let exit = null;
  const exited = new Promise((resolve) => server.once('exit', (code, signal) => { exit = { code, signal }; resolve(); }));
  try {
    const deadline = Date.now() + timeoutMs;
    while (Date.now() < deadline) {
      if (exit) throw new Error(`The server exited with ${exit.code ?? exit.signal} before answering /api/health:\n${output.trim()}`);
      try {
        const response = await fetch(`http://127.0.0.1:${port}/api/health`, { signal: AbortSignal.timeout(1000) });
        if (response.ok && (await response.json()).status === 'ok') return server.pid;
      } catch { /* Not listening yet. */ }
      await delay(200);
    }
    throw new Error(`The server did not answer /api/health within ${timeoutMs / 1000} seconds:\n${output.trim()}`);
  } finally {
    if (!exit) { server.kill('SIGTERM'); await Promise.race([exited, delay(5000)]); }
    if (!exit) { server.kill('SIGKILL'); await exited; }
    rmSync(dir, { recursive: true, force: true });
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [tarball, version, arch, flag] = process.argv.slice(2);
  if (!tarball || !version || !MACHINE[arch] || (flag && flag !== '--start')) {
    console.error('usage: node .github/scripts/check-linux-package.mjs <archive.tar.gz> <version> <x64|arm64> [--start]');
    process.exit(2);
  }
  try {
    checkPackage(tarball, version, arch);
    if (flag) await checkStarts(tarball);
    console.log(`${tarball}: complete, version ${version}, ${arch} server${flag ? ' started and answered /api/health' : ' present'}.`);
  } catch (error) {
    console.error(`${tarball}: ${error.message}`);
    process.exit(1);
  }
}
