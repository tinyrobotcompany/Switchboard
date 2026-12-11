// Builds the Debian package for the apt repository (ADR-0009) from a Linux release package (scripts/package.sh). It
// writes the .deb itself, an ar archive of debian-binary, control.tar.gz and data.tar.gz, so it builds the same on a Mac
// (the pre-commit hook) as on the release runner; dpkg and apt check the result in clean containers before publishing.
//   node .github/scripts/build-deb.mjs <switchboard-<version>-linux-<arch>.tar.gz> <version> <amd64|arm64> <out-dir>
// Installs the package under /usr/lib/switchboard and a /usr/bin/switchboard command that runs it.
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { lstatSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { gzipSync } from 'node:zlib';
import { fileURLToPath } from 'node:url';

const ARCHITECTURES = ['amd64', 'arm64'];
const PREFIX = 'usr/lib/switchboard';
const USAGE = 'usage: node .github/scripts/build-deb.mjs <switchboard-<version>-linux-<arch>.tar.gz> <version> <amd64|arm64> <out-dir>';

/** The control file; the values are checked first, so nothing but a version and an architecture reaches it. */
export function controlFile({ version, arch, installedSizeKiB }) {
  if (!/^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$/.test(version ?? '')) throw new Error(`Not a release version: ${version}`);
  if (!ARCHITECTURES.includes(arch)) throw new Error(`Not a Debian architecture this package is built for: ${arch}`);
  return `Package: switchboard
Version: ${version}
Architecture: ${arch}
Maintainer: Tiny Robot Company <https://github.com/tinyrobotcompany/Switchboard/issues>
Installed-Size: ${installedSizeKiB}
Depends: tmux (>= 3.4), libc6, libstdc++6, libgcc-s1, libssl3t64 | libssl3, ca-certificates
Section: devel
Priority: optional
Homepage: https://github.com/tinyrobotcompany/Switchboard
Description: Local dashboard for your Claude Code and Codex sessions
 Switchboard shows every Claude Code and Codex session on this computer on one
 page in Google Chrome, and runs agents in its own tmux server. Run switchboard
 to start it.
`;
}

/** Every entry under the folder, each folder before its contents, in a stable order. */
function walk(root, relative = '') {
  const entries = [];
  for (const name of readdirSync(join(root, relative)).sort()) {
    const path = relative ? `${relative}/${name}` : name;
    const stat = lstatSync(join(root, path));
    if (stat.isDirectory()) entries.push({ path, directory: true }, ...walk(root, path));
    else if (stat.isFile()) entries.push({ path, content: readFileSync(join(root, path)), executable: (stat.mode & 0o111) !== 0 });
    else throw new Error(`The release package holds ${path}, which is neither a file nor a folder.`);
  }
  return entries;
}

/** A ustar archive, owned by root; paths longer than 100 characters go into the prefix field. */
function tar(entries, mtime) {
  const blocks = [];
  for (const entry of entries) {
    const name = entry.directory ? `./${entry.path}/` : `./${entry.path}`;
    const header = Buffer.alloc(512);
    let [prefix, base] = ['', name];
    if (Buffer.byteLength(name) > 100) {
      const split = [...name.matchAll(/\//g)].map((m) => m.index).reverse().find((at) => at <= 155 && Buffer.byteLength(name.slice(at + 1)) <= 100);
      if (split === undefined) throw new Error(`The path ${name} is too long for a ustar archive.`);
      [prefix, base] = [name.slice(0, split), name.slice(split + 1)];
    }
    const size = entry.directory ? 0 : entry.content.length;
    const octal = (value, length) => `${value.toString(8).padStart(length - 1, '0')}\0`;
    header.write(base, 0, 100, 'utf8');
    header.write(octal(entry.directory || entry.executable ? 0o755 : 0o644, 8), 100);
    header.write(octal(0, 8), 108);
    header.write(octal(0, 8), 116);
    header.write(octal(size, 12), 124);
    header.write(octal(mtime, 12), 136);
    header.write('        ', 148);
    header.write(entry.directory ? '5' : '0', 156);
    header.write('ustar\0', 257);
    header.write('00', 263);
    header.write('root', 265);
    header.write('root', 297);
    header.write(prefix, 345, 155, 'utf8');
    let sum = 0;
    for (const byte of header) sum += byte;
    header.write(`${sum.toString(8).padStart(6, '0')}\0 `, 148);
    blocks.push(header);
    if (size) blocks.push(entry.content, Buffer.alloc((512 - (size % 512)) % 512));
  }
  blocks.push(Buffer.alloc(1024));
  return gzipSync(Buffer.concat(blocks), { level: 9 });
}

/** An ar archive, as dpkg reads it: members in the order given. */
function ar(members, mtime) {
  const parts = [Buffer.from('!<arch>\n')];
  for (const { name, content } of members) {
    const field = (value, length) => String(value).padEnd(length, ' ');
    parts.push(Buffer.from(`${field(name, 16)}${field(mtime, 12)}${field(0, 6)}${field(0, 6)}${field(100644, 8)}${field(content.length, 10)}\`\n`, 'latin1'));
    parts.push(content);
    if (content.length % 2) parts.push(Buffer.from('\n'));
  }
  return Buffer.concat(parts);
}

/** Writes switchboard_<version>_<arch>.deb into out and returns its path. */
export function buildDeb({ tarball, version, arch, out }) {
  controlFile({ version, arch, installedSizeKiB: 0 }); // Refuses a bad version or architecture before any work.
  mkdirSync('.artifacts', { recursive: true });
  const work = mkdtempSync(join(process.cwd(), '.artifacts/deb-build-'));
  try {
    execFileSync('tar', ['-xzf', tarball, '-C', work]);
    const packaged = readFileSync(join(work, 'share/switchboard/VERSION'), 'utf8').trim();
    if (packaged !== version) throw new Error(`share/switchboard/VERSION says ${packaged}, not ${version}.`);

    const licence = readFileSync(join(work, 'share/switchboard/LICENSE'));
    const files = [
      ...['usr', 'usr/bin'].map((path) => ({ path, directory: true })),
      { path: 'usr/bin/switchboard', executable: true, content: Buffer.from(`#!/bin/sh\n# Installed by the switchboard package: runs Switchboard from ${PREFIX}.\nexec /${PREFIX}/bin/switchboard "$@"\n`) },
      ...['usr/lib', PREFIX].map((path) => ({ path, directory: true })),
      ...walk(work).map((entry) => ({ ...entry, path: `${PREFIX}/${entry.path}` })),
      ...['usr/share', 'usr/share/doc', 'usr/share/doc/switchboard'].map((path) => ({ path, directory: true })),
      { path: 'usr/share/doc/switchboard/copyright', executable: false,
        content: Buffer.concat([Buffer.from('Switchboard, https://github.com/tinyrobotcompany/Switchboard\nLicense: Apache-2.0\n\n'), licence]) },
    ];
    const mtime = Number(process.env.SOURCE_DATE_EPOCH) || Math.floor(Date.now() / 1000);
    const regular = files.filter((entry) => !entry.directory);
    const installedSizeKiB = Math.ceil(regular.reduce((total, entry) => total + entry.content.length, 0) / 1024);
    const md5sums = regular.map((entry) => `${createHash('md5').update(entry.content).digest('hex')}  ${entry.path}\n`).join('');
    const control = [
      { path: 'control', executable: false, content: Buffer.from(controlFile({ version, arch, installedSizeKiB })) },
      { path: 'md5sums', executable: false, content: Buffer.from(md5sums) },
    ];

    mkdirSync(out, { recursive: true });
    const deb = join(out, `switchboard_${version}_${arch}.deb`);
    writeFileSync(deb, ar([
      { name: 'debian-binary', content: Buffer.from('2.0\n') },
      { name: 'control.tar.gz', content: tar(control, mtime) },
      { name: 'data.tar.gz', content: tar(files, mtime) },
    ], mtime));
    return deb;
  } finally {
    rmSync(work, { recursive: true, force: true });
  }
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [tarball, version, arch, out] = process.argv.slice(2);
  if (!tarball || !version || !arch || !out) {
    console.error(USAGE);
    process.exit(2);
  }
  try {
    console.log(buildDeb({ tarball, version, arch, out }));
  } catch (error) {
    console.error(error.message);
    process.exit(1);
  }
}
