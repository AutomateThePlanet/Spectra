[![SPECTRA by Automate The Planet: turns your product documentation into manual test cases in your repository](https://raw.githubusercontent.com/AutomateThePlanet/Spectra/main/assets/readme/spectra-banner.png)](https://spectra.automatetheplanet.com/)

[![NuGet](https://img.shields.io/nuget/v/Spectra.CLI?label=CLI&color=blue)](https://www.nuget.org/packages/Spectra.CLI)
[![CI](https://github.com/AutomateThePlanet/Spectra/actions/workflows/ci.yml/badge.svg)](https://github.com/AutomateThePlanet/Spectra/actions/workflows/ci.yml)
[![License: Apache 2.0](https://img.shields.io/badge/license-Apache%202.0-blue)](https://github.com/AutomateThePlanet/Spectra/blob/main/LICENSE)
[![.NET 8.0+](https://img.shields.io/badge/.NET-8.0+-purple)](https://dotnet.microsoft.com/download)
[![Documentation](https://img.shields.io/badge/docs-online-00bcd4)](https://spectra.automatetheplanet.com/)

SPECTRA turns your product documentation into manual test cases, stored as Markdown files in your repository. You ask your AI coding agent, and SPECTRA's skills plan the tests, write them and check each one against your docs. You review what it flags, run the tests from a browser console and follow coverage on a dashboard.

**[Get started](https://spectra.automatetheplanet.com/getting-started.html)** · [Documentation](https://spectra.automatetheplanet.com/) · [Guides](https://spectra.automatetheplanet.com/guides.html) · [CLI reference](https://spectra.automatetheplanet.com/cli-reference.html) · [Changelog](https://github.com/AutomateThePlanet/Spectra/blob/main/CHANGELOG.md)

## How it works

1. **Your docs.** Keep your product docs in `docs/`. Your agent [pulls out the testable requirements](https://spectra.automatetheplanet.com/criteria.html).
2. **Test cases.** [Ask for test cases](https://spectra.automatetheplanet.com/usage.html) and approve the plan. Your agent writes one file per test.
3. **Review.** Every test is checked against your docs. You [decide on the ones that are flagged](https://spectra.automatetheplanet.com/review.html).
4. **Run.** [Run a suite](https://spectra.automatetheplanet.com/execution-agents.html) and record each result in a console in your browser.
5. **Coverage.** See which docs, criteria and tests are covered, on [a dashboard you can publish](https://spectra.automatetheplanet.com/coverage.html).

![SPECTRA dashboard with the list of test suites](https://raw.githubusercontent.com/AutomateThePlanet/Spectra/main/docs/assets/images/screenshots/dashboard-suites.webp)

## Quick Start

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download) or later, an AI coding agent, and a repository with your product documentation as Markdown files in `docs/`.

```bash
dotnet tool install -g Spectra.CLI
spectra init
```

Then open Claude Code in your repository and say:

> Extract acceptance criteria

> Generate test cases for checkout

SPECTRA doesn't call an AI model itself. All AI work runs in your agent's session, so there is no API key to set up. The full walkthrough takes about ten minutes: [Getting started](https://spectra.automatetheplanet.com/getting-started.html).

## Works with your AI agent

Claude Code is the default. For GitHub Copilot, Cursor, Devin, Codex, Gemini, Antigravity, Kiro or OpenCode, name the agent:

```bash
spectra init --agent copilot
```

In Claude Code, the skill always starts the check of every test. Other agents decide for themselves when to start it, so it runs only if the agent follows the skill's instructions. See [Use other AI agents](https://spectra.automatetheplanet.com/ai-agents.html).

## Documentation

| I want to | Read |
|---|---|
| Get my first test cases | [Getting started](https://spectra.automatetheplanet.com/getting-started.html) |
| Generate test cases | [Generate test cases](https://spectra.automatetheplanet.com/usage.html) |
| Handle flagged tests | [Review flagged tests](https://spectra.automatetheplanet.com/review.html) |
| Update tests after a doc change | [Update tests when your docs change](https://spectra.automatetheplanet.com/keep-tests-up-to-date.html) |
| Run manual tests | [Run tests with your agent](https://spectra.automatetheplanet.com/execution-agents.html) |
| Measure coverage | [Check coverage and build the dashboard](https://spectra.automatetheplanet.com/coverage.html) |
| Validate tests on every push | [Use SPECTRA in CI](https://spectra.automatetheplanet.com/ci.html) |
| Change how tests are written | [Tune how tests are written](https://spectra.automatetheplanet.com/generation-profiles.html) |
| Look up a command or setting | [CLI reference](https://spectra.automatetheplanet.com/cli-reference.html), [Configuration](https://spectra.automatetheplanet.com/configuration.html), [Test format](https://spectra.automatetheplanet.com/test-format.html) |
| Understand the design | [Architecture](https://spectra.automatetheplanet.com/architecture.html), [How SPECTRA double-checks your tests](https://spectra.automatetheplanet.com/grounding-verification.html) |

For AI agents: [llms.txt](https://spectra.automatetheplanet.com/llms.txt) and [the full docs in one file](https://spectra.automatetheplanet.com/llms-full.txt).

## Related tools

SPECTRA is part of the [Automate The Planet](https://www.automatetheplanet.com/) tools, with [BELLATRIX](https://bellatrix.solutions/) for test automation and [Testimize](https://github.com/AutomateThePlanet/Testimize) for test data.

## Contributing

Contributions are welcome. See [CONTRIBUTING.md](https://github.com/AutomateThePlanet/Spectra/blob/main/CONTRIBUTING.md) and the [development guide](https://spectra.automatetheplanet.com/DEVELOPMENT.html).

## License

[Apache License 2.0](https://github.com/AutomateThePlanet/Spectra/blob/main/LICENSE). Copyright 2024-2026 Automate The Planet Ltd.
