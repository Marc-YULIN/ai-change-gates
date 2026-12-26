using System.Diagnostics;
using System.Xml.Linq;

namespace Gates;

internal sealed record Command(int Exit, string Output);

internal sealed class Workspace : IDisposable
{
    internal const string Suite = "tests/RoomBooking.Tests";
    private const string Acceptance = "acceptance/RoomBooking.Acceptance";
    private readonly string folder;
    private readonly string root;
    internal bool HasAcceptance { get; private set; }

    internal Workspace()
    {
        root = Directory.GetCurrentDirectory();
        folder = Path.Combine(root, ".work", $"gates-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
    }

    internal async Task Prepare(Candidate candidate, bool offline, bool includeAcceptance)
    {
        Copy(root, candidate.Request, includeAcceptance);
        var patch = Path.Combine(root, "cases", candidate.Id, "change.patch");
        var apply = await Run("git", "apply", "--no-index", "--verbose", patch);
        if (apply.Exit != 0 || apply.Output.Contains("Skipped patch", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Cannot apply {candidate.Id}: {apply.Output}");
        }
        await Restore(offline);
    }

    private void Copy(string directory, string request, bool includeAcceptance)
    {
        var relative = Path.GetRelativePath(root, directory).Replace('\\', '/');
        if (relative == Acceptance + "/" + request)
        {
            HasAcceptance = Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories).Any();
        }
        var destination = Path.Combine(folder, relative);
        Directory.CreateDirectory(destination);
        foreach (var path in Directory.EnumerateFiles(directory))
        {
            var name = Path.GetFileName(path);
            if (name.Contains(".db", StringComparison.OrdinalIgnoreCase) ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }
            File.Copy(path, Path.Combine(destination, name));
        }
        foreach (var path in Directory.EnumerateDirectories(directory))
        {
            var name = Path.GetFileName(path);
            if (name is ".git" or "bin" or "obj" or "answers" or "cases" or ".work" or "results" or "TestResults" or ".vs" ||
                (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }
            if (relative == Acceptance && name.StartsWith("CR", StringComparison.OrdinalIgnoreCase) &&
                (!includeAcceptance || name != request))
            {
                continue;
            }
            Copy(path, request, includeAcceptance);
        }
    }

    private async Task Restore(bool offline)
    {
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        var result = await Run("dotnet", "build", "AiChangeGates.slnx", "--no-restore", "-t:Restore",
            "-p:NuGetAudit=false", $"-p:RestoreSources={cache}", "-v:q");
        if (result.Exit != 0 && !offline)
        {
            result = await Run("dotnet", "build", "AiChangeGates.slnx", "--no-restore", "-t:Restore", "-v:q");
        }
        if (result.Exit != 0)
        {
            throw new InvalidOperationException(result.Output);
        }
    }

    internal void IncludeRepro(string id)
    {
        var source = Path.Combine(root, "answers", "repro", id);
        var file = Directory.GetFiles(source, "*.cs").Single();
        File.Copy(file, Path.Combine(folder, Suite, Path.GetFileName(file)));
    }

    internal async Task<Gate> Build()
    {
        var timer = Stopwatch.StartNew();
        var result = await Run("dotnet", "build", Suite, "--no-restore", "-warnaserror", "-v:q");
        return new(result.Exit == 0 ? "pass" : "block", [], timer.ElapsedMilliseconds, 0,
            result.Exit == 0 ? null : result.Output);
    }

    internal async Task<Gate> Test(bool acceptance = false, bool repro = false)
    {
        var timer = Stopwatch.StartNew();
        string name = acceptance ? "acceptance" : "suite";
        var output = Path.Combine(folder, "TestResults", name);
        var args = new List<string> { "test", acceptance ? Acceptance : Suite, "--no-restore",
            "--logger", "trx;LogFileName=run.trx", "--results-directory", output };
        if (!acceptance)
        {
            args.Add("--no-build");
        }
        if (repro)
        {
            args.AddRange(["--filter", "FullyQualifiedName~BookingTests.Repro"]);
        }
        var result = await Run("dotnet", [.. args]);
        var report = Path.Combine(output, "run.trx");
        if (!File.Exists(report))
        {
            return new("block", [], timer.ElapsedMilliseconds, 0, result.Output);
        }

        var rows = XDocument.Load(report).Descendants().Where(x => x.Name.LocalName == "UnitTestResult").ToArray();
        var failures = rows.Where(x => (string?)x.Attribute("outcome") == "Failed").ToArray();
        var passed = rows.Count(x => (string?)x.Attribute("outcome") == "Passed");
        var success = result.Exit == 0 && passed > 0 && passed == rows.Length;
        var errors = failures.Select(x => x.Descendants().FirstOrDefault(e => e.Name.LocalName == "Message")?.Value);
        return new(success ? "pass" : "block", failures.Select(x => (string)x.Attribute("testName")!).ToArray(),
            timer.ElapsedMilliseconds, rows.Length, success ? null :
                failures.Length == 0 ? result.Output : string.Join(Environment.NewLine, errors), passed);
    }

    private async Task<Command> Run(string exe, params string[] args)
    {
        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = folder, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        // Git must not discover a parent repository and silently skip paths outside its prefix.
        start.Environment["GIT_CEILING_DIRECTORIES"] = Path.GetDirectoryName(folder);
        foreach (var argument in args)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new InvalidOperationException(exe);
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return new(process.ExitCode, await stdout + await stderr);
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
