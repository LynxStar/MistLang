# MIST-4704 — Which inputs supply a value

Four ownership readers selected inputs independently at `9f2d14ef9`.
All four now use [Operands](../../../Source/Mist/ProgramModel/Model/Expressions/Operands.cs).
There is one rule for the two kinds of choice and one for the three
conversion forms. The four readers have zero switches of their own over
those forms. The survey's 19 cases in `OriginSurvey.Read` collect facts
about a body and remain separate.

`Alternatives` gives the immediate results in source order. A switch
evaluates its scrutinee and guards, but only arm results can supply its
value. Coalescing offers the left value first. An empty switch has zero
alternatives. A leaf has no selection.

`Conversion` gives one step with its bound site, operand and optional
operator. The operand and site retain the types on both sides, including
the actual result when a cast operator returns a subtype of the written
target. A built-in cast or `as` can expose changeable state. An implicit
change of representation passes the origin through. A selected operator
is a call boundary. `Selected` still gives the leaves to callers that can
skip intermediate types, stopping at every operator.

## Readers

| Reader | What it does with the inputs |
| --- | --- |
| `Origins.Of` | Takes the worst origin over alternatives. Checks `Narrows` at each explicit view. Uses the owned conversion proof for a yielding operator and the result type for other calls. `OfStorage` shares the alternatives while retaining its tuple storage rules. |
| `OriginSurvey.Sources` | Follows selected leaves through assignments and the receivers of method groups and function references. Escape propagation keeps all sharing locals. The duplicate `Stripped` walk is gone. |
| `HeldValues.Reached` | Unions the alternatives. Calls `Of` at each intermediate value to apply changeability. Retains slot capture initializers alongside the converted operand. Operator calls still go through the member signature and the existing intrinsic fallback. |
| `FrameScopes.Value` | Keeps the first frame tie in selection order. A conversion call may carry its argument's lifetime. `Referent` and `Destination` are unchanged. |

The model's `ConvertedValue.Yielded` had a further five-arm copy of the
selection. Moving `Operands` beside the bound expressions lets this reader
share the same steps without a dependency on analysis. `Carried` still
tracks tuple representation and boxing across each step. The existing
flow handoff readers keep their leaf and payload views.

## Scope and tests

No language corrections, changed diagnostics or deferred readers. No
owner documents, baselines or Storm sources changed. No added field or
settable property has a writer outside construction or initialization.
There are no thread-static, thread-local or async-local compiler fields.
The emitter names `AsyncLocal` in generated code.

Three Tier 1 cases cover result order and guard exclusion, successive
conversion steps and a frame carried through a conversion call. Three
Tier 2 cases cover a narrowed alias beside a non-retaining operator,
an explicit view inside an implicit conversion and a captured value
held alongside an operand. No tests were removed or moved.

## Compatibility

The focused ledger passed all 329 cases, including the 135 frame cases
in T003–T005 and 75 origin cases in X123–X128 from the survey.

The built .NET 10 CLI ran each project with `run --quiet` on `9f2d14ef9`
and with the selector change on that base, before removing a redundant
cast in `Sources`. All 473 exit statuses and both output streams matched
byte for byte. Both runs of `AllFeaturesV2` matched all 112,314 bytes of
the baseline.

| Projects | Total | Exit 0 | Exit 1 | Other exits |
| --- | ---: | ---: | ---: | --- |
| Samples | 125 | 118 | 7 | |
| Staged programs | 293 | 250 | 41 | `ChosenExit` 7 and `ConstructorThatThrows` 134 |
| Staged facts | 39 | 14 | 25 | |
| Architecture | 16 | 6 | 10 | |

The seven standalone sample refusals kept MIST0108 for four missing
entry points and MIST0450 for three libraries. Separate builds of
`CSharpReferences/Lib` and `EfCoreMigrations/App.Data` exited 0 silently.
`mist test samples/Testing --quiet` passed all five tests before and
after. Only the external runner's restore time (108 to 111 ms) and test
time (9 to 10 ms) changed in that command's stdout.

## For the owner

None.
