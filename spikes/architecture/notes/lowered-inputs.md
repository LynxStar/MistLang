# Lowered operation inputs

## One description

Three functions each listed the same 15 operations with direct operands.
`Data/OperationInputs.Visit` lists them once. The three readers now contain
zero operation inventories. `StorageDefault` has no inputs. The existing
`StepWalk.FunctionOf` identifies the two operations that introduce another
body, `MakeFunction` and `Start`.

The visit reports a receiver, a target and arguments in that order when
present. A member receiver is a holder. A clone uses its input once as a
value and associates that same value with its target. Each passed argument
retains its slot and passing mode. A read and each non-value argument need
a location. An allocation reports its element type before the size, and a
test reports its tested type after its value.

| Reader | What it reads |
| --- | --- |
| `StepWalk.DirectOperands` | Collects the operands in visit order. A nested function contributes no direct operands. An unknown operation returns `null` so `BodyPaths` can still refuse it. |
| `BodyLowering.CheckClosed` | Discovers operand parts, target keys and additional types. A call contributes its owner and closed arguments except unknown and lifted values. A property contributes its owner. Constructors and clones contribute their keys without adding target types. Lowering resolves an implicit view constructor from its facts. It checks nested signatures and blocks separately. |
| `BodyShape.Operation` | Checks each operand in its stated role, each argument slot and possible write, and every explicit target with its receiver, owner and type arguments. It checks each nested body in its own scope and independently refuses an unknown operation. |

## Scope and tests

The survey calls for restructuring only. There are no language corrections
or new probe programs. Path analysis keeps its own decisions about reads,
output arguments, captures and releases. No reader was left on a duplicate
inventory. No owner documents, samples, baselines or Storm sources changed.

| Tier | Added cases | Removed cases | Invariant |
| --- | ---: | ---: | --- |
| 1 | 8 | 0 | Input order, operand roles, passing modes, target types and nested body boundaries |
| 2 | 1 | 0 | Shape and path checks each reject an unknown operation |
| 3 through 6 | 0 | 0 | Existing coverage retained |

No new field or settable property is assigned outside its declaration or
constructor. There are no thread-static, thread-local or async-local fields
in `Source/Mist`. The existing `AsyncLocal` string names a type in emitted C#.

## Verification

I compared the .NET 10.0.113 CLI at `b07769329` with the same sources plus
the refactor. As architecture probes arrived on `main`, I built the CLI
with and without the refactor on each new base. The last pair at
`e720f5981` covered all 16 architecture probes. Each comparison also
included `AllFeaturesV2`. All 1,343 generated C# files matched by relative
path and byte content (2,288,619 bytes). Every `AllFeaturesV2` run printed
the 112,314-byte baseline and had empty stderr.

| Projects | Count | Exit codes on both builds |
| --- | ---: | --- |
| Samples, including the two library builds and `Testing` under `mist test` | 125 | 121 exited 0 and four without standalone entry points exited 1 |
| `spikes/backend/staged/programs` | 293 | 250 exited 0, 41 exited 1, `ChosenExit` exited 7 and `ConstructorThatThrows` exited 134 |
| `spikes/backend/staged/facts/programs` with the CLR receiver fixture built | 39 | 14 exited 0 and 25 exited 1 |
| `spikes/architecture/programs` | 16 | Six exited 0 and ten exited 1 |

All stderr and program stdout matched byte for byte. For `Testing` the
only changes in the test runner's stdout were the restore and test durations.
All five tests passed both times. A separate pair of library builds for
`Testing` exited 0 with empty stdout and stderr.

The focused ledger passed 68 cases. The initial full ledger passed 29,380
cases. The solution built with zero warnings and the format check passed.

## For the owner

None.
