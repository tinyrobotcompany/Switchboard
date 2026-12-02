#!/usr/bin/env bash
# Requires a .changeset/*.md note when a pull request changes releasable paths.
set -euo pipefail

if [[ "${GITHUB_EVENT_NAME:-}" != "pull_request" ]]; then
  echo "Changeset check runs only for pull_request events."
  exit 0
fi

BASE_REF="${GITHUB_BASE_REF:-main}"
DIFF_BASE="origin/${BASE_REF}"
if git remote get-url origin >/dev/null 2>&1; then
  # CI checks out full history without credentials, so fetch only when needed.
  # A depth-one fetch severs ancestry when main advances during a PR run.
  if [[ "$(git rev-parse --is-shallow-repository)" == "true" ]]; then
    git fetch --unshallow origin
  fi
  if ! git rev-parse --verify --quiet "refs/remotes/origin/${BASE_REF}" >/dev/null; then
    git fetch origin "+refs/heads/${BASE_REF}:refs/remotes/origin/${BASE_REF}"
  fi
elif git show-ref --verify --quiet "refs/heads/${BASE_REF}"; then
  DIFF_BASE="${BASE_REF}"
else
  DIFF_BASE="$(git rev-list --max-parents=0 HEAD | tail -n1)"
fi

CHANGED_FILES="$(git diff --name-only "${DIFF_BASE}"...HEAD)"
echo "Changed files:"
echo "${CHANGED_FILES}"

# Docs-only changes (README, docs/, ADRs) are exempt. Everything that ships or
# controls delivery needs a release note.
RELEASABLE_CHANGED="$(
  echo "${CHANGED_FILES}" | grep -E '^(backend/|frontend/|scripts/|\.github/|\.githooks/|package(-lock)?\.json$)' || true
)"

if [[ -z "${RELEASABLE_CHANGED}" ]]; then
  echo "No releasable paths changed."
  exit 0
fi

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
if node "$SCRIPT_DIR/action-version-only.mjs" "$DIFF_BASE" HEAD; then
  echo "Only pinned GitHub Action versions changed; no release note required."
  exit 0
fi

CHANGESET_FILES="$(
  git diff --diff-filter=AM --name-only "${DIFF_BASE}"...HEAD | grep -E '^\.changeset/[^/]+\.md$' | grep -v '^\.changeset/README\.md$' || true
)"

if [[ -n "${CHANGESET_FILES}" ]]; then
  echo "Changeset file detected:"
  echo "${CHANGESET_FILES}"
  exit 0
fi

echo "::error::Releasable changes detected without a changeset file."
echo "::error::Add one file under .changeset/ (excluding README.md)."
echo "::error::See .changeset/README.md for the required format."
exit 1
