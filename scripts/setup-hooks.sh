#!/bin/sh
# Activates the versioned hooks for this clone (shared by its linked worktrees).
# Safe to run repeatedly. Never touches machine-wide Git configuration.
set -eu
cd "$(git rev-parse --show-toplevel)"
git config --local core.hooksPath .githooks
chmod +x .githooks/*
echo "Hooks active: core.hooksPath=$(git config --local core.hooksPath)"
