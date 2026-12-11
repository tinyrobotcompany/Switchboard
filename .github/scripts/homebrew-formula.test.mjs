import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { formula } from './homebrew-formula.mjs';

// The Homebrew recipe for Switchboard (Simon, 2026-12-08: install with Homebrew; ADR-0009: on Linux too), written by the
// release workflow into tinyrobotcompany/homebrew-tap for every release.

const SCRIPT = fileURLToPath(new URL('./homebrew-formula.mjs', import.meta.url));
const ARM = 'a'.repeat(64);
const INTEL = 'b'.repeat(64);
const LINUX_ARM = 'c'.repeat(64);
const LINUX_X64 = 'd'.repeat(64);
const SHAS = { macosArm64: ARM, macosX64: INTEL, linuxArm64: LINUX_ARM, linuxX64: LINUX_X64 };

/** The block of the recipe that starts with the line given, up to its matching end. */
function block(recipe, opening) {
  const lines = recipe.split('\n');
  const start = lines.findIndex((line) => line.trim() === opening);
  assert.notEqual(start, -1, `no "${opening}" block`);
  const indent = lines[start].search(/\S/);
  const end = lines.findIndex((line, i) => i > start && line.trim() === 'end' && line.search(/\S/) === indent);
  return lines.slice(start, end + 1).join('\n');
}

test('the recipe downloads the release package for each Mac chip and Linux architecture, with its checksum', () => {
  const recipe = formula({ version: '0.25.0', ...SHAS });
  const download = (name) => `url "https://github.com/tinyrobotcompany/Switchboard/releases/download/v0.25.0/switchboard-0.25.0-${name}.tar.gz"`;
  const has = (text, name, sha) => text.includes(download(name)) && text.includes(`sha256 "${sha}"`);

  assert.match(recipe, /^class Switchboard < Formula$/m);
  assert.match(recipe, /version "0\.25\.0"/);
  const mac = block(recipe, 'on_macos do');
  const linux = block(recipe, 'on_linux do');
  assert.ok(has(block(mac, 'on_arm do'), 'macos-arm64', ARM), mac);
  assert.ok(has(block(mac, 'on_intel do'), 'macos-x64', INTEL), mac);
  assert.ok(has(block(linux, 'on_arm do'), 'linux-arm64', LINUX_ARM), linux);
  assert.ok(has(block(linux, 'on_intel do'), 'linux-x64', LINUX_X64), linux);
  assert.doesNotMatch(linux, /macos/);
  assert.doesNotMatch(mac, /linux/);
});

test('the recipe needs tmux, runs on macOS and Linux (ADR-0009), installs the start command, and checks the version', () => {
  const recipe = formula({ version: '0.25.0', ...SHAS });

  assert.match(recipe, /depends_on "tmux"/);
  assert.doesNotMatch(recipe, /depends_on :(macos|linux)/);
  assert.match(recipe, /license "Apache-2\.0"/);
  assert.match(recipe, /libexec\.install "bin", "libexec", "share"/); // The archive's root, by name.
  // Pathname#write_exec_script writes a launcher named after its target *inside* the path it is called on, so it must be
  // called on bin itself: on bin/"switchboard" it made bin/switchboard a folder (release run 48119798175, attempt 2).
  assert.match(recipe, /^\s+bin\.write_exec_script libexec\/"bin\/switchboard"$/m);
  assert.doesNotMatch(recipe, /\(bin\/"switchboard"\)\.write_exec_script/);
  assert.match(recipe, /assert_match version\.to_s, shell_output\("#\{bin\}\/switchboard --version"\)/);
});

test('a version or checksum that is not one is refused, so nothing odd reaches the recipe', () => {
  assert.throws(() => formula({ version: 'v0.25.0', ...SHAS }), /version/);
  assert.throws(() => formula({ version: '0.25.0"; system "x', ...SHAS }), /version/);
  for (const key of Object.keys(SHAS)) {
    for (const bad of ['abc', 'Z'.repeat(64), undefined]) {
      assert.throws(() => formula({ version: '0.25.0', ...SHAS, [key]: bad }), /sha256/, `${key}: ${bad}`);
    }
  }
});

test('run as a command, it prints the recipe for the workflow to write', () => {
  const result = spawnSync(process.execPath, [SCRIPT, '0.25.0', ARM, INTEL, LINUX_ARM, LINUX_X64], { encoding: 'utf8' });

  assert.equal(result.status, 0, result.stderr);
  assert.equal(result.stdout, formula({ version: '0.25.0', ...SHAS }));
});

test('run without its five values, it fails and says how to call it', () => {
  const result = spawnSync(process.execPath, [SCRIPT, '0.25.0', ARM, INTEL], { encoding: 'utf8' });

  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /usage/);
});
