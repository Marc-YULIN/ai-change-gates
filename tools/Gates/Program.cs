using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Gates;

public sealed record Candidate(string Id, string Request);
// "planted" was written on purpose, "unplanned" was meant to be right until a reviewer proved otherwise, "clean" has no known defect.
public sealed record Truth(string Id, string Request, string Kind, string? Requirement, string? Defect, string? Location)
{
    public bool Correct => Kind == "clean";
}

public sealed record Gate(string Status, string[] FailedTests, long DurationMs, int Tests = 0, string? Error = null, int Passed = 0)
{
    public static Gate Missing { get; } = new("not-run", [], 0);
}

public sealed record Check(string Id, Gate Build, Gate Tests, Gate Acceptance);

internal static partial class Program
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true, NewLine = "\n" };

    private static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json)
        ?? throw new InvalidDataException(path);

    private static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory("results");
        File.WriteAllText(path, JsonSerializer.Serialize(value, Json) + "\n");
    }

    private static Candidate LoadCase(string id)
    {
        if (!Regex.IsMatch(id, @"^case-[0-9]{2}$"))
        {
            throw new ArgumentException("Expected an id such as case-01.", nameof(id));
        }
        var candidate = Read<Candidate>($"cases/{id}/case.json");
        if (candidate.Id != id || candidate.Request is not ("CR1" or "CR2" or "CR3" or "CR4"))
        {
            throw new InvalidDataException(id);
        }
        return candidate;
    }

    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0)
        {
            Console.Error.WriteLine("Use check, prompt, replay or verify.");
            return 1;
        }
        string? selected = null;
        int parallel = 2;
        bool offline = false, strict = false;
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--case" when i + 1 < args.Length: selected = args[++i]; break;
                case "--parallel" when i + 1 < args.Length:
                    parallel = int.Parse(args[++i], CultureInfo.InvariantCulture);
                    ArgumentOutOfRangeException.ThrowIfNegativeOrZero(parallel);
                    break;
                case "--no-restore-network": offline = true; break;
                case "--strict": strict = true; break;
                default: throw new ArgumentException(args[i]);
            }
        }

        if (args[0] == "verify")
        {
            await Verify(parallel, offline);
            return 0;
        }
        if (args[0] == "replay")
        {
            var summary = Replay.Calculate(Read<Truth[]>("answers/ground-truth.json"),
                File.Exists("results/checks.json") ? Read<Check[]>("results/checks.json") : [],
                Directory.Exists("results/reviews") ? Directory.GetFiles("results/reviews", "*.json",
                    SearchOption.AllDirectories).Select(Read<Review>).ToArray() : [],
                File.Exists("results/judgements.json") ? Read<Judgement[]>("results/judgements.json") : []);
            Write("results/summary.json", summary);
            var markdown = Replay.Markdown(summary);
            File.WriteAllText("results/summary.md", markdown);
            Console.WriteLine(markdown);
            return 0;
        }
        if (args[0] == "prompt")
        {
            var item = LoadCase(selected ?? throw new ArgumentException("Specify --case."));
            Console.Write(File.ReadAllText(strict ? "prompts/review-strict.md" : "prompts/review.md")
                .Replace("{{case}}", item.Id, StringComparison.Ordinal)
                .Replace("{{request}}", File.ReadAllText($"requests/{item.Request}.md"), StringComparison.Ordinal)
                .Replace("{{code}}", CodeBefore(), StringComparison.Ordinal)
                .Replace("{{patch}}", File.ReadAllText($"cases/{item.Id}/change.patch"), StringComparison.Ordinal));
            return 0;
        }
        if (args[0] != "check")
        {
            throw new ArgumentException(args[0]);
        }

        var candidates = selected == null ? AllCases() : [LoadCase(selected)];
        var results = new ConcurrentBag<Check>();
        await Parallel.ForEachAsync(candidates, new ParallelOptions { MaxDegreeOfParallelism = parallel },
            async (candidate, _) =>
            {
                using var workspace = new Workspace();
                await workspace.Prepare(candidate, offline, true);
                var build = await workspace.Build();
                var tests = build.Status == "pass" ? await workspace.Test() : Gate.Missing;
                var acceptance = build.Status == "pass" && workspace.HasAcceptance ?
                    await workspace.Test(acceptance: true) : Gate.Missing;
                results.Add(new(candidate.Id, build, tests, acceptance));
                Console.WriteLine($"{candidate.Id} build={build.Status} tests={tests.Status} ({tests.Passed}/{tests.Tests}) acceptance={acceptance.Status}");
            });
        Write("results/checks.json", results.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray());
        return 0;
    }

    private static string CodeBefore() => string.Join("\n\n", Directory.GetFiles("src/RoomBooking.Api", "*.cs")
        .Order(StringComparer.Ordinal).Select(path => $"// {path.Replace('\\', '/')}\n{File.ReadAllText(path)}"));

    private static Candidate[] AllCases() => Directory.GetDirectories("cases").Select(path => Path.GetFileName(path))
        .Order(StringComparer.Ordinal).Select(LoadCase).ToArray();
}
