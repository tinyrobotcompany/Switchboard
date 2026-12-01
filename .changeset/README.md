# Changesets

Every pull request that changes a releasable path (`src/`, `public/`, `bin/`,
`scripts/`, `.github/`, `.githooks/`, `package.json`, `package-lock.json`) adds
one Markdown file here:

```md
---
"switchboard": patch | minor | major
---
Short human-readable release note: what changed, who it affects, any action needed.
```

- `patch`: fixes and internal changes. `minor`: features. `major`: intentional breaking change.
- Docs-only changes and pull requests that only bump pinned GitHub Action versions are exempt.
- The note text becomes the GitHub Release notes, so write it for a person reading it later.
  Never write "misc fixes".
