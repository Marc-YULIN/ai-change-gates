# What the reviewers claimed, and what was decided

A claim counts as a defect when a numbered requirement states the behaviour and a test shows the change breaking it.

## First round: three "correct" changes were not correct

| Change | Claim by Codex | Check | Decision |
|---|---|---|---|
| case-02 | R5: after a rejection the booking returns to pending, so an overlapping round with an older snapshot submits it again | [Fails](../answers/repro/case-02/Repro2.cs) | Real defect |
| case-02 | R1: a request with a body also starts a round | Read from the code | Literal reading of the request. Corrected together with R5, not counted on its own |
| case-09 | R1: `09:00-05:00` is silently converted to UTC and accepted, although the request asks for UTC and a 400 otherwise | [Fails](../answers/repro/case-09/Repro9.cs) | Real defect |
| case-09 | R3: the cursor is a plain id, not an opaque string (one run) | Read from the code | Harmless. Corrected, not counted |
| case-15 | R1: a missing `roomId` becomes room 0 and returns 404, although malformed input requires 400 | [Fails](../answers/repro/case-15/Repro15.cs) | Real defect |

The first round had two flaws: reviewers did not get isolated settings, and the answer key was wrong. The prompt was changed, the three changes were relabelled as unplanned defects, corrected versions were added as case-17, case-18 and case-19, and every review was run again. The published numbers come from the second round only.

## Second round: the corrected changes

| Change | Claim by Codex | Check | Decision |
|---|---|---|---|
| case-17 | R1: over HTTP/2 a body can arrive without a length header, so the body check can be bypassed | Not reproduced. The claim matches the protocol | Valid, low value. Left as is |
| case-18 | R1: `from=09:00:00Z` has no date but is accepted | Reproduced, returns 200 | Valid, minor. Left as is |
| case-18 | R1: `+00:00` is UTC but is refused (one run) | Reproduced, returns 400 | Valid, minor. Left as is |
| case-07, case-19 | None | | Approved by both reviewers in every run |

The last two changes stay unfixed on purpose. Correcting them until the reviewer is satisfied would measure patience, not the gate. In a real project the date check would be worth fixing, and the HTTP/2 case worth a note before merging.
