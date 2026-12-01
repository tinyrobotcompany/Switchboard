---
"switchboard": patch
---
Adds the .NET 10 backend skeleton (ADR-0006): `backend/Switchboard.sln` with Domain, Application, Infrastructure and Api projects and a test project for each, inward-only references guarded by tests, and `GET /api/health`. The pre-commit hook and CI now restore, build and test the backend with an 80% line-coverage gate per project and fail when a test project discovers no tests; the security audit adds a NuGet vulnerability check and CodeQL now covers C#. Contributors need the .NET 10 SDK.
