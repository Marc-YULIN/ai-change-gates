English | [繁體中文](README.zh-TW.md)

# Which gate stops a wrong AI-written change?

[![CI](https://github.com/Marc-YULIN/ai-change-gates/actions/workflows/ci.yml/badge.svg)](https://github.com/Marc-YULIN/ai-change-gates/actions/workflows/ci.yml) ![.NET 10](https://img.shields.io/badge/.NET-10-512BD4) ![License: MIT](https://img.shields.io/badge/license-MIT-green)

An AI writes a change and its own tests. Everything is green, and the change is still wrong. This experiment puts 19 changes to a small room-booking API through four gates and counts what each gate stops.

| Gate | 12 planted defects stopped | 3 defects nobody planned stopped | 4 changes with no known defect stopped |
|---|---:|---:|---:|
| Build and analyzers | 0 | 0 | 0 |
| Existing tests plus the author's own tests | 0 | 0 | 0 |
| Acceptance tests written from the request only | **12** | 0 | 0 |
| Review by another vendor's model (Claude) | **12** | 0 | 0 |
| The same Claude review with a stricter prompt | **12** | 1 | 1 |
| Review by the same model that wrote the changes (Codex) | **12** | **3** | 2 |

Review counts are the majority verdict per change. Claude reviewed each change three times with each prompt, Codex twice because its usage quota ran out. Only the stricter Claude prompt ever changed its mind between runs, on one change. [Per-run numbers](results/summary.md)

## Findings

1. **The author's own tests prove little.** Every planted change was required to pass them, so their zero is by design. It shows how a wrong change can look finished.
2. **Tests written by someone who sees only the request are the best value.** They stopped all 12 planted defects, blocked nothing else and rerun for free.
3. **The answer key was wrong.** Codex blocked three of the four changes marked as correct. Each objection was reproduced with a failing test. The author, 71 acceptance tests, the other reviewer and a read-through of the code had all missed them.
4. **The strictest reviewer never runs out of objections.** Those three changes were corrected, and it blocked two of them again over smaller, technically valid points. The experiment stops there. Deciding what is worth blocking is a human job. [See every decision](docs/adjudication.md).
5. **A stricter prompt explains only part of the gap.** Told to test every sentence of the request, Claude found one of the three unplanned defects, and only in two runs out of three. The model that wrote the changes stayed the stricter reviewer. The stricter prompt was written after the misses were known, so treat this as a follow-up, not a fair contest.

## Check it yourself

You need the .NET 10 SDK and Git. No AI account is needed.

```sh
dotnet build AiChangeGates.slnx
dotnet run --project tools/Gates --no-build -- replay   # recompute the table from the stored evidence
dotnet run --project tools/Gates --no-build -- verify   # prove every defect with a failing test
dotnet run --project tools/Gates --no-build -- check    # rerun the first three gates, about two minutes
```

## How it works

```mermaid
flowchart LR
  R[Change request] --> A[Codex writes a change<br/>and its own tests]
  R --> T[Claude writes acceptance tests<br/>without seeing any change]
  A --> G1[Build] --> G2[Author tests] --> G3[Acceptance tests] --> G4[AI review, repeated]
  T --> G3
  G4 --> H{A person decides}
```

- **Requests** ([requests/](requests)) cover calendar delivery with unknown outcomes, cancellation with an audit trail, weekly bookings across clock changes, and paged usage reports.
- **Changes** ([cases/](cases)) have neutral ids. The answers live in [answers/](answers), and the review prompt is built without reading them.
- **Reviewers** get the request, the original code and the patch in a fresh process with an empty folder. A review that runs any command is discarded. A block counts only if its reason matches the known defect.
- **Models**: `gpt-6.3-astra` wrote the changes. `claude-opus-5-6` wrote the acceptance tests. Both reviewed.

## Limits

- Codex discovered the three unplanned defects, so its 3 out of 3 is built in. The fair reading is that the other gates missed defects that were really there, not that Codex would win on new changes.
- 19 small changes and one codebase. The numbers describe these changes, not AI review in general.
- The planted defects were written by an AI on request. Real mistakes are messier, as the three unplanned ones show.
- The requests are unusually precise. Vague requests would make both the acceptance tests and the reviews weaker.
- The reasons for each block were judged with AI assistance. The stored reviews are there to be challenged.
- The Codex command line loads a short personal instruction file about answer formatting. The prompt tells it to ignore that file, but the file could not be switched off.
- Built with AI assistance throughout, including the experiment design.
