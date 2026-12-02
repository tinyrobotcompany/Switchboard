#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
SCRIPT="${ROOT}/.github/scripts/changeset-check.sh"

fail() {
  echo "FAIL: $1" >&2
  exit 1
}

new_repo_with_main() {
  local dir
  dir="$(mktemp -d)"
  git -C "$dir" init -q
  git -C "$dir" config user.name "test"
  git -C "$dir" config user.email "test@example.com"
  git -C "$dir" config commit.gpgsign false
  git -C "$dir" branch -m main
  mkdir -p "$dir/.changeset" "$dir/backend"
  echo "# readme" > "$dir/.changeset/README.md"
  echo "init" > "$dir/backend/a.cs"
  git -C "$dir" add .
  git -C "$dir" commit -q -m "init"
  git -C "$dir" checkout -q -b feature/test
  echo "$dir"
}

run_check() {
  local repo="$1" output status=0
  output="$(
    cd "$repo"
    GITHUB_EVENT_NAME="pull_request" GITHUB_BASE_REF="main" bash "$SCRIPT" 2>&1
  )" || status=$?
  # Expected failures must not become GitHub error annotations on a passing job.
  printf '%s\n' "$output" | sed 's/^::error::/(expected) /'
  return "$status"
}

test_full_clone_without_remote_access_passes() {
  # CI checks out a private repository with full history but no credentials,
  # so the check must not fetch when the base ref is already present.
  local remote checkout
  remote="$(new_repo_with_main)"
  echo code >> "$remote/backend/a.cs"
  printf '%s\n' '---' '"switchboard": patch' '---' 'Note.' > "$remote/.changeset/note.md"
  git -C "$remote" add .
  git -C "$remote" commit -q -m 'feature with note'
  checkout="$(mktemp -d)"
  git clone -q --no-single-branch --branch feature/test "file://$remote" "$checkout"
  git -C "$checkout" remote set-url origin "https://invalid.invalid/no-access.git"
  run_check "$checkout" || fail 'full clone without remote access should pass'
}

test_docs_only_change_passes() {
  local repo
  repo="$(new_repo_with_main)"
  mkdir -p "$repo/docs"
  echo "doc" > "$repo/docs/readme.md"
  git -C "$repo" add docs/readme.md
  git -C "$repo" commit -q -m "docs"
  run_check "$repo" || fail "docs-only changes should pass"
}

test_releasable_without_changeset_fails() {
  local repo
  repo="$(new_repo_with_main)"
  echo "code" >> "$repo/backend/a.cs"
  git -C "$repo" add backend/a.cs
  git -C "$repo" commit -q -m "code change"
  if run_check "$repo"; then
    fail "releasable changes without changeset should fail"
  fi
}

test_package_manifest_without_changeset_fails() {
  local repo
  repo="$(new_repo_with_main)"
  echo '{}' > "$repo/package.json"
  git -C "$repo" add package.json
  git -C "$repo" commit -q -m "manifest"
  if run_check "$repo"; then
    fail "package manifest changes without changeset should fail"
  fi
}

test_frontend_change_without_changeset_fails() {
  local repo
  repo="$(new_repo_with_main)"
  mkdir -p "$repo/frontend/app"
  echo "x" > "$repo/frontend/app/page.tsx"
  git -C "$repo" add frontend
  git -C "$repo" commit -q -m "frontend change"
  if run_check "$repo"; then
    fail "frontend changes without changeset should fail"
  fi
}

test_releasable_with_changeset_passes() {
  local repo
  repo="$(new_repo_with_main)"
  echo "code" >> "$repo/backend/a.cs"
  printf '%s\n' '---' '"switchboard": patch' '---' 'Fix.' > "$repo/.changeset/test.md"
  git -C "$repo" add backend/a.cs .changeset/test.md
  git -C "$repo" commit -q -m "code change with changeset"
  run_check "$repo" || fail "releasable changes with changeset should pass"
}

test_non_pr_event_skips() {
  local repo
  repo="$(new_repo_with_main)"
  (cd "$repo" && GITHUB_EVENT_NAME="push" GITHUB_BASE_REF="main" bash "$SCRIPT") || fail "non-PR event should skip"
}

test_remote_main_advance_preserves_merge_base() {
  local remote checkout shallow
  remote="$(new_repo_with_main)"
  echo code >> "$remote/backend/a.cs"
  printf '%s\n' '---' '"switchboard": patch' '---' 'Remote history regression.' > "$remote/.changeset/remote.md"
  git -C "$remote" add .
  git -C "$remote" commit -q -m 'feature with note'
  checkout="$(mktemp -d)"
  git clone -q --branch feature/test "file://$remote" "$checkout"
  git -C "$remote" checkout -q main
  echo newer > "$remote/newer.txt"
  git -C "$remote" add .
  git -C "$remote" commit -q -m 'main advances after checkout'
  run_check "$checkout" || fail 'advanced remote main must retain its merge base'
  shallow="$(mktemp -d)"
  git clone -q --depth=1 --branch feature/test "file://$remote" "$shallow"
  run_check "$shallow" || fail 'shallow checkout must recover ancestry before comparison'
}

test_full_clone_without_remote_access_passes
test_docs_only_change_passes
test_releasable_without_changeset_fails
test_package_manifest_without_changeset_fails
test_releasable_with_changeset_passes
test_frontend_change_without_changeset_fails
test_non_pr_event_skips
test_remote_main_advance_preserves_merge_base

echo "changeset-check tests passed."
