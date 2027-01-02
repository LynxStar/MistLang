# Slice: what a task yields, and which bodies drop one

MIST-4996, under [the requirements](../requirements.md) and [the design](../design.md). The rules are requirements 7 and 8 of
[`specs/drop-semantics`](../../drop-semantics/requirements.md) and
[`specs/func-async-auto-await-fix`](../../func-async-auto-await-fix/bugfix.md).

**Path.** It starts where a binder, an analyzer or the backend holds a type, a selected method or a bound call. It decides
whether the type is a task and what it yields, whether a value of it may have to be waited for, and whether the call is the
`Drop` that completes one. It continues where a binder has settled a call, and decides which bodies drop a task, which
methods each body calls, and how a trial's records join its parent's. It ends at the sets Stage 5 reads.

Where a drop is inserted, how an await is lowered, when a trial is accepted and which `Drop` a type is given are not on it.
The last is [drop synthesis](drop-synthesis.md).

## Mapping

"Borrowed" has the meaning the design gives it.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `TaskResult.Of(type)` | pattern | `IMistType? TaskRecognition.ResultOf(IMistType subject)` | Pure; the argument is borrowed | The construction's own argument object. The definition is known by its ordinal full name, `Standard.Task<>` or `Standard.ValueTask<>` | Absent unless it is a construction over exactly one argument | No allocation |
| `IsTask(type)`, `IsValueTask(type)` | pattern | `bool IsTask(IMistType subject)`, `bool IsValueTask(IMistType subject)` | Pure | As above | False | No allocation |
| `Yielded(returnType, isAsync)` | method | `IMistType Yielded(IMistType returned, bool isAsync)` | Pure | One layer is taken off. Otherwise the same object comes back | Outside an async member, and for a type that is no task, the type itself | No allocation |
| `Unaliased(type)` | pattern | `IMistType Unaliased(IMistType subject)` | Pure | One step, only from `Standard.Task` or `Standard.ValueTask`, and only to a construction | Any other alias is its own answer | No allocation |
| `Awaits(type)` | recursion over `UnionMembers.Of` | `bool Awaits(IMistType subject)` | Pure | A union is found through aliases and refinements with `IndexerWalk.Unwrapped`, at every depth | False for an alias or a refinement of a task that is in no union, as before | Stops at the first member that waits. One enumerator for each union |
| `IsDrop(method)` | pattern | `bool IsDrop(IMethod method, IMistType? owner)` | Pure | By the owner's ordinal full name | False without an owner | The owner is read before the name now. Both are stored values |
| `Dropped(expression)` | pattern | `IFailureValue? Dropped(IFailureValue expression, ITaskDropFacts facts)` | The bound nodes are borrowed | The receiver object the access holds | Absent for another expression, a call that selected no method, another method, or a callee that is no member access | The facts are one shared object |
| `TaskDropRegistry` state | set, dictionary of sets | `class TaskCallLog` | One for each `BindingRecords`, so a trial has its own. Methods are borrowed | Methods by reference, so namesakes stay apart | None | One more object for each log |
| `RecordDrop(enclosing)` | method | `void RecordDrop(IMethod? enclosing)` | Stores the method | Kept once | Ignored outside a body | None beyond the set |
| `RecordCall(enclosing, callee)` | method | `void RecordCall(IMethod? enclosing, IMethod? callee)` | Stores both | One edge for a pair | Ignored when either is absent or both are one object, and then no entry is made | One set for a caller's first call |
| `Absorb(attempted)` | method | `void Absorb(TaskCallLog attempted)` | Copies the edges and leaves the trial unchanged | Each edge passes `RecordCall` again, so absorbing twice changes nothing | None | As before |
| `Dropping`, `Callers` | live set, live keys | `IReadOnlySet<IMethod> Dropping`, `IReadOnlyCollection<IMethod> Callers` | Live views the log owns | In the order first recorded | Empty | `RecordedSet` and a cast read them as `Method`. One object for each question |
| `CalleesOf(method)` | `TryGetValue` | `IReadOnlySet<IMethod> CalleesOf(IMethod method)` | A live view of a known caller | As above | For an unknown caller an empty set of its own, which is not live and makes no entry | One view, and the empty set as before |

The path has no source `out` parameter, no iterator and no record copy. The misses of the dictionary are CLR calls. A set
changed while a reader walks it throws, as before.

An absent type, method or expression is answered as no task, although the signatures do not admit one.

The bound nodes are C#, so the slice asks for what it cannot read:

| `ITaskDropFacts` | Fact |
|---|---|
| `Called(expression)` | The method a call selected. Absent for another expression |
| `OwnerOf(method)` | The type that declares it |
| `Callee(call)` | The expression called |
| `AccessedOn(callee)` | The receiver of a member access. Absent for another expression |

They state facts. Every decision above is in `Source/Mist.ProgramModel/Model/TaskRecognition.mist` and `TaskCallLog.mist`.

## A trial

`BindingRecords` stays C#. Each trial gets a new log, and an accepted one is absorbed into its parent's. A rejected trial is
never absorbed, so nothing it recorded is seen. The log is construction state, and no node of the finished model holds one.

## Cost

Measured on an Apple arm64 machine with .NET 10 and Debug assemblies, the best of nine alternating rounds, with 200,000
iterations for a single operation and 3,000 for an absorbed log. Each pair ran in one process, so its two numbers compare;
numbers of different columns are noisier. The log rows leave out the 24 B of `TaskDropRegistry` itself.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| `IsTask` of a `ValueTask` | 20 ns, 0 B | 23 ns, 0 B | 23 ns, 0 B |
| `IsTask` of another construction | 19 ns, 0 B | 19 ns, 0 B | 22 ns, 0 B |
| `Unaliased` of Standard's alias | 13 ns, 0 B | 13 ns, 0 B | 24 ns, 0 B |
| `Awaits` of a class | 14 ns, 0 B | 13 ns, 0 B | 17 ns, 0 B |
| `Awaits` of a union whose third member waits | 82 ns, 32 B | 83 ns, 32 B | 94 ns, 32 B |
| `Dropped` of a drop | 16 ns, 0 B | 30 ns, 0 B | 33 ns, 0 B |
| A new log and its first call | 56 ns, 488 B | 54 ns, 488 B | 65 ns, 488 B |
| A call recorded before | 13 ns, 0 B | 14 ns, 0 B | 19 ns, 0 B |
| Absorb 20 callers of up to 6 methods | 3,564 ns, 9,536 B | 3,142 ns, 9,536 B | 4,458 ns, 9,536 B |
| `CalleesOf` a known caller | 8 ns, 0 B | 14 ns, 24 B | 16 ns, 24 B |
| `CalleesOf` an unknown one | 12 ns, 64 B | 15 ns, 88 B | 16 ns, 88 B |

## The bridge

| File | Role | Removed when |
|---|---|---|
| `Model/TaskRecognition.ProgramModelSeed.cs`, `Model/TaskCallLog.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `TaskResult.cs` | Keeps the signatures the binders, Stage 5 and the backend call, and states the facts of a bound call | Bound expressions and methods are Mist's |
| `Model/TaskDropRegistry.cs` | Keeps the signatures the binders, `BindingRecords` and Stage 5 call | The binders and the entities are Mist's |
| `Model/RecordedSet.cs` | Reads a live set of contracts as a set of `Method` | The readers use the contracts |

## Proof

| Claim | Where |
|---|---|
| Exact names and arity, the argument's identity, one layer, the two aliases, unions through names and refinements, the intrinsic `Drop`, the shape of the call, and absent inputs | `TaskRecognitionTests`, Tier 1 |
| Absent ends, self edges, repeats, namesakes, unknown callers, live views, the set questions, and a trial apart from its parent | `TaskDropRegistryTests`, Tier 1 |
| The binders and Stage 5 read these answers | `AwaitOperandBindingTests`, `AsyncBindingTests`, `ClrTaskCallCompletionTests`, `ConditionalCallBindingTests`, `BindingAttemptTests`, `MemberWaitsTests` and `ReferenceReceiverTests` |
| The selected assembly holds the rules | `TaskRecognitionTests` compares it with the one the build selected |
| Everything else is unchanged | The full suite on both builds |
