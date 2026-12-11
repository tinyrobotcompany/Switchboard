// The Debian package for the apt repository (ADR-0009), built from a release package by build-deb.mjs.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { chmodSync, mkdirSync, mkdtempSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { gunzipSync } from 'node:zlib';
import { fileURLToPath } from 'node:url';
import { buildDeb, controlFile } from './build-deb.mjs';

const SCRIPT = fileURLToPath(new URL('./build-deb.mjs', import.meta.url));
const DEEP = 'share/switchboard/ui/_next/static/chunks/app/a-folder-with-a-long-name/another-long-folder-name/page-0123456789abcdef.js';

function scratch() {
  mkdirSync('.artifacts', { recursive: true });
  return mkdtempSync(join(process.cwd(), '.artifacts/deb-test-'));
}

/** A release package as scripts/package.sh writes it. */
function releasePackage(dir, version = '1.2.3') {
  const root = join(dir, 'package');
  const files = {
    'bin/switchboard': '#!/bin/sh\necho start\n',
    'libexec/switchboard-server': 'server',
    'libexec/appsettings.json': '{}',
    'share/switchboard/ui/index.html': '<html></html>',
    [DEEP]: 'chunk',
    'share/switchboard/VERSION': `${version}\n`,
    'share/switchboard/LICENSE': 'licence',
  };
  for (const [path, content] of Object.entries(files)) {
    mkdirSync(join(root, path, '..'), { recursive: true });
    writeFileSync(join(root, path), content);
  }
  chmodSync(join(root, 'bin/switchboard'), 0o755);
  chmodSync(join(root, 'libexec/switchboard-server'), 0o755);
  const tarball = join(dir, `switchboard-${version}-linux-x64.tar.gz`);
  execFileSync('tar', ['-czf', tarball, '-C', root, 'bin', 'libexec', 'share']);
  return tarball;
}

/** The members of an ar archive, in order: name and content. */
function arMembers(file) {
  assert.equal(file.subarray(0, 8).toString(), '!<arch>\n');
  const members = [];
  let at = 8;
  while (at < file.length) {
    const header = file.subarray(at, at + 60).toString('latin1');
    assert.equal(header.slice(58, 60), '`\n', 'ar header terminator');
    const name = header.slice(0, 16).trim().replace(/\/$/, '');
    const size = Number(header.slice(48, 58).trim());
    members.push({ name, content: file.subarray(at + 60, at + 60 + size) });
    at += 60 + size + (size % 2);
  }
  return members;
}

/** Unpacks a tar.gz member with the system's tar and returns the folder. */
function unpack(dir, name, content) {
  const target = join(dir, name);
  mkdirSync(target, { recursive: true });
  writeFileSync(`${target}.tar.gz`, content);
  execFileSync('tar', ['-xzf', `${target}.tar.gz`, '-C', target]);
  return target;
}

/** The ustar header of every entry in a tar.gz member: name (with prefix), mode, owner, type, link. */
function tarEntries(content) {
  const tar = gunzipSync(content);
  const entries = [];
  for (let at = 0; at + 512 <= tar.length; ) {
    const header = tar.subarray(at, at + 512);
    if (header.every((byte) => byte === 0)) break;
    const field = (start, length) => header.subarray(start, start + length).toString('latin1').replace(/\0.*$/s, '');
    const prefix = field(345, 155);
    const name = prefix ? `${prefix}/${field(0, 100)}` : field(0, 100);
    const size = parseInt(field(124, 12), 8) || 0;
    entries.push({ name, mode: parseInt(field(100, 8), 8), uid: parseInt(field(108, 8), 8), gid: parseInt(field(116, 8), 8),
      type: field(156, 1), uname: field(265, 32), gname: field(297, 32), magic: field(257, 6) });
    at += 512 + Math.ceil(size / 512) * 512;
  }
  return entries;
}

test('the control file names the package, version, architecture, size and what it needs', () => {
  const control = controlFile({ version: '1.2.3', arch: 'amd64', installedSizeKiB: 98765 });

  assert.match(control, /^Package: switchboard$/m);
  assert.match(control, /^Version: 1\.2\.3$/m);
  assert.match(control, /^Architecture: amd64$/m);
  assert.match(control, /^Installed-Size: 98765$/m);
  assert.match(control, /^Maintainer: .+ <.+>$/m);
  assert.match(control, /^Homepage: https:\/\/github\.com\/tinyrobotcompany\/Switchboard$/m);
  // tmux 3.4 is the lowest version the tests run against (ADR-0009); .NET needs the C and C++ runtimes and OpenSSL.
  const depends = control.match(/^Depends: (.*)$/m)[1].split(', ');
  assert.ok(depends.includes('tmux (>= 3.4)'), depends.join(', '));
  for (const library of ['libc6', 'libstdc++6', 'libgcc-s1', 'ca-certificates']) assert.ok(depends.includes(library), library);
  assert.ok(depends.includes('libssl3t64 | libssl3'), depends.join(', '));
  assert.match(control, /^Description: .+\n( .+\n)+$/m);
  assert.ok(control.endsWith('\n'));
});

test('a version or architecture that is not one is refused, so nothing odd reaches the control file', () => {
  // CI builds 0.0.0-ci: a suffix of letters, digits and dots is a valid Debian version and cannot change the file.
  assert.match(controlFile({ version: '0.0.0-ci', arch: 'amd64', installedSizeKiB: 1 }), /^Version: 0\.0\.0-ci$/m);
  for (const version of ['v1.2.3', '1.2', '1.2.3\nDepends: evil', '1.2.3-a b', '1.2.3-', '']) {
    assert.throws(() => controlFile({ version, arch: 'amd64', installedSizeKiB: 1 }), /version/, version);
  }
  for (const arch of ['x64', 'i386', '']) {
    assert.throws(() => controlFile({ version: '1.2.3', arch, installedSizeKiB: 1 }), /architecture/, arch);
  }
});

test('the .deb is an ar archive of debian-binary, control.tar.gz and data.tar.gz, in that order', () => {
  const dir = scratch();
  try {
    const deb = buildDeb({ tarball: releasePackage(dir), version: '1.2.3', arch: 'amd64', out: join(dir, 'dist') });

    assert.equal(deb, join(dir, 'dist', 'switchboard_1.2.3_amd64.deb'));
    const members = arMembers(readFileSync(deb));
    assert.deepEqual(members.map((member) => member.name), ['debian-binary', 'control.tar.gz', 'data.tar.gz']);
    assert.equal(members[0].content.toString(), '2.0\n');
    const control = unpack(dir, 'control', members[1].content);
    assert.match(readFileSync(join(control, 'control'), 'utf8'), /^Version: 1\.2\.3$/m);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('the package installs under /usr/lib/switchboard, with a switchboard command in /usr/bin that runs it', () => {
  const dir = scratch();
  try {
    const deb = buildDeb({ tarball: releasePackage(dir), version: '1.2.3', arch: 'arm64', out: join(dir, 'dist') });
    const data = arMembers(readFileSync(deb))[2].content;
    const root = unpack(dir, 'data', data);

    for (const path of ['bin/switchboard', 'libexec/switchboard-server', 'libexec/appsettings.json', 'share/switchboard/VERSION', DEEP]) {
      assert.ok(statSync(join(root, 'usr/lib/switchboard', path)).isFile(), path);
    }
    for (const path of ['usr/lib/switchboard/bin/switchboard', 'usr/lib/switchboard/libexec/switchboard-server', 'usr/bin/switchboard']) {
      assert.equal(statSync(join(root, path)).mode & 0o777, 0o755, path);
    }
    assert.equal(statSync(join(root, 'usr/lib/switchboard/libexec/appsettings.json')).mode & 0o777, 0o644);
    // A script, not a link: the start command finds the package from its own path (packaging/switchboard).
    const command = readFileSync(join(root, 'usr/bin/switchboard'), 'utf8');
    assert.match(command, /^#!\/bin\/sh\n/);
    assert.match(command, /^exec \/usr\/lib\/switchboard\/bin\/switchboard "\$@"$/m);
    assert.ok(statSync(join(root, 'usr/share/doc/switchboard/copyright')).isFile());
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('every file and folder is owned by root, in ustar format, with folders listed before their contents', () => {
  const dir = scratch();
  try {
    const deb = buildDeb({ tarball: releasePackage(dir), version: '1.2.3', arch: 'amd64', out: join(dir, 'dist') });
    const entries = tarEntries(arMembers(readFileSync(deb))[2].content);

    assert.ok(entries.length > 10);
    for (const entry of entries) {
      assert.equal(entry.magic, 'ustar', entry.name);
      assert.deepEqual([entry.uid, entry.gid, entry.uname, entry.gname], [0, 0, 'root', 'root'], entry.name);
      assert.ok(entry.name.startsWith('./'), entry.name);
    }
    const names = entries.map((entry) => entry.name.replace(/\/$/, ''));
    for (const [i, name] of names.entries()) {
      const parent = name.slice(0, name.lastIndexOf('/'));
      if (parent !== '.' && parent !== '') assert.ok(names.slice(0, i).includes(parent), `${name} before its folder`);
    }
    assert.ok(names.includes(`./usr/lib/switchboard/${DEEP}`), 'a path longer than 100 characters is kept whole');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a release package of another version is refused', () => {
  const dir = scratch();
  try {
    assert.throws(() => buildDeb({ tarball: releasePackage(dir, '1.2.4'), version: '1.2.3', arch: 'amd64', out: join(dir, 'dist') }),
      /VERSION says 1\.2\.4, not 1\.2\.3/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('run as a command, it prints the .deb it wrote; without its values, it says how to call it', () => {
  const dir = scratch();
  try {
    const tarball = releasePackage(dir);
    const result = spawnSync(process.execPath, [SCRIPT, tarball, '1.2.3', 'amd64', join(dir, 'dist')], { encoding: 'utf8' });
    assert.equal(result.status, 0, result.stderr);
    assert.equal(result.stdout.trim(), join(dir, 'dist', 'switchboard_1.2.3_amd64.deb'));

    const usage = spawnSync(process.execPath, [SCRIPT, tarball, '1.2.3'], { encoding: 'utf8' });
    assert.notEqual(usage.status, 0);
    assert.match(usage.stderr, /usage/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
