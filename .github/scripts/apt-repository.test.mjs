// The apt repository site (ADR-0009): the .deb files of the newest versions and the indexes apt reads. The release signs
// dists/stable/Release with gpg afterwards; these tests cover everything that is signed.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { execFileSync, spawnSync } from 'node:child_process';
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync, copyFileSync } from 'node:fs';
import { join } from 'node:path';
import { gunzipSync } from 'node:zlib';
import { fileURLToPath } from 'node:url';
import { buildDeb } from './build-deb.mjs';
import { buildSite, readControl } from './apt-repository.mjs';

const SCRIPT = fileURLToPath(new URL('./apt-repository.mjs', import.meta.url));
const POOL = 'pool/main/s/switchboard';
const DATE = new Date('2026-12-11T10:00:00Z');

function scratch() {
  mkdirSync('.artifacts', { recursive: true });
  return mkdtempSync(join(process.cwd(), '.artifacts/apt-test-'));
}

/** A real .deb of the version and architecture, built as the release builds it. */
function deb(dir, version, arch) {
  const root = join(dir, `src-${version}-${arch}`);
  for (const [path, content] of Object.entries({
    'bin/switchboard': '#!/bin/sh\n', 'libexec/switchboard-server': `server ${version} ${arch}`, 'libexec/appsettings.json': '{}',
    'share/switchboard/ui/index.html': '<html></html>', 'share/switchboard/VERSION': `${version}\n`, 'share/switchboard/LICENSE': 'licence',
  })) {
    mkdirSync(join(root, path, '..'), { recursive: true });
    writeFileSync(join(root, path), content);
  }
  chmodSync(join(root, 'bin/switchboard'), 0o755);
  const tarball = join(dir, `switchboard-${version}-${arch}.tar.gz`);
  execFileSync('tar', ['-czf', tarball, '-C', root, 'bin', 'libexec', 'share']);
  return buildDeb({ tarball, version, arch, out: join(dir, 'built') });
}

/** A folder of .deb files: the release's new ones, or the pool of the site already published. */
function folder(dir, name, debs) {
  const target = join(dir, name);
  mkdirSync(target, { recursive: true });
  for (const file of debs) copyFileSync(file, join(target, file.split('/').pop()));
  return target;
}

const sha256 = (content) => createHash('sha256').update(content).digest('hex');

test('readControl reads the control fields of a .deb', () => {
  const dir = scratch();
  try {
    const control = readControl(readFileSync(deb(dir, '1.2.3', 'arm64')));
    assert.equal(control.Package, 'switchboard');
    assert.equal(control.Version, '1.2.3');
    assert.equal(control.Architecture, 'arm64');
    assert.match(control.Depends, /tmux \(>= 3\.4\)/);
    assert.match(control.Description, /^Local dashboard.*\n .+/s);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('the site holds the .deb files in the pool and a Packages index per architecture, plain and gzipped', () => {
  const dir = scratch();
  try {
    const incoming = folder(dir, 'incoming', [deb(dir, '1.2.3', 'amd64'), deb(dir, '1.2.3', 'arm64')]);
    const site = join(dir, 'site');
    buildSite({ previous: join(dir, 'none'), incoming, out: site, keep: 3, date: DATE });

    assert.deepEqual(readdirSync(join(site, POOL)).sort(), ['switchboard_1.2.3_amd64.deb', 'switchboard_1.2.3_arm64.deb']);
    for (const arch of ['amd64', 'arm64']) {
      const packages = readFileSync(join(site, `dists/stable/main/binary-${arch}/Packages`), 'utf8');
      const file = readFileSync(join(site, POOL, `switchboard_1.2.3_${arch}.deb`));
      assert.match(packages, /^Package: switchboard$/m);
      assert.match(packages, new RegExp(`^Architecture: ${arch}$`, 'm'));
      assert.match(packages, new RegExp(`^Filename: ${POOL}/switchboard_1\\.2\\.3_${arch}\\.deb$`, 'm'));
      assert.match(packages, new RegExp(`^Size: ${file.length}$`, 'm'));
      assert.match(packages, new RegExp(`^SHA256: ${sha256(file)}$`, 'm'));
      assert.match(packages, /^Depends: tmux \(>= 3\.4\)/m);
      assert.equal(gunzipSync(readFileSync(join(site, `dists/stable/main/binary-${arch}/Packages.gz`))).toString(), packages);
    }
    assert.ok(existsSync(join(site, '.nojekyll')), 'GitHub Pages serves the files as they are');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('the Release file names the suite and lists every index with its size and SHA-256', () => {
  const dir = scratch();
  try {
    const incoming = folder(dir, 'incoming', [deb(dir, '1.2.3', 'amd64'), deb(dir, '1.2.3', 'arm64')]);
    const site = join(dir, 'site');
    buildSite({ previous: join(dir, 'none'), incoming, out: site, keep: 3, date: DATE });
    const release = readFileSync(join(site, 'dists/stable/Release'), 'utf8');

    assert.match(release, /^Origin: Switchboard$/m);
    assert.match(release, /^Suite: stable$/m);
    assert.match(release, /^Codename: stable$/m);
    assert.match(release, /^Components: main$/m);
    assert.match(release, /^Architectures: amd64 arm64$/m);
    assert.match(release, /^Date: Fri, 11 Dec 2026 10:00:00 \+0000$/m);
    for (const arch of ['amd64', 'arm64']) {
      for (const name of ['Packages', 'Packages.gz']) {
        const content = readFileSync(join(site, `dists/stable/main/binary-${arch}/${name}`));
        const line = ` ${sha256(content)} ${content.length} main/binary-${arch}/${name}`;
        assert.ok(release.includes(`${line}\n`), `Release lists ${arch}/${name}`);
      }
    }
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('it keeps the newest versions only, comparing versions as numbers, and drops older ones from the pool and index', () => {
  const dir = scratch();
  try {
    const previous = folder(dir, 'previous', ['0.9.0', '0.10.0', '0.10.1', '0.10.2'].flatMap((v) => [deb(dir, v, 'amd64'), deb(dir, v, 'arm64')]));
    const incoming = folder(dir, 'incoming', [deb(dir, '0.11.0', 'amd64'), deb(dir, '0.11.0', 'arm64')]);
    const site = join(dir, 'site');
    const kept = buildSite({ previous, incoming, out: site, keep: 3, date: DATE });

    assert.deepEqual(kept, ['0.11.0', '0.10.2', '0.10.1']);
    assert.deepEqual(readdirSync(join(site, POOL)).sort(), ['0.10.1', '0.10.2', '0.11.0'].flatMap((v) => [`switchboard_${v}_amd64.deb`, `switchboard_${v}_arm64.deb`]).sort());
    const packages = readFileSync(join(site, 'dists/stable/main/binary-amd64/Packages'), 'utf8');
    assert.deepEqual([...packages.matchAll(/^Version: (.*)$/gm)].map((m) => m[1]), ['0.11.0', '0.10.2', '0.10.1']);
    assert.match(packages, /\n\nPackage: switchboard\n/, 'one blank line between entries');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a release run again replaces its own .deb files rather than listing a version twice', () => {
  const dir = scratch();
  try {
    const previous = folder(dir, 'previous', [deb(dir, '1.2.3', 'amd64'), deb(dir, '1.2.3', 'arm64')]);
    const incoming = folder(dir, 'incoming', [deb(dir, '1.2.3', 'amd64'), deb(dir, '1.2.3', 'arm64')]);
    const site = join(dir, 'site');
    assert.deepEqual(buildSite({ previous, incoming, out: site, keep: 3, date: DATE }), ['1.2.3']);
    const packages = readFileSync(join(site, 'dists/stable/main/binary-amd64/Packages'), 'utf8');
    assert.equal([...packages.matchAll(/^Version: /gm)].length, 1);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

// Codex review of #146: the containers that check the site run on amd64 only, so a release must bring both
// architectures, or arm64 users would be left on an older version by a signed, published site.
test('a release without both architectures, or with more than one version, is refused before anything is written', () => {
  const dir = scratch();
  try {
    const previous = folder(dir, 'previous', [deb(dir, '1.2.2', 'amd64'), deb(dir, '1.2.2', 'arm64')]);
    const cases = [
      [[deb(dir, '1.2.3', 'amd64')], /arm64/],
      [[deb(dir, '1.2.3', 'arm64')], /amd64/],
      [[], /no \.deb/],
      [[deb(dir, '1.2.3', 'amd64'), deb(dir, '1.2.3', 'arm64'), deb(dir, '1.2.4', 'amd64')], /one version/],
    ];
    cases.forEach(([debs, message], i) => {
      const incoming = folder(dir, `incoming-${i}`, debs);
      const site = join(dir, `site-${i}`);
      assert.throws(() => buildSite({ previous, incoming, out: site, keep: 3, date: DATE }), message);
      assert.equal(existsSync(site), false, 'nothing is written for a refused release');
    });
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('a .deb that is not a switchboard package, or whose name does not match its contents, is refused', () => {
  const dir = scratch();
  try {
    const renamed = join(dir, 'renamed');
    mkdirSync(renamed);
    copyFileSync(deb(dir, '1.2.3', 'amd64'), join(renamed, 'switchboard_1.2.4_amd64.deb'));
    assert.throws(() => buildSite({ previous: join(dir, 'none'), incoming: renamed, out: join(dir, 'site'), keep: 3, date: DATE }),
      /switchboard_1\.2\.4_amd64\.deb holds switchboard 1\.2\.3 for amd64/);

    const junk = join(dir, 'junk');
    mkdirSync(junk);
    writeFileSync(join(junk, 'switchboard_1.2.3_amd64.deb'), 'not a deb');
    assert.throws(() => buildSite({ previous: join(dir, 'none'), incoming: junk, out: join(dir, 'site2'), keep: 3, date: DATE }), /not a Debian package/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('run as a command, it builds the site; without its values, it says how to call it', () => {
  const dir = scratch();
  try {
    const incoming = folder(dir, 'incoming', [deb(dir, '1.2.3', 'amd64'), deb(dir, '1.2.3', 'arm64')]);
    const result = spawnSync(process.execPath, [SCRIPT, join(dir, 'none'), incoming, join(dir, 'site')], { encoding: 'utf8' });
    assert.equal(result.status, 0, result.stderr);
    assert.match(result.stdout, /1\.2\.3/);
    assert.ok(existsSync(join(dir, 'site/dists/stable/Release')));

    const usage = spawnSync(process.execPath, [SCRIPT, incoming], { encoding: 'utf8' });
    assert.notEqual(usage.status, 0);
    assert.match(usage.stderr, /usage/);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('the site has a page with the commands that add the repository, trusting its key for it only', () => {
  const dir = scratch();
  try {
    const incoming = folder(dir, 'incoming', [deb(dir, '1.2.3', 'amd64'), deb(dir, '1.2.3', 'arm64')]);
    const site = join(dir, 'site');
    buildSite({ previous: join(dir, 'none'), incoming, out: site, keep: 3, date: DATE });
    const page = readFileSync(join(site, 'index.html'), 'utf8');

    assert.match(page, /<title>Switchboard apt repository<\/title>/);
    assert.ok(page.includes('https://tinyrobotcompany.github.io/apt/switchboard-archive-keyring.gpg'), 'the key is fetched from the site');
    assert.ok(page.includes('/etc/apt/keyrings/switchboard.gpg'));
    assert.ok(page.includes('deb [signed-by=/etc/apt/keyrings/switchboard.gpg] https://tinyrobotcompany.github.io/apt stable main'));
    assert.ok(page.includes('sudo apt install switchboard'));
    assert.match(page, /1\.2\.3/, 'the versions available');
    assert.doesNotMatch(page, /trusted\.gpg\.d|apt-key/, 'never trusted for every repository');
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
