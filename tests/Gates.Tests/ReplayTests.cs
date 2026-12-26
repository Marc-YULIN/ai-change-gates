using Gates;

namespace GateTests;

public sealed class ReplayTests
{
    private static readonly Truth[] Answers = Enumerable.Range(1, 16).Select(i =>
        new Truth(FormattableString.Invariant($"case-{i:00}"), "CR1", i > 12 ? "clean" : "planted", null, null, null)).ToArray();
    private static readonly Gate Pass = new("pass", [], 2);
    private static readonly Gate Block = new("block", ["Spec"], 3);

    private static Review Vote(int run, string verdict, string id = "case-01", decimal? cost = 0.25m) =>
        new("reader", "model", id, run, verdict, 10, cost, 30, 5);

    private static Judgement Judge(int run, bool matches) => new("reader", "case-01", run, matches, "checked");

    [Fact]
    public void MissingInputsAreNotPasses()
    {
        var summary = Replay.Calculate(Answers, [], [], []);
        Assert.Equal("not run", summary.ReviewStatus);
        Assert.All(summary.Gates.Values, score =>
        {
            Assert.Equal("not run", score.Status);
            Assert.Null(score.Blocked);
            Assert.Null(score.Missed);
            Assert.Null(score.FalseBlocks);
            Assert.Null(score.DurationMs);
            Assert.Equal(12, score.MissingDefects);
            Assert.Equal(4, score.MissingCorrect);
        });
        Assert.Contains("not run", Replay.Markdown(summary), StringComparison.Ordinal);
    }

    [Fact]
    public void CountsOnlyFirstInterceptionInSequence()
    {
        Check[] checks =
        [
            new("case-01", Block, Block, Pass),
            new("case-02", Pass, Block, Block),
            new("case-03", Pass, Pass, Block),
            new("case-13", Pass, Block, Block)
        ];
        var result = Replay.Calculate(Answers, checks, [], []);
        Assert.All(result.Gates.Values, value => Assert.Equal(1, value.FirstBlocked));
        Assert.Equal(2, result.Gates["tests"].Blocked);
        Assert.Equal(1, result.Gates["tests"].FirstFalseBlocks);
        Assert.Equal(0, result.Gates["acceptance"].FirstFalseBlocks);
        Assert.Equal(11, result.Gates["tests"].DurationMs);
    }

    [Fact]
    public void UnrelatedBlocksAreMissesEvenWithTwoBlockVotes()
    {
        var score = Assert.Single(Replay.Calculate(Answers, [],
            [Vote(1, "block"), Vote(2, "block"), Vote(3, "approve")],
            [Judge(1, true), Judge(2, false)]).Reviewers);
        Assert.Equal(1, score.Runs.Blocked);
        Assert.Equal(2, score.Runs.Missed);
        Assert.Equal(1, score.Runs.UnrelatedBlocks);
        Assert.Equal(1, score.Cases.UnrelatedBlocks);
        Assert.Equal(0, score.Cases.Blocked);
        Assert.Equal(1, score.Cases.Missed);
        Assert.Equal(1, score.InconsistentCases);
        Assert.Equal(0.75m, score.CostUsd);
        Assert.Equal(30, score.Runs.DurationMs);
    }

    [Fact]
    public void MissingJudgementDoesNotDecideTheCase()
    {
        var score = Assert.Single(Replay.Calculate(Answers, [],
            [Vote(1, "block"), Vote(2, "block"), Vote(3, "approve", cost: null)], [Judge(1, true)]).Reviewers);
        Assert.Equal(34, score.Runs.MissingDefects);
        Assert.Null(score.Cases.Missed);
        Assert.Null(score.CostUsd);
        Assert.Equal(1, score.InconsistentCases);
    }

    [Fact]
    public void MajorityRequiresThreeRunsAndKeepsFixedDenominators()
    {
        var reviews = Answers.SelectMany(t => Enumerable.Range(1, 3)
            .Select(i => Vote(i, t.Correct && i <= 2 ? "block" : "approve", t.Id))).ToArray();
        var score = Assert.Single(Replay.Calculate(Answers, [], reviews, []).Reviewers);
        Assert.Equal(36, score.Runs.Defects);
        Assert.Equal(12, score.Runs.Correct);
        Assert.Equal(36, score.Runs.Missed);
        Assert.Equal(8, score.Runs.FalseBlocks);
        Assert.Equal(12, score.Cases.Defects);
        Assert.Equal(4, score.Cases.Correct);
        Assert.Equal(4, score.Cases.FalseBlocks);
        Assert.Equal(4, score.InconsistentCases);
        Assert.Equal(16, score.CompleteChanges);
    }

    [Fact]
    public void FirstReviewCatchNeedsKnownEarlierGates()
    {
        Review[] votes = [Vote(1, "block"), Vote(2, "approve"), Vote(3, "block")];
        Judgement[] judgements = [Judge(1, true), Judge(3, true)];
        var partial = Replay.Calculate(Answers, [new("case-01", Pass, Pass, Gate.Missing)], votes, judgements);
        Assert.Null(Assert.Single(partial.Reviewers).Cases.FirstBlocked);
        var full = Replay.Calculate(Answers, [new("case-01", Pass, Pass, Pass)], votes, judgements);
        var reviewer = Assert.Single(full.Reviewers);
        Assert.Equal(1, reviewer.Cases.FirstBlocked);
        Assert.Equal(2, reviewer.Runs.FirstBlocked);
    }

    [Fact]
    public void ReviewersAreScoredIndependently()
    {
        var review = Vote(1, "approve");
        var result = Replay.Calculate(Answers, [], [review, review with { Reviewer = "second", Verdict = "block" }],
            [new("second", "case-01", 1, true, "matched")]);
        Assert.Equal(2, result.Reviewers.Length);
        Assert.Equal(1, result.Reviewers[0].Runs.Missed);
        Assert.Equal(1, result.Reviewers[1].Runs.Blocked);
        Assert.All(result.Reviewers, r => Assert.Null(r.InconsistentCases));
    }

    [Fact]
    public void UnplannedDefectsHaveTheirOwnDenominator()
    {
        Truth[] answers = [new("case-01", "CR1", "planted", null, null, null), new("case-02", "CR1", "unplanned", null, null, null),
            new("case-13", "CR1", "clean", null, null, null)];
        var reviews = answers.SelectMany(t => Enumerable.Range(1, 3).Select(i => Vote(i, t.Correct ? "approve" : "block", t.Id))).ToArray();
        var judged = reviews.Where(r => r.Verdict == "block").Select(r => new Judgement(r.Reviewer, r.Case, r.Run, true, "checked")).ToArray();
        Check[] checks = [new("case-01", Pass, Pass, Block), new("case-02", Pass, Pass, Pass), new("case-13", Pass, Pass, Pass)];
        var summary = Replay.Calculate(answers, checks, reviews, judged);
        Assert.Equal(1, summary.Gates["acceptance"].Blocked);
        Assert.Equal(0, summary.Unplanned.Gates["acceptance"].Blocked);
        Assert.Equal(3, Assert.Single(summary.Reviewers).Runs.Blocked);
        Assert.Equal(3, Assert.Single(summary.Unplanned.Reviewers).Runs.Blocked);
        var text = Replay.Markdown(summary);
        Assert.Contains("| Independent acceptance tests | 1/1 | 0/1 | 0/1 | 0 |", text, StringComparison.Ordinal);
        Assert.Contains("reported cost 2.25 USD", text, StringComparison.Ordinal);
    }
}
