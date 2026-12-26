# Shared answers: rerun and regression check

Exploration only. Nothing here is on main.

- **Base:** `dd1abf332`, which is main at `4cccd11ff` plus the example programs.
- **Merge:** `766c184e1`, the eight `spike/backend-answer-*` branches merged in this order: nested-walk, lift, copy-names, switch-reads, runs-code, kept-default, storage-writes, declared-defaults. Two textual conflicts were resolved by hand (`Lowering/LocalReceiverLambdas.cs`, `Emitter/UnitHoisting.EmptySpreads.cs`).
- **Where it ran:** Kyrios, .NET SDK 10.0.113, Release build of the CLI, one program at a time.

Each branch has its own report under `spikes/backend/answers/<name>/`.

## The 17 programs

All 17 leads that misbehaved on the base changed on the merge. Sixteen now print the expected output in every one of their programs. The seventeenth, L22, is refused at compile time, which is the outcome the ref-struct requirements give it (`specs/ref-structs/requirements.md`, Requirement 3, criterion 11). The owner has not ruled on that outcome.

| Group | Programs | Base | Merge |
|---|---|---|---|
| Evaluation order | L01, L02, L03, L05, L06, and the control L00 | a later operand is read first | all read in order |
| A write lands on a copy | L08, L11, L13 | the getter line prints `0` | all print `1` |
| `await` in a method that is not async | L14/b, L15/b | C# error | run and print the expected lines |
| The lifted call | L16/a, L16/b, L17 | the value is never dropped; C# error | `source dropped`; `result 7` |
| A property read once per arm | L19/a, L19/b | 2 and 3 reads, `other` | 1 read, `one` |
| A declared default replaced by zeros | L20/a, L20/b, L21/c | zeros past the limits | the declared default everywhere |
| The derived ref struct's member runs in the base's body | L22/b | prints `-1` | refused, `MIST0250` at `leaf.Go()` |
| Two closings, one copy name | L23/a, L23/b | C# error | run, with separate copies |

The 16 programs that were correct or already refused on the base print the same on the merge: L04/a, L04/b, L07, L09/a, L09/b, L09/c, L10, L12, L14/a, L15/a, L18/a, L18/b, L21/a, L21/b, L22/a, L22/c.

## Checks on the merge

| Check | Result |
|---|---|
| `dotnet build Mist.slnx` | 0 warnings, 0 errors |
| `dotnet format Mist.slnx --verify-no-changes` | clean |
| `dotnet test Mist.slnx` | 39,434 passed, 0 failed |
| `samples/AllFeaturesV2` | prints its baseline |
| Emitted C# for `AllFeaturesV2` (78,582 lines, 248 files) | 11 lines gone and 2 new in 4 files, ignoring temporary numbers; about 260 lines in 15 files counting them |
| `mist build samples/AllFeaturesV2`, warm | 12.42 s on the base, 12.33 s on the merge |

## Size of the merged change

| | Added | Removed |
|---|---|---|
| Source, 72 files | 1,386 | 838 |
| Tests, 29 files | 1,620 | 395 |

- Backend lines: 126,502 on the base, 126,546 on the merge.
- Thread-static fields in the backend: 305 on the base, 309 on the merge.

## Regressions the checks above did not catch

Four reviewers read the eight changes against the base without building anything, and wrote a small program for each regression they expected. I ran every program on both builds. **Twelve are real changes in behaviour and four more make the emitted C# longer for no gain.** The test suite, the baseline and the 17 programs all passed with these in place.

The programs are in `review/` beside this file. Run one with `dotnet run --project Source/Mist.CLI -- run spikes/backend/answers/review/R01 --quiet`.

### Behaviour changed

| Program | From branch | What the program does | Base | Merge |
|---|---|---|---|---|
| R01 | runs-code | passes a value that gets an inserted `Clone()`, then an auto property the `Clone` changes | `before 0` | `before 1` |
| R02 | runs-code | the same, with a list count in place of the property | `before 0` | `before 1` |
| R03 | runs-code | one pattern reads a getter that adds to a list, then tests that list's count | `True`, `True` | `False`, `False` |
| R06 | lift | an `async { }` block inside a lifted call that awaits nothing itself | runs, `result 7` | refused, `MIST0627` |
| R07 | switch-reads | a switch with a guard over a plain struct whose getter writes its own field | 1 read | 2 reads |
| R09 | nested-walk | an `async { }` block that holds a task inside a `for`, with a ref struct local alive across the loop | runs, `result 1` | refused, `MIST0697` |
| R10 | storage-writes | a `?.` read of a struct getter that returns a union | `next: 7` | C# error: `?` cannot be applied to the union type |
| R11 | storage-writes | a call on what a read-only by-reference .NET indexer returns, with a later capture | `key read`, `size read` | `size read`, `key read` |
| R13 | declared-defaults | a derived struct's `: base(...)` argument makes an array of `Cell<T>` | `seen 7` | `seen 0` |
| R14 | declared-defaults | the same in a class constructor's chain argument | `seen 7` | `seen 0` |
| R15 | declared-defaults | the same in a `default { }` block | `seen 7` | `seen 0` |
| R16 | declared-defaults | a public open type closed with a value known only at run time | `mention 1` | refused, `MIST0499` |

R10 and R11 are the reviewers' programs with one word changed each so that they parse (`unknown?` to `unknown`, and a local named `frozen` renamed).

### Emitted C# got longer, output unchanged

| Program | From branch | Base | Merge |
|---|---|---|---|
| R04 | runs-code | `this.Inner.Take(item.Clone());` | a temporary and a second line |
| R08 | switch-reads | `case { Id: 1 }:` | a flag, a cell and `case var _ when (...)` for a switch with one testing arm |
| R12 | storage-writes | `this.Slot?.Peek` | the lent form, which pulls in the ownership runtime: 2,126 emitted lines become 2,442 |
| R17 | declared-defaults | no default code at all | an `Ensure` line and the whole default runtime: 2,088 lines become 2,150 |

### Not settled

- R05 (runs-code) is not a valid program (`MIST0237` on both builds), and its reviewer gave it low confidence.
- One claim against copy-names has no program: two types with one short name in different namespaces would get an unneeded number on a hidden member name.

### Why each happened, by the reviewers' reading

Each output matched what its reviewer predicted from this reading. I did not trace the causes myself.

- **R01, R02, R03.** The old lists answered two questions at once: "does this run code" and "does this read something that later code can change". The new table answers only the first. An auto property read and a list count run no code, so they stopped being read ahead of the code that changes them.
- **R13, R14, R15.** A default is now registered by the body that writes the type. A constructor's chain argument and a `default { }` block are written by other routines, and those routines do not register anything.
- **R06, R09.** Both changed whether a block counts as async. In R06 the lifted call now takes its blocking setting from the shared lambda routine. In R09 a task inside a `for` is now seen, so the block becomes async and then meets the ref-struct rule.
- **R07, R08.** The one planner now applies its receiver exclusions to the one-switch-per-arm shape, which had none, and plans a single arm that nothing can share with.
- **R10, R11, R12.** A `?.` getter now takes the lent form on the flow judgement alone, with no check on what the getter returns or whether it writes. A read-only by-reference indexer now goes down the returned-storage path, which holds nothing ahead of a later capture.
- **R16, R17.** Working out a registration marks a type parameter as read, which lists a run-time closing and then refuses it, and which also turns on the default runtime for programs that never read a default.
