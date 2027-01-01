# Abstract indexer and property bodies

Requirement 13.3 of the abstract type unification spec reserves defaults for
methods. An attribute does not change whether a declaration is a slot or has
an implementation.

A parsed property used its accessor nodes, while a parsed indexer reached the
token recovery scan. The two paths for block members now share one accessor
check. The parser takes each accessor list and its braces from the parsed
member. Expression-bodied properties still supply their own arrow. For a
declaration that backtracks, recovery uses the grammar to step over each
attribute list and checks the remaining declaration for body markers. There
were two attribute-dependent recovery operations, collecting whether an
attribute contained parentheses and suppressing an indexer's body diagnostic
on that basis. Both are gone. Recovery still reaches later members after a
syntax error.

## CLI probe

Run `mist run spikes/architecture/programs/AbstractIndexerDefault --quiet`.
The CLI exits 1 with empty stdout in both runs. Every diagnostic listed below
is `MIST0127` and retains its existing text, “Property slots cannot have
default implementations. Only methods can have defaults.”

| Member | Before | After |
| --- | --- | --- |
| Plain indexer | 2:21, opening brace | 2:21, opening brace |
| Indexer with `[Foo(1)]` | No diagnostic | 3:33, opening brace |
| Plain property | 4:11, arrow | 4:11, arrow |
| Property with `[Foo(1)]` | 5:20, arrow | 5:20, arrow |

## Tests and state

Four Tier 2 cases use hand-built token streams. They cover the probe's four
members and their exact ranges, an attributed indexer with a complete or
incomplete block accessor, and attributed indexer and property slots beside
a default method. One of these cases replaces the Tier 3 row that admitted
the attributed indexer with a block. No fields or settable properties were
added.

## Regression checks

The CLI comparison on base `4f7e1cc94` covered 125 samples, 332 staged
programs and five architecture probes. The 461 projects outside this
correction matched on exit status, stdout and stderr when `Testing` was built
as a library. Running `mist test` on `Testing` also passed all five cases
both times, with only the restore and test duration lines varying.
`AllFeaturesV2` matched its checked-in stdout baseline in both runs.

## For the owner

No open language decisions.
