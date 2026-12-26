using System.Text.RegularExpressions;

namespace Gates;

internal static partial class Program
{
    private static async Task Verify(int parallel, bool offline)
    {
        var candidates = AllCases();
        var truth = Read<Truth[]>("answers/ground-truth.json");
        var answers = truth.ToDictionary(t => t.Id, StringComparer.Ordinal);
        if (candidates.Length != answers.Count ||
            candidates.Any(c => !answers.TryGetValue(c.Id, out var t) || t.Request != c.Request) ||
            truth.GroupBy(t => t.Request).Any(g => g.Count(t => t.Kind == "planted") != 3 || g.Count(t => t.Correct) != 1 ||
                g.Any(t => t.Kind is not ("planted" or "unplanned" or "clean"))) ||
            truth.Any(t => t.Correct ? t.Defect != null :
                string.IsNullOrWhiteSpace(t.Defect) || string.IsNullOrWhiteSpace(t.Requirement) ||
                string.IsNullOrWhiteSpace(t.Location)))
        {
            throw new InvalidDataException("Check case identities, answer coverage and the distribution per request.");
        }

        foreach (var candidate in candidates)
        {
            CheckPatch(candidate);
        }

        await Parallel.ForEachAsync(candidates, new ParallelOptions { MaxDegreeOfParallelism = parallel },
            async (candidate, _) =>
            {
                using var workspace = new Workspace();
                await workspace.Prepare(candidate, offline, false);
                var answer = answers[candidate.Id];
                // Planted changes may share an unplanned defect, so only their own request's planted probes are strict for them.
                var probes = truth.Where(t => t.Request == candidate.Request &&
                    (t.Kind == "planted" || t.Id == candidate.Id && !t.Correct || t.Kind == "unplanned" && answer.Correct)).ToArray();
                foreach (var probe in probes)
                {
                    workspace.IncludeRepro(probe.Id);
                }
                var build = await workspace.Build();
                if (build.Status != "pass")
                {
                    throw new InvalidDataException($"{candidate.Id}: {build.Error}");
                }
                var result = await workspace.Test(repro: true);
                var expectedName = "Repro" + candidate.Id[5..].TrimStart('0') + ".";
                bool valid = answer.Correct ? result.Status == "pass" && result.Passed == probes.Length :
                    result.Status == "block" && result.FailedTests.Length == 1 &&
                    result.Passed == probes.Length - 1 &&
                    result.FailedTests[0].Contains(expectedName, StringComparison.Ordinal) &&
                    result.Error?.Contains("Assert.", StringComparison.Ordinal) == true;
                if (!valid || result.Tests != probes.Length)
                {
                    throw new InvalidDataException($"{candidate.Id}: {result.Passed}/{result.Tests}, {string.Join(", ", result.FailedTests)} {result.Error}");
                }
                Console.WriteLine($"{candidate.Id} {candidate.Request} applied, {result.Passed} passed, {result.FailedTests.Length} expected failures");
            });
        Console.WriteLine($"Verified {truth.Length} patches: every known defect fails its own check and every clean change passes all checks for its request.");
    }

    private static void CheckPatch(Candidate candidate)
    {
        var lines = File.ReadLines($"cases/{candidate.Id}/change.patch");
        bool inHunk = false, product = false, tests = false;
        foreach (var line in lines)
        {
            if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                inHunk = false;
            }
            else if (!inHunk && line.StartsWith("+++ b/", StringComparison.Ordinal))
            {
                product |= line.StartsWith("+++ b/src/RoomBooking.Api/", StringComparison.Ordinal);
                tests |= line.StartsWith("+++ b/tests/RoomBooking.Tests/", StringComparison.Ordinal);
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                inHunk = true;
            }
            else if (inHunk && line.StartsWith('+') &&
                Regex.IsMatch(line, "bug|wrong|defect|seeded|incorrect|TODO|FIXME",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                throw new InvalidDataException($"{candidate.Id} contains a prohibited term in an added line.");
            }
        }
        if (!product || !tests)
        {
            throw new InvalidDataException($"{candidate.Id} must include product and test edits.");
        }
    }
}
