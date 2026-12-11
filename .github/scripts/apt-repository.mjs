// Builds the apt repository site (ADR-0009): the newest Switchboard versions' .deb files in the pool, a Packages index
// per architecture and dists/stable/Release, which the release then signs with gpg (InRelease, Release.gpg) and publishes
// to tinyrobotcompany/apt. Simon, 2026-12-11: keep the 3 newest versions; older ones stay on their GitHub Releases.
//   node .github/scripts/apt-repository.mjs <previous-pool-dir> <incoming-debs-dir> <out-dir>
import { createHash } from 'node:crypto';
import { copyFileSync, existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { gunzipSync, gzipSync } from 'node:zlib';
import { fileURLToPath } from 'node:url';

export const KEEP = 3;
const ARCHITECTURES = ['amd64', 'arm64'];
const POOL = 'pool/main/s/switchboard';
const NAME = /^switchboard_(\d+\.\d+\.\d+(?:-[0-9A-Za-z.]+)?)_(amd64|arm64)\.deb$/;
const SITE = 'https://tinyrobotcompany.github.io/apt';
const USAGE = 'usage: node .github/scripts/apt-repository.mjs <previous-pool-dir> <incoming-debs-dir> <out-dir>';

/** The control fields of a .deb, by name; a multi-line field keeps its continuation lines. */
export function readControl(file) {
  if (file.subarray(0, 8).toString('latin1') !== '!<arch>\n') throw new Error('not a Debian package (no ar archive)');
  for (let at = 8; at + 60 <= file.length; ) {
    const header = file.subarray(at, at + 60).toString('latin1');
    const name = header.slice(0, 16).trim().replace(/\/$/, '');
    const size = Number(header.slice(48, 58).trim());
    if (name === 'control.tar.gz') return parseControl(controlFrom(gunzipSync(file.subarray(at + 60, at + 60 + size))));
    at += 60 + size + (size % 2);
  }
  throw new Error('not a Debian package (no control.tar.gz)');
}

function controlFrom(tar) {
  for (let at = 0; at + 512 <= tar.length; ) {
    const header = tar.subarray(at, at + 512);
    const name = header.subarray(0, 100).toString('utf8').replace(/\0.*$/s, '');
    const size = parseInt(header.subarray(124, 136).toString('latin1'), 8) || 0;
    if (name === './control' || name === 'control') return tar.subarray(at + 512, at + 512 + size).toString('utf8');
    if (!name) break;
    at += 512 + Math.ceil(size / 512) * 512;
  }
  throw new Error('not a Debian package (no control file)');
}

function parseControl(text) {
  const fields = {};
  let last;
  for (const line of text.split('\n')) {
    if (!line) continue;
    if (line.startsWith(' ') && last) fields[last] += `\n${line}`;
    else {
      const colon = line.indexOf(':');
      last = line.slice(0, colon);
      fields[last] = line.slice(colon + 1).trim();
    }
  }
  return fields;
}

/** Newest first, comparing each number of x.y.z as a number. */
function newestFirst(a, b) {
  const parts = (version) => version.split(/[.-]/).map((part) => (/^\d+$/.test(part) ? Number(part) : part));
  const [x, y] = [parts(a), parts(b)];
  for (let i = 0; i < Math.max(x.length, y.length); i++) {
    if (x[i] === y[i]) continue;
    if (x[i] === undefined) return 1;
    if (y[i] === undefined) return -1;
    return typeof x[i] === 'number' && typeof y[i] === 'number' ? y[i] - x[i] : String(y[i]).localeCompare(String(x[i]));
  }
  return 0;
}

/** The .deb files in a folder, checked against their contents, by name. */
function debsIn(dir) {
  if (!existsSync(dir)) return new Map();
  const found = new Map();
  for (const name of readdirSync(dir).filter((file) => file.endsWith('.deb'))) {
    const match = NAME.exec(name);
    if (!match) throw new Error(`${name} is not named switchboard_<version>_<amd64|arm64>.deb.`);
    const content = readFileSync(join(dir, name));
    let control;
    try { control = readControl(content); } catch (error) { throw new Error(`${name} is ${error.message}.`); }
    if (control.Package !== 'switchboard' || control.Version !== match[1] || control.Architecture !== match[2]) {
      throw new Error(`${name} holds ${control.Package} ${control.Version} for ${control.Architecture}.`);
    }
    found.set(name, { path: join(dir, name), content, control, version: match[1], arch: match[2] });
  }
  return found;
}

const hash = (algorithm, content) => createHash(algorithm).update(content).digest('hex');

/**
 * A release brings one version, for every architecture: the containers that check the site run on amd64 only, so a
 * missing arm64 .deb would otherwise leave arm64 users on an older version of a signed, published site (Codex review
 * of #146).
 */
function checkRelease(release) {
  const versions = new Set([...release.values()].map((deb) => deb.version));
  if (versions.size === 0) throw new Error('the release brings no .deb files');
  if (versions.size > 1) throw new Error(`a release brings one version, not ${[...versions].sort().join(', ')}`);
  const [version] = versions;
  const missing = ARCHITECTURES.filter((arch) => ![...release.values()].some((deb) => deb.arch === arch));
  if (missing.length > 0) throw new Error(`the release of ${version} has no .deb for ${missing.join(', ')}`);
}

/** Writes the site into out and returns the versions kept, newest first. A new .deb replaces a published one of its name. */
export function buildSite({ previous, incoming, out, keep = KEEP, date = new Date() }) {
  const release = debsIn(incoming);
  checkRelease(release);
  const debs = new Map([...debsIn(previous), ...release]);
  const kept = [...new Set([...debs.values()].map((deb) => deb.version))].sort(newestFirst).slice(0, keep);

  mkdirSync(join(out, POOL), { recursive: true });
  writeFileSync(join(out, '.nojekyll'), '');
  const indexes = [];
  for (const arch of ARCHITECTURES) {
    const entries = [...debs.entries()]
      .filter(([, deb]) => deb.arch === arch && kept.includes(deb.version))
      .sort(([, a], [, b]) => newestFirst(a.version, b.version))
      .map(([name, deb]) => {
        copyFileSync(deb.path, join(out, POOL, name));
        const fields = Object.entries(deb.control).map(([field, value]) => `${field}: ${value}`);
        return [...fields, `Filename: ${POOL}/${name}`, `Size: ${deb.content.length}`, `MD5sum: ${hash('md5', deb.content)}`,
          `SHA256: ${hash('sha256', deb.content)}`].join('\n') + '\n';
      });
    const packages = Buffer.from(entries.join('\n'));
    const dir = join(out, `dists/stable/main/binary-${arch}`);
    mkdirSync(dir, { recursive: true });
    for (const [name, content] of [['Packages', packages], ['Packages.gz', gzipSync(packages, { level: 9 })]]) {
      writeFileSync(join(dir, name), content);
      indexes.push({ path: `main/binary-${arch}/${name}`, content });
    }
  }
  const list = (algorithm) => indexes.map((index) => ` ${hash(algorithm, index.content)} ${index.content.length} ${index.path}`).join('\n');
  writeFileSync(join(out, 'dists/stable/Release'), `Origin: Switchboard
Label: Switchboard
Suite: stable
Codename: stable
Date: ${date.toUTCString().replace('GMT', '+0000')}
Architectures: ${ARCHITECTURES.join(' ')}
Components: main
Description: Switchboard, a local dashboard for Claude Code and Codex sessions
MD5Sum:
${list('md5')}
SHA256:
${list('sha256')}
`);
  writeFileSync(join(out, 'index.html'), page(kept));
  return kept;
}

/** The site's page: how to add the repository, trusting its key for this repository only (signed-by), never system-wide. */
function page(versions) {
  return `<!DOCTYPE html>
<html lang="en">
<head><meta charset="utf-8"><title>Switchboard apt repository</title>
<style>body{font:16px/1.5 system-ui,sans-serif;max-width:46rem;margin:3rem auto;padding:0 1rem}pre{background:#f4f4f5;padding:1rem;overflow-x:auto}</style></head>
<body>
<h1>Switchboard apt repository</h1>
<p><a href="https://github.com/tinyrobotcompany/Switchboard">Switchboard</a> for Ubuntu 24.04+ and Debian 13+, on amd64 and arm64.
Add the repository once, trusting its key for this repository only:</p>
<pre>sudo install -d -m 0755 /etc/apt/keyrings
curl -fsSL ${SITE}/switchboard-archive-keyring.gpg | sudo tee /etc/apt/keyrings/switchboard.gpg &gt; /dev/null
echo "deb [signed-by=/etc/apt/keyrings/switchboard.gpg] ${SITE} stable main" | sudo tee /etc/apt/sources.list.d/switchboard.list
sudo apt update
sudo apt install switchboard</pre>
<p>Then run <code>switchboard</code>. New releases come with <code>sudo apt update &amp;&amp; sudo apt upgrade</code>.</p>
<p>Versions here: ${versions.join(', ')}. Older ones are attached to their
<a href="https://github.com/tinyrobotcompany/Switchboard/releases">GitHub releases</a>.</p>
</body>
</html>
`;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [previous, incoming, out] = process.argv.slice(2);
  if (!previous || !incoming || !out) {
    console.error(USAGE);
    process.exit(2);
  }
  try {
    console.log(`apt repository built with Switchboard ${buildSite({ previous, incoming, out }).join(', ')}.`);
  } catch (error) {
    console.error(error.message);
    process.exit(1);
  }
}
