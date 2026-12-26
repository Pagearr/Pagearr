# Contributing to Pagearr

Thanks for helping. More developers are very welcome. Please open an issue to discuss larger
changes before writing code. [How Pagearr is built](docs/architecture.md) shows where things are, and
[docs/api.md](docs/api.md) describes the API for other programs.

## Ground rules

- A feature is done when backend, frontend, database migration, error handling, tests and docs all work.
  UI without a working backend is not a feature.
- Look at how Sonarr/Radarr solve a problem before inventing a new pattern. Adapt the concept;
  if you port code from a GPL-3.0 project, keep its copyright notice and say so in the pull request.
- Keep pull requests small and focused. No unrelated refactoring.
- Never commit secrets, API keys, personal paths or real library data.

## Workflow

- `main` is always releasable. Work on a branch named `feature/…` or `fix/…` and open a pull request on GitHub.
- The GitHub repository mirrors the maintainers' GitLab. An accepted pull request is therefore merged there, with
  you as the author, and shows up on GitHub shortly after.
- Releases are tags `vMAJOR.MINOR.PATCH` (semantic versioning). Pre-releases use `-beta.N`.
- Commit messages: imperative English summary line, body explaining *why* when it is not obvious.

## Before you push

```sh
dotnet format --verify-no-changes
dotnet build -c Release
dotnet test -c Release
cd frontend && npm run lint && npm run format:check && npm run typecheck && npm test
```

CI runs the same checks plus a secret scan, dependency audit, multi-arch image build,
a container smoke test and a Trivy image scan.

## Code style

- C#: `.editorconfig` and `dotnet format`; warnings are errors.
- TypeScript: Prettier and oxlint; `strict` mode.
- Database changes are new numbered FluentMigrator migrations. Never edit a released migration.

## AI-assisted contributions

Pagearr itself is made with help from Claude Code and reviewed by humans. AI tools are welcome, but you are responsible for every line you submit: read it, test it
and be ready to explain it.
