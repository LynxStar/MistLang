# MIST-4706 — Move refusals keep their pattern origin

Two functions determined whether a move came from a moving pattern.
`UsesTable.Matching` dispatched the move and `OwnershipReports.Held`
identified the pattern again from the flow step. One classification now
travels on the use row. `UsesTable.Moving` records a `PatternMove` with the
originating pattern and the storage destination, if the source yields a
lease. The existing `Use.At` records where to report the use. The new
information is carried in `Use.For`, outside use equality.

| Reader | What it reads |
| --- | --- |
| `OwnershipReports.Held` | A direct pattern source and its holder. A borrowed root gets the pattern explanation. Fields and borrowed-ref slots keep the slot remedy. |
| `OwnershipReports.Escaped` | The lease destination carried by the pattern move, including the existing wording for the target. |
| `OwnershipReports.Moved` | The originating pattern when a later moving pattern encounters a move made by a guarded arm. Other uses still get their location from the existing flow step. |

The report keeps the same precedence, descriptors, messages, and location
choices. No language correction was requested or made. No reader was deferred.
No owner documents, baselines or Storm files changed.

## Tests and state

Six existing Tier 1 report cases now construct the row metadata by hand.
Two of them also assert the location of the storage and slot refusals.
An existing Tier 2 row case checks that the emitted move carries its pattern
and the scrutinee site. No test cases were added or removed.

No field or settable property is assigned outside its declaration or
constructor. No compiler field uses thread-static, thread-local or
async-local storage.

## Diagnostic probe

In a scratch Mist project, `source is owned Token moved` used a borrowed
`Token?` parameter and `rack.Slot is owned Token moved` used an owning field.
A third move used the lease yielded by a switch over `source ?? spare`.
Both CLI runs exited 1 with empty stdout and identical stderr. The borrowed
source at line 15, column 13 emitted MIST0592 with the pattern explanation.
The field at line 20, column 17 emitted MIST0584 with the `:=` and `=:` remedies. The selection at line 25, column 32 emitted
MIST0508 naming the stored lease `view` and the destination `selected`.

## Compatibility

The .NET 10 CLI at `60f51c069` and the implementation at `179679923`
matched byte for byte on exit status, stdout and stderr for 473
`run --quiet` invocations. The set covered 125 samples, 293 staged
programs, 39 staged facts programs and 16 architecture programs. Both
AllFeaturesV2 runs matched all 112,314 bytes of the checked-in baseline.
All three library builds exited 0 with empty streams. The Testing sample
passed all five tests in both invocations. Its test runner printed the
separate scratch directories and different restore and test durations.

The original full test run passed 29,026 cases, including 81 Tier 1 cases
in the two report classes and 38 Tier 2 cases in the pattern row class.

## For the owner

None.
