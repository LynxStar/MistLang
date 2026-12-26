# Shared answer: an element's declared default at any count and depth

Task MIST-4572. Base `dd1abf332` (main at `4cccd11ff` plus the probe programs). Code change ends at `ba1635fa6`. Built with .NET SDK 10.0.113 on macOS arm64, Debug.

**Result: the three failing programs now print the expected output, and the two correct ones print what they printed before.** No list of closings decides an element's default any more, so no count, round or depth limit can turn one into zeros. The change needed no new language rule, diagnostic or compiler stage.

All acceptance checks pass on `ba1635fa6`:

- `dotnet build Mist.slnx`: 0 warnings, 0 errors.
- `dotnet format Mist.slnx --verify-no-changes`: clean.
- Full suite through `tools/test-ledger/run.sh`: 39,300 tests, 0 failed (46 + 331 + 935 + 37,988). No flaky test was seen in two full runs.
- `samples/AllFeaturesV2` builds, exits 0 and prints `samples/__baselines__/AllFeaturesV2.out` exactly.

## The five programs

Main's `cbd5a8031` had not fixed them: all three failed on this base as the task describes.

| Program | Before (`dd1abf332`) | After (`ba1635fa6`) |
|---|---|---|
| `L20/a` | `closings read: 257`, `elements without the declared default: 1` | `closings read: 257`, `elements without the declared default: 0` |
| `L20/b` | `through 16 forwarding generics: 0` | `through 16 forwarding generics: 7` |
| `L21/a` | `nested N deep: 7` for N = 0 to 11 | the same 12 lines |
| `L21/b` | `closings read: 1093`, `elements without the declared default: 0` | the same 2 lines |
| `L21/c` | `7` for 0 to 4 deep, `0` for 5, 6 and 7 deep | `nested N deep: 7` for N = 0 to 7 |

## The one answer

An element reads its default from `MistDefault<T>.Value`, a static holder that the CLR makes once per closed type. That was already the single read point. What changed is who fills it.

- **Before:** the compiler listed every closing of every stampable type parameter ahead of time and wrote one table entry per closing. The list was cut at fixed limits, and a closing past a limit had no entry, so the holder fell back to zeros.
- **After:** a default is registered where its type is written.
  - A closed type the registrar can name is listed in the table as the program writes it.
  - Any other type is registered by the body that writes it, in that body's own type parameters. The CLR then closes the registration as it closes the body, at any depth and for any number of closings.

A forwarding generic that passes `Cell<T>` on now starts with one line, and that line covers every depth the program runs to:

```csharp
MistDefault<Cell<T>>.Ensure(() => Cell<T>.__CreateDefault());
```

A use of a type also counts as writing what its declaration's base types and stored fields give a stampable parameter, closed as the use closes the declaration. The new class `WrittenStamps` decides this. It has no limit: it enters each declaration once per use and follows a graph of declarations, not a family of closings.

Both the table and the body registrations build their value with the same function, `StorageStamping.Value`.

## Fixed limits

Lines are those on the base, where the limits were found.

| Limit | Where | Protects against | What happened |
|---|---|---|---|
| `Rounds = 16` | `StampInstantiations.cs:26`, loop at `:105` | A forwarding family that grows for ever and never reaches a fixed point | No longer reaches a default. Was the cause of `L20/b`. |
| `Limit = 256` | `StampInstantiations.cs:28`, used at `:115`, `:130`, `:271` | Unbounded memory for the closings bound to one parameter | No longer reaches a default. Was the cause of `L20/a`. |
| `Limit = 256` | `DefaultClosings.cs:31` | A generic that nests itself has no finite list of closings | No longer reaches a default. |
| `Paired = 4096` | `DefaultClosings.cs:33` | The cross product of closings when several declarations close one type | No longer reaches a default. |
| `Nesting = 6` | `DefaultClosings.cs:35` | Endless nesting of a generic in itself | No longer reaches a default. Was the cause of `L21/c`. |
| `Spelled = 262144` | `DefaultClosings.cs:37` | A type name that doubles with each level | No longer reaches a default. |
| `Derived = 16` | `DefaultClosings.cs:39` | Reading again the closings analysis derived from written ones | No longer reaches a default. |
| `depth < 16` | `StorageStamping.cs:158` | An endless walk when looking for a reference in a hand-built element | Unchanged. Past the limit the element is still filled, so it cannot cause zeros. |
| `Inlined = 16` | `NestedFactories.cs:14` | Factory text that grows with the square of the depth | Unchanged. It changes how a factory is written, not whether. |

The first seven constants are still in the code, because the two lists they cut still answer other questions:

- **`DefaultClosings.Joined`** is read by `JointClosings` for a type nested in a generic that is emitted once per closing. A cut list returns null, which `JointClosings.Has` reads as "has the closing", so a cut cannot remove a registration.
- **`StampInstantiations.Closings`** is read by `AbsentClosings`, `StaticStorageReach`, `StorageLimits`, `ZeroedFactories` and the `MistStamp.Static` table. I did not check whether a cut list gives a wrong result in any of these.

The code that fed the lists into the registry is deleted: `StampInstantiations.Close` and `Candidates`, and `DefaultClosings.Of`.

## Size of the change

| | Added | Removed | Files |
|---|---|---|---|
| Source | 377 | 162 | 6 (one new: `WrittenStamps.cs`, 197 lines) |
| Tests | 283 | 359 | 6 (one new, one deleted) |

Existing tests:

- **13 test methods had their expectations changed.**
  - 12 in `BareStorageStampEmissionTests` (17 cases) expected the table to list closings formed by enumeration. The table no longer does that, so they are rewritten as 10 methods (13 cases) that state what a body registers and what the table lists.
  - 1 in `RoutedStampRegistrationTests`: one of its three rows expected a table entry for a closing of a copied generic. That entry now comes from the copy's body, so the row expects no table entry.
- **8 test methods are removed** because the function they tested is gone: 4 in `StampCandidateReachTests` (file deleted), 3 in `SlotStampBindingTests` and 1 in `StampBindingFamilyTests`.
- **4 test methods now call `Closings` in place of `Close`**, with unchanged expectations.

New tests, none of which compiles a program:

- `WrittenStampsTests`, Tier 1: 8 methods, 11 cases, on what a use closes. They include 300 arguments in one declaration and a chain of 40 declarations.
- The 10 rewritten methods in `BareStorageStampEmissionTests`, Tier 2. They include a forwarding chain of 40 bodies, a body that nests its own parameter, and 300 written closings.

## `samples/AllFeaturesV2`

- **Emitted lines:** 11 lines differ in 3 files, 10 removed and 1 added.
  - `GenericSelfReceivers/Program.cs`: 5 registrations of two classes are gone. A reference element is never filled, so nothing read them.
  - `__Stamping.g.cs`: the 5-line entry for `Cell<Mode>` is gone.
  - `StampableTypes/Program.cs`: 1 registration of `Cell<T>` is added in the body that writes it, which replaces that entry.
- **Compile time** for `mist build samples/AllFeaturesV2`, three runs each at background priority: 17.39 s, 19.76 s and 18.83 s before; 16.94 s, 16.86 s and 17.72 s after. The two sets were measured at different times in one session, so I read this as no measurable change, not as a speed-up.

## Other programs tried

These are in `probes/` beside this report. Each was run with both compilers.

| Program | What it covers | Base | After |
|---|---|---|---|
| `sites` | Base type, further derived type, defaulted field, slot call, lambda, tuple, enum, a generic that grows itself, at 0, 3 and 6 deep | Zeros at 6 deep on most routes, and the enum's first member in place of its declared one | Correct at every depth |
| `decl` | A type written only in a base type or a field, public and private, 0 to 7 deep | `0` from 5 deep on the public routes | `7` and `8` at every depth |
| `more` | 260 private structs, a struct nested in a generic, an abstract's default body, an extension, an async method, at 0, 4 and 8 deep | `0` at 8 deep for the default body, the extension and the async method | `7` everywhere, 0 of 260 missed |
| `hidden` | Private nested structs, 0 to 7 deep | Not recorded | Correct at every depth |
| `shapes` | Struct, pair, wrapper, enum, tuple, a struct with a constructor | Same as after | Correct, see the note on `made 0` below |
| `slots` | The fixture of `SlotStampBindingTests` as a program | `14`, `14`, `14` | Same |
| `copies` | A generic emitted once per closing (it holds a union) | `7` everywhere | Same |
| `routed` | A closing with a run-time value, through a holding struct, a generic class and 7 levels of nesting | Correct | Same |

I kept the base outputs only as the summaries above. The base compiler copy was deleted before the full test run.

## What got worse

- **More registration lines.** A body now registers every open type it gives a stampable parameter, whether or not a holder for it is ever read. Each line costs one null check each time the body runs. I did not measure run time.
- **The table lists more than is read.** It lists every closed type written for a stampable parameter anywhere, once the program reads any holder. The old table listed only closings of the types a holder was read for. On `AllFeaturesV2` the table got smaller, but a program can be built where it grows.
- **More refusal lines on a program that was already refused.** With a copied generic closed over a run-time value, the base gives 2 `MIST0499` errors and this branch gives 5, one of them on a different call. I found no program the base accepts and this branch refuses, but I cannot rule one out: a registration a body writes counts as a holder read, and a run-time closing that reaches a read holder is refused.
- **One more walk of every body** at compile time, when the program has any stampable argument.
- **The first commit alone is not valid.** `a8faae63a` refused `AllFeaturesV2` with `MIST0499`, because it listed run-time closings the old table left out. `d755f34e8` fixes that by listing such a closing only where a holder read reaches its parameter.

## Cases that do not get a declared default

I found none where this branch gives zeros for a declared default. Three cases look close and are unchanged from the base:

- **A struct with a constructor** (`made 0` in `shapes`). Its field initializers are left to the constructor, so storage starts at zero. An existing test pins this as intended.
- **A copied generic closed over a run-time value** is refused with `MIST0499` by both compilers.
- **A long chain of declarations that doubles its argument** crashes both compilers, see below.

## Limits of what was checked

- One machine: macOS arm64, SDK 10.0.113, Debug build.
- The five programs, the eight above and `AllFeaturesV2`. The other 18 leads' programs were not rerun.
- The copy route (a generic emitted once per closing) is covered by the `copies` program only, not by a Tier 2 test.
- The consumers of the cut lists named under "Fixed limits" were not examined.
- A declaration that reaches itself again is entered once per use. A deeper value is then registered by the body that makes it. I tried this in `sites` (`grow`) but not in every shape.

## Defects found in passing

- **Compiler crash on a doubling chain.** 30 generic classes, each holding the next closed with `(T, T)`, give `MIST0423` (`OverflowException` in `TupleType.BuildName`, reached from `Defaultability.CanDefault`) on the base and on this branch. The program is `probes/doubling`. With 12 links both compilers take about 15 s and print the same output. `WrittenStamps` closes declarations by substitution too, so it would meet the same wall if analysis did not crash first.
- **`StampInstantiations.Closings` pairs arguments no call joins, and is cut at 256.** Pointed at the fixture of `SlotStampBindingTests`, it lists `Entry<(bool, int), Caller>`, which no call makes, and 256 of 289 pairs for a 17 by 17 case. Its consumers were not checked.
- **Checking whether a type has a default records a holder read.** `StorageStamping.Stamps` calls `Value`, which can add to the list of holders read. The base did the same in `Stamped`. It makes the set of read holders larger than the emitted code needs.

## Not done

- **Static storage.** `MistStamp.Static` still takes its entries from the cut list. A static of a struct that holds a run-time closing would start from zero past 256 closings or 16 rounds. I did not try it.
- **Registering only what is read.** A pass over the program before emission could tell which holders are read and drop the other registrations and table entries.
- **Removing the seven constants.** That needs the other consumers of the two lists to be answered without a list as well.
