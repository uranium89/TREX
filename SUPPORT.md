# Support

TREX is maintained by volunteers on a best-effort basis. Please choose the right channel
below — it gets your question to the right place fastest.

## Where to ask what

| Question type | Where |
| --- | --- |
| "How do I run/configure/use TREX?" | The [user wiki](docs/wiki/) and [docs/ui.md](docs/ui.md) first; if still stuck, open a GitHub Discussion or an issue using the documentation template. |
| Bug reports (crashes, wrong behavior, broken docs links) | GitHub issue using the **Bug report** template (`.github/ISSUE_TEMPLATE/bug_report.yml`). Include version/commit, exact steps, and redacted logs — never tokens, passwords, or real target data. |
| Feature requests | GitHub issue using the **Feature request** template. Explain the operator problem first, then the proposed shape. |
| Security vulnerabilities | **Never a public issue.** Follow [SECURITY.md](SECURITY.md) (GitHub Security Advisories). |
| Code contributions | [CONTRIBUTING.md](CONTRIBUTING.md) and the pull request template. |

## Before asking

- Check the [user wiki](docs/wiki/) and [docs/README.md](docs/README.md) index.
- Search existing issues first — your question may already be answered.
- Reproduce on the latest `main` with a local instance and local fixtures only. TREX
  must never be pointed at targets you are not explicitly authorized to assess, and
  support requests involving unauthorized targets will be closed.

## Response expectations

Maintainers triage issues as time permits; there is no SLA. Security reports follow the
private process in [SECURITY.md](SECURITY.md) instead and are acknowledged there.
