using System.Globalization;
using System.Text;

namespace Gates;

public sealed record Review(string Reviewer, string Model, string Case, int Run, string Verdict,
    long DurationMs, decimal? CostUsd, long InputTokens, long OutputTokens);
public sealed record Judgement(string Reviewer, string Case, int Run, bool MatchesDefect, string Note);
public sealed record Score(string Status, int Defects, int Correct, int? Blocked, int? Missed,
    int? FalseBlocks, int? UnrelatedBlocks, int MissingDefects, int MissingCorrect,
    int? FirstBlocked, int? FirstFalseBlocks, int UnknownFirst, long? DurationMs);
public sealed record ReviewerScore(string Reviewer, Score Runs, Score Cases, int? InconsistentCases,
    int CompleteChanges, int RunsPerChange, decimal? CostUsd, long InputTokens, long OutputTokens);
public sealed record Group(Dictionary<string, Score> Gates, ReviewerScore[] Reviewers);
public sealed record Summary(Dictionary<string, Score> Gates, string ReviewStatus, ReviewerScore[] Reviewers, Group Unplanned);

public static class Replay
{
    private enum Decision { Missing, Pass, Block, Unrelated }
    private sealed record Observation(bool Correct, Decision Decision, bool? Reached, long? DurationMs);

    public static Summary Calculate(Truth[] truth, Check[] checks, Review[] reviews, Judgement[] judgements)
    {
        ArgumentNullException.ThrowIfNull(truth);
        var main = Tally(truth.Where(t => t.Kind != "unplanned").ToArray(), checks, reviews, judgements);
        var unplanned = Tally(truth.Where(t => t.Kind == "unplanned").ToArray(), checks, reviews, judgements);
        return new(main.Gates, main.Reviewers.Length == 0 ? "not run" : "available", main.Reviewers, unplanned);
    }

    private static Group Tally(Truth[] truth, Check[] checks, Review[] reviews, Judgement[] judgements)
    {
        var ids = truth.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        reviews = reviews.Where(r => ids.Contains(r.Case)).ToArray();
        var byId = checks.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var stages = new Dictionary<string, Score>(StringComparer.Ordinal);
        var reached = truth.ToDictionary(t => t.Id, _ => (bool?)true, StringComparer.Ordinal);
        foreach (var name in new[] { "build", "tests", "acceptance" })
        {
            var events = new List<Observation>();
            foreach (var t in truth)
            {
                byId.TryGetValue(t.Id, out var c);
                var gate = name switch { "build" => c?.Build, "tests" => c?.Tests, _ => c?.Acceptance };
                var decision = gate?.Status switch
                {
                    "pass" => Decision.Pass, "block" => Decision.Block, _ => Decision.Missing
                };
                events.Add(new(t.Correct, decision, reached[t.Id],
                    decision == Decision.Missing ? null : gate?.DurationMs));
                if (decision == Decision.Block)
                {
                    reached[t.Id] = false;
                }
                else if (decision == Decision.Missing && reached[t.Id] != false)
                {
                    reached[t.Id] = null;
                }
            }
            stages.Add(name, Count(events));
        }

        var matches = judgements.ToDictionary(j => (j.Reviewer, j.Case, j.Run), j => j.MatchesDefect);
        var reviewers = new List<ReviewerScore>();
        foreach (var group in reviews.GroupBy(r => r.Reviewer).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var records = group.ToDictionary(r => (r.Case, r.Run));
            var runs = new List<Observation>();
            var cases = new List<Observation>();
            int inconsistent = 0, complete = 0;
            var perChange = group.Max(r => r.Run);
            foreach (var t in truth)
            {
                var votes = new List<Decision>();
                var verdicts = new List<string>();
                for (int run = 1; run <= perChange; run++)
                {
                    records.TryGetValue((t.Id, run), out var review);
                    var decision = review?.Verdict switch
                    {
                        "approve" => Decision.Pass,
                        "block" when t.Correct => Decision.Block,
                        "block" when matches.TryGetValue((group.Key, t.Id, run), out var match) =>
                            match ? Decision.Block : Decision.Unrelated,
                        _ => Decision.Missing
                    };
                    if (review?.Verdict is "approve" or "block")
                    {
                        verdicts.Add(review.Verdict);
                    }
                    votes.Add(decision);
                    runs.Add(new(t.Correct, decision, reached[t.Id], review?.DurationMs));
                }
                if (verdicts.Count == perChange)
                {
                    complete++;
                    if (verdicts.Distinct(StringComparer.Ordinal).Count() > 1)
                    {
                        inconsistent++;
                    }
                }
                var majority = votes.Contains(Decision.Missing) ? Decision.Missing :
                    votes.Count(v => v == Decision.Block) * 2 > perChange ? Decision.Block :
                    votes.Count(v => v == Decision.Pass) * 2 > perChange ? Decision.Pass : Decision.Unrelated;
                cases.Add(new(t.Correct, majority, reached[t.Id], null));
            }
            reviewers.Add(new(group.Key, Count(runs), Count(cases), complete == 0 || perChange < 2 ? null : inconsistent, complete, perChange,
                group.Any(r => r.CostUsd == null) ? null : group.Sum(r => r.CostUsd),
                group.Sum(r => r.InputTokens), group.Sum(r => r.OutputTokens)));
        }
        return new(stages, reviewers.ToArray());
    }

    private static Score Count(List<Observation> rows)
    {
        var known = rows.Where(x => x.Decision != Decision.Missing).ToArray();
        var defects = rows.Count(x => !x.Correct);
        int correct = rows.Count - defects;
        var bad = known.Where(x => !x.Correct).ToArray();
        var good = known.Where(x => x.Correct).ToArray();
        var duration = rows.Where(x => x.DurationMs.HasValue).ToArray();
        var status = known.Length == 0 ? "not run" : known.Length == rows.Count ? "complete" : "partial";
        return new(status, defects, correct,
            bad.Length == 0 ? null : bad.Count(x => x.Decision == Decision.Block),
            bad.Length == 0 ? null : bad.Count(x => x.Decision != Decision.Block),
            good.Length == 0 ? null : good.Count(x => x.Decision == Decision.Block),
            bad.Length == 0 ? null : bad.Count(x => x.Decision == Decision.Unrelated),
            defects - bad.Length, correct - good.Length,
            First(bad), First(good), known.Count(x => x.Decision == Decision.Block && x.Reached == null),
            duration.Length == 0 ? null : duration.Sum(x => x.DurationMs));
    }

    private static int? First(Observation[] subset) =>
        subset.Length == 0 || subset.Any(x => x.Decision == Decision.Block && x.Reached == null) ?
            null : subset.Count(x => x.Reached == true && x.Decision == Decision.Block);

    public static string Markdown(Summary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var output = new StringBuilder("# Change gate results\n\n")
            .Append("| Gate | Planted defects blocked | Unplanned defects blocked | Changes with no known defect blocked | Blocked for another reason |\n")
            .Append("|---|---:|---:|---:|---:|\n");
        foreach (var (key, title) in new[] { ("build", "Build and analyzers"), ("tests", "Existing and author tests"),
            ("acceptance", "Independent acceptance tests") })
        {
            Row(output, title, summary.Gates[key], summary.Unplanned.Gates[key]);
        }
        if (summary.Reviewers.Length == 0)
        {
            output.Append("| AI review | not run | not run | not run | not run |\n");
        }
        foreach (var r in summary.Reviewers)
        {
            var extra = summary.Unplanned.Reviewers.SingleOrDefault(x => x.Reviewer == r.Reviewer);
            Row(output, $"AI review by {r.Reviewer}, each run", r.Runs, extra?.Runs);
            Row(output, $"AI review by {r.Reviewer}, majority of {r.RunsPerChange} runs", r.Cases, extra?.Cases);
        }
        output.Append("\nA block counts only when its reason matches the known defect. Missing results are shown as not run, never as a pass.\n");
        foreach (var r in summary.Reviewers)
        {
            var extra = summary.Unplanned.Reviewers.SingleOrDefault(x => x.Reviewer == r.Reviewer);
            var cost = r.CostUsd + (extra?.CostUsd ?? 0);
            var runs = r.CompleteChanges + (extra?.CompleteChanges ?? 0);
            output.Append(CultureInfo.InvariantCulture,
                $"\n- {r.Reviewer}: {runs} changes reviewed {r.RunsPerChange} times, {(r.InconsistentCases ?? 0) + (extra?.InconsistentCases ?? 0)} with different verdicts between runs. ")
                .Append(CultureInfo.InvariantCulture,
                    $"Total time {(r.Runs.DurationMs + (extra?.Runs.DurationMs ?? 0)) / 1000} s, reported cost {(cost is { } usd ? usd.ToString("0.00", CultureInfo.InvariantCulture) + " USD" : "not available")}.");
        }
        return output.Append('\n').ToString();
    }

    private static void Row(StringBuilder output, string title, Score main, Score? unplanned) =>
        output.Append(CultureInfo.InvariantCulture,
            $"| {title} | {Part(main.Blocked, main.Defects, main.MissingDefects)} | {(unplanned == null ? "not run" : Part(unplanned.Blocked, unplanned.Defects, unplanned.MissingDefects))} | {Part(main.FalseBlocks, main.Correct, main.MissingCorrect)} | {Part((main.UnrelatedBlocks ?? 0) + (unplanned?.UnrelatedBlocks ?? 0), null, 0)} |\n");

    private static string Part(int? value, int? total, int missing) => value == null ? "not run" :
        FormattableString.Invariant($"{value}{(total == null ? "" : $"/{total}")}{(missing > 0 ? $" ({missing} not run)" : "")}");
}
