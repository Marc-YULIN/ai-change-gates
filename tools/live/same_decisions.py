"""Compare the gate decisions of two check files.

Every gate must reach the same decision, and a blocked change must fail at least one test that also failed in the
archive. The full list of failed tests may differ: whether a concurrency test catches a wrong change depends on how
the machine interleaves the requests. Such differences are printed, not hidden.
"""
import json
import pathlib
import sys


def decisions(path):
    rows = json.loads(pathlib.Path(path).read_text("utf-8-sig"))
    return {(r["id"], g): (r[g]["status"], set(r[g]["failedTests"])) for r in rows for g in ("build", "tests", "acceptance")}


def compare(old, new):
    changed, notes = [], []
    for key in sorted(old.keys() | new.keys()):
        before, after = old.get(key), new.get(key)
        if before is None or after is None or before[0] != after[0] or before[1] and not before[1] & after[1]:
            changed.append((key, before, after))
        elif before[1] != after[1]:
            notes.append((key, sorted(before[1] ^ after[1])))
    return changed, notes


if __name__ == "__main__":
    old, new = map(decisions, sys.argv[1:3])
    changed, notes = compare(old, new)
    for key, tests in notes:
        print("same decision, different failing tests:", key, tests)
    for item in changed:
        print("DIFFERENT DECISION:", *item)
    print(f"{len(old)} decisions, {len(changed)} changed")
    sys.exit(bool(changed) or not old)
