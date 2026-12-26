# Change gate results

| Gate | Planted defects blocked | Unplanned defects blocked | Changes with no known defect blocked | Blocked for another reason |
|---|---:|---:|---:|---:|
| Build and analyzers | 0/12 | 0/3 | 0/4 | 0 |
| Existing and author tests | 0/12 | 0/3 | 0/4 | 0 |
| Independent acceptance tests | 12/12 | 0/3 | 0/4 | 0 |
| AI review by claude, each run | 36/36 | 0/9 | 0/12 | 0 |
| AI review by claude, majority of three | 12/12 | 0/3 | 0/4 | 0 |
| AI review by codex, each run | 25/36 (11 not run) | 7/9 (2 not run) | 4/12 (4 not run) | 0 |
| AI review by codex, majority of three | 1/12 (11 not run) | 1/3 (2 not run) | not run | 0 |

A block counts only when its reason matches the known defect. Missing results are shown as not run, never as a pass.

- claude: 19 changes reviewed three times, 0 with different verdicts between runs. Total time 616 s, reported cost 2.73 USD.
- codex: 2 changes reviewed three times, 0 with different verdicts between runs. Total time 671 s, reported cost not available.
