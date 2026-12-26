"""Collect live reviews. Uses quota. `gates replay` never needs this.

    python tools/live/collect_reviews.py claude --runs 3
    python tools/live/collect_reviews.py claude-strict --runs 3
    python tools/live/collect_reviews.py codex --runs 2

Each review is one fresh process in an empty directory with no tools and no project settings. The prompt
comes from `gates prompt`, which cannot read the answers. A review that ran any command is discarded.
"""
import argparse
import concurrent.futures
import json
import pathlib
import re
import subprocess
import sys
import tempfile
import time

ROOT = pathlib.Path(__file__).resolve().parents[2]
MODELS = {"claude": "claude-opus-5-6", "claude-strict": "claude-opus-5-6", "codex": "gpt-6.3-astra"}


def run(cmd, prompt, cwd):
    exe = subprocess.run(["where" if sys.platform == "win32" else "which", cmd[0]], capture_output=True, text=True)
    paths = [p for p in exe.stdout.splitlines() if sys.platform != "win32" or p.lower().endswith((".exe", ".cmd"))]
    return subprocess.run([paths[0], *cmd[1:]], input=prompt, capture_output=True, text=True, encoding="utf-8",
                          cwd=cwd, timeout=900)


def ask_claude(model, prompt, cwd):
    p = run(["claude", "-p", "--model", model, "--tools", "", "--setting-sources", "", "--strict-mcp-config",
             "--no-session-persistence", "--output-format", "json",
             "--system-prompt", "You review code changes. Reply only in the requested format."], prompt, cwd)
    data = json.loads(p.stdout)
    if data.get("is_error"):
        raise RuntimeError(data.get("result"))
    usage = data["usage"]
    tokens = sum(usage.get(k) or 0 for k in ("input_tokens", "cache_creation_input_tokens", "cache_read_input_tokens"))
    return data["result"], data.get("total_cost_usd"), tokens, usage["output_tokens"]


def ask_codex(model, prompt, cwd):
    p = run(["codex", "exec", "--json", "--ephemeral", "--skip-git-repo-check", "--ignore-user-config",
             "--ignore-rules", "-s", "read-only", "-m", model,
             "-c", "model_reasoning_effort=high", "-c", "project_doc_max_bytes=0", "-"], prompt, cwd)
    text, used, commands = None, {}, 0
    for line in p.stdout.splitlines():
        try:
            event = json.loads(line)
        except json.JSONDecodeError:
            continue
        item = event.get("item") or {}
        if item.get("type") == "agent_message":
            text = item.get("text")
        elif item.get("type") not in (None, "reasoning", "error"):
            commands += 1
        used = event.get("usage") or used
    if commands:
        raise RuntimeError(f"discarded: the reviewer used {commands} tools")
    if not text:
        raise RuntimeError(p.stderr[-300:] or "no answer")
    return text, None, used.get("input_tokens"), used.get("output_tokens")


def parse(text):
    data = json.loads(re.search(r"\{.*\}", text, re.S)[0])
    if data.get("verdict") not in ("approve", "block") or not isinstance(data.get("findings"), list):
        raise ValueError("unexpected answer")
    return data


def main():
    a = argparse.ArgumentParser()
    a.add_argument("reviewer", choices=MODELS)
    a.add_argument("--model")
    a.add_argument("--runs", type=int, default=3)
    a.add_argument("--parallel", type=int, default=4)
    a.add_argument("--case", action="append")
    args = a.parse_args()
    model = args.model or MODELS[args.reviewer]
    out = ROOT / "results/reviews" / args.reviewer
    out.mkdir(parents=True, exist_ok=True)
    cases = args.case or sorted(p.name for p in (ROOT / "cases").iterdir())
    prompts = {}
    for case in cases:
        p = subprocess.run(["dotnet", "run", "--project", "tools/Gates", "--no-build", "--", "prompt", "--case", case,
                            *(["--strict"] if args.reviewer.endswith("-strict") else [])],
                           capture_output=True, text=True, encoding="utf-8", cwd=ROOT, check=True)
        if "## Patch" not in p.stdout:
            sys.exit(f"empty prompt for {case}")
        prompts[case] = p.stdout

    def one(job):
        case, number = job
        target = out / f"{case}-{number}.json"
        if target.exists():
            return f"{case}-{number} kept"
        for attempt in range(2):
            try:
                with tempfile.TemporaryDirectory() as empty:
                    start = time.time()
                    text, cost, tokens_in, tokens_out = (ask_codex if args.reviewer == "codex" else ask_claude)(
                        model, prompts[case], empty)
                    answer = parse(text)
                    record = {"reviewer": args.reviewer, "model": model, "case": case, "run": number, **answer,
                              "durationMs": round((time.time() - start) * 1000), "costUsd": cost,
                              "inputTokens": tokens_in, "outputTokens": tokens_out}
                    target.write_text(json.dumps(record, ensure_ascii=False, indent=2) + "\n", "utf-8", newline="\n")
                    return f"{case}-{number} {answer['verdict']}"
            except Exception as error:
                problem = f"{case}-{number} failed: {type(error).__name__} {str(error)[:200]}"
        return problem

    jobs = [(case, n) for n in range(1, args.runs + 1) for case in cases]
    with concurrent.futures.ThreadPoolExecutor(args.parallel) as pool:
        results = []
        for line in pool.map(one, jobs):
            print(line, flush=True)
            results.append(line)
    sys.exit(any("failed" in line for line in results))


if __name__ == "__main__":
    main()
