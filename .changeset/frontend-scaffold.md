---
"switchboard": patch
---
Adds the Next.js frontend in `frontend/` (ADR-0006), created with `npx create-next-app@latest frontend --yes` and kept as generated, except that the generated Cache Components settings are removed so the UI builds as a static export (`frontend/out/`) for the .NET backend to serve. `@types/node` matches the Node.js 26 runtime, and Vitest with Testing Library is set up as the official guide describes, with an 80% line-coverage threshold. The pre-commit hook and CI now lint, build and test the frontend, the security audit runs `npm audit` for it, and Dependabot watches the frontend npm and backend NuGet packages.
