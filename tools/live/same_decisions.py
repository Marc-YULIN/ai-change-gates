"""Compare gate decisions of two check files. Timings and messages may differ between machines."""
import json
import pathlib
import sys


def decisions(path):
    rows = json.loads(pathlib.Path(path).read_text("utf-8-sig"))
    return {(r["id"], g): (r[g]["status"], sorted(r[g]["failedTests"])) for r in rows for g in ("build", "tests", "acceptance")}


old, new = map(decisions, sys.argv[1:3])
changed = {k: (old.get(k), new.get(k)) for k in old.keys() | new.keys() if old.get(k) != new.get(k)}
for key, value in sorted(changed.items()):
    print(key, value)
print(f"{len(old)} decisions, {len(changed)} changed")
sys.exit(bool(changed))
