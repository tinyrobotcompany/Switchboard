import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { formula } from './homebrew-formula.mjs';

// The Homebrew recipe for Switchboard (Simon, 2026-12-08: install with Homebrew), written by the release workflow
// into tinyrobotcompany/homebrew-tap for every release.

const SCRIPT = fileURLToPath(new URL('./homebrew-formula.mjs', import.meta.url));
const ARM = 'a'.repeat(64);
const INTEL = 'b'.repeat(64);

test('the recipe downloads the release package for each Mac chip, with its checksum', () => {
  const recipe = formula({ version: '0.25.0', arm64Sha256: ARM, x64Sha256: INTEL });

  assert.match(recipe, /^class Switchboard < Formula$/m);
  assert.match(recipe, /version "0\.25\.0"/);
  assert.match(recipe, /on_arm do\s+url "https:\/\/github\.com\/tinyrobotcompany\/Switchboard\/releases\/download\/v0\.25\.0\/switchboard-0\.25\.0-macos-arm64\.tar\.gz"\s+sha256 "a{64}"/);
  assert.match(recipe, /on_intel do\s+url "https:\/\/github\.com\/tinyrobotcompany\/Switchboard\/releases\/download\/v0\.25\.0\/switchboard-0\.25\.0-macos-x64\.tar\.gz"\s+sha256 "b{64}"/);
});

test('the recipe needs tmux and macOS, installs the start command, and checks the version', () => {
  const recipe = formula({ version: '0.25.0', arm64Sha256: ARM, x64Sha256: INTEL });

  assert.match(recipe, /depends_on "tmux"/);
  assert.match(recipe, /depends_on :macos/);
  assert.match(recipe, /license "Apache-2\.0"/);
  assert.match(recipe, /libexec\.install "bin", "libexec", "share"/); // The archive's root, by name.
  // Pathname#write_exec_script writes a launcher named after its target *inside* the path it is called on, so it must be
  // called on bin itself: on bin/"switchboard" it made bin/switchboard a folder (release run 48119798175, attempt 2).
  assert.match(recipe, /^\s+bin\.write_exec_script libexec\/"bin\/switchboard"$/m);
  assert.doesNotMatch(recipe, /\(bin\/"switchboard"\)\.write_exec_script/);
  assert.match(recipe, /assert_match version\.to_s, shell_output\("#\{bin\}\/switchboard --version"\)/);
});

test('a version or checksum that is not one is refused, so nothing odd reaches the recipe', () => {
  assert.throws(() => formula({ version: 'v0.25.0', arm64Sha256: ARM, x64Sha256: INTEL }), /version/);
  assert.throws(() => formula({ version: '0.25.0"; system "x', arm64Sha256: ARM, x64Sha256: INTEL }), /version/);
  assert.throws(() => formula({ version: '0.25.0', arm64Sha256: 'abc', x64Sha256: INTEL }), /sha256/);
  assert.throws(() => formula({ version: '0.25.0', arm64Sha256: ARM, x64Sha256: 'Z'.repeat(64) }), /sha256/);
});

test('run as a command, it prints the recipe for the workflow to write', () => {
  const result = spawnSync(process.execPath, [SCRIPT, '0.25.0', ARM, INTEL], { encoding: 'utf8' });

  assert.equal(result.status, 0, result.stderr);
  assert.equal(result.stdout, formula({ version: '0.25.0', arm64Sha256: ARM, x64Sha256: INTEL }));
});

test('run without its three values, it fails and says how to call it', () => {
  const result = spawnSync(process.execPath, [SCRIPT, '0.25.0'], { encoding: 'utf8' });

  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /usage/);
});
