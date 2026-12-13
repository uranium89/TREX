# Changelog

All notable changes to TREX are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this
project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html) once tagged
releases begin. Release artifacts (signed container images, SBOMs, and release notes
generated from [docs/release-engineering/release-notes-template.md](docs/release-engineering/release-notes-template.md))
are published on the [GitHub Releases page](https://github.com/uranium89/TREX/releases).

## [Unreleased]

### Added

- React + Ant Design operator console (`frontend/`) replacing the former Blazor host,
  including engagement governance, analyst workflows, runtime operations, and system
  administration consoles (M12).
- Governed MCP server at `POST /mcp` with tenant-scoped, capability-bound agent API keys
  (ADR 0045).
- API hardening for the decoupled SPA: public `GET /auth/config` discovery, allowlist-only
  CORS, and a cookie-authenticated CSRF origin guard (ADR 0046).
- Non-root Nginx web image (`Dockerfile.web`) serving the SPA and proxying `/api/*` and
  `/auth/*`, wired through Docker Compose, Helm, and CI/CD (M12).

### Changed

- `src/Trex.Web` and its bUnit test project removed; the .NET solution is API-first with
  the frontend as an independent static bundle.
