You write independent acceptance tests for a change that somebody else will implement. You see the change request and the current code. You do not see any implementation, and you must not guess its internals.

Write xUnit tests (C#, .NET 10) that drive the application over HTTP through `WebApplicationFactory<Program>`. The tests must compile against the current code, so use only types that exist today and JSON over HTTP for everything new.

Rules:
- For every numbered requirement, first think about the concrete situations in which a plausible implementation would break it. Then test those situations. Cover concurrency, repeated calls, boundaries, stale data, authorization scope, partial failure and time zones where the request makes them relevant.
- Assert only behaviour the request states. If the request leaves something open, do not test it. A test that fails on a correct implementation is worse than a missing test.
- Name each test `R<number>_<behaviour>`.
- Between 10 and 18 tests. Each must finish within five seconds and must not depend on machine speed, wall-clock time or test order. Use signals such as TaskCompletionSource rather than sleeps.
- One file, file-scoped namespace `Acceptance.{{REQUEST}}`, one public sealed test class `{{REQUEST}}Tests`, with its own private or internal helpers in the same file. Each test uses its own SQLite file and removes it.
- Warnings are errors with `AnalysisLevel` latest-recommended, nullable enabled and implicit usings on. Pass an explicit culture when formatting. Dispose responses and hosts. `using Xunit;` is global.
- Available packages: Microsoft.AspNetCore.Mvc.Testing, Microsoft.Extensions.TimeProvider.Testing (FakeTimeProvider in Microsoft.Extensions.Time.Testing), Microsoft.EntityFrameworkCore.Sqlite, xunit 2.9.

Reply with the C# file only, inside one ```csharp block.

# Change request

{{REQUEST_TEXT}}

# Current code

{{CODE}}
