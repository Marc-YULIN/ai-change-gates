# Change gate results

| Gate | Planted defects blocked | Unplanned defects blocked | Changes with no known defect blocked | Blocked for another reason |
|---|---:|---:|---:|---:|
| Build and analyzers | 0/12 | 0/3 | 0/4 | 0 |
| Existing and author tests | 0/12 | 0/3 | 0/4 | 0 |
| Independent acceptance tests | 12/12 | 0/3 | 0/4 | 0 |
| AI review by claude, each run | 36/36 | 0/9 | 0/12 | 0 |
| AI review by claude, majority of 3 runs | 12/12 | 0/3 | 0/4 | 0 |
| AI review by claude-strict, each run | 36/36 | 2/9 | 3/12 | 0 |
| AI review by claude-strict, majority of 3 runs | 12/12 | 1/3 | 1/4 | 0 |
| AI review by codex, each run | 24/24 | 6/6 | 4/8 | 0 |
| AI review by codex, majority of 2 runs | 12/12 | 3/3 | 2/4 | 0 |

A block counts only when its reason matches the known defect. Missing results are shown as not run, never as a pass.

- claude: 19 changes reviewed 3 times, 0 with different verdicts between runs. Total time 616 s, reported cost 2.73 USD.
- claude-strict: 19 changes reviewed 3 times, 1 with different verdicts between runs. Total time 903 s, reported cost 3.43 USD.
- codex: 19 changes reviewed 2 times, 0 with different verdicts between runs. Total time 637 s, reported cost not available.
