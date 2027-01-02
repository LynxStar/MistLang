# Slice: which storage a member writes

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4891.

**Path.** It starts where every generic member's body has been read for its direct writes and its calls. It covers
keying those effects by member and direction, closing defaulted and constructed parameters through the calls, the fixed
point over the calls, and the answer a binder reads. Reading a body and applying a substitution are not in it.

The implementation is `Source/Mist.ProgramModel/Construction/Binding/StorageWrites/StorageWritePropagation.mist`.

## Mapping

"Borrowed" has the meaning the design gives it. The propagation holds the model's own members and type parameters, and
builds no graph beside them: a call stays an edge of the collected effect, read by its index.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `TryWrites(member, side, context, out writes)` | `out` with a re-entry guard | `StorageWriteAnswer StorageWriteLedger.Read(IStorageWriteMember member, bool isStore)`: `Writes` is optional and `IsDeferred` says it is absent | The ledger lives as long as the builder context and its trials, which share it. An answer borrows its set | By reference; a caller asks `IsDeferred` and never compares answers | Deferred while solving, and before anything is solved. A known empty set is an answer | One answer object per read |
| `computing` and `computed` | fields | `bool Begin()`, `Settle(solution)`, `End()` | One solution, kept for the life of the ledger | None | `Begin` is true only for the caller that must solve. `End` without `Settle` leaves the question open | Lazy, on the first read, as before |
| `Solve(roots, context)` | dictionaries of sets | `class StorageWriteSolution`: `Find`, `Add(member, isStore, body)`, `Solve()`, `WritesOf`, `Summaries` | Owns the summaries; borrows members and bodies | A summary is keyed by member reference and direction | A member without a summary answers from its signature | Eager. `Summaries` is in the order added, so passes do not depend on hashing |
| `(object Member, StorageAccess Side)` | tuple key | `(IStorageWriteMember, bool)` | Borrowed | The entities do not redefine equality, so the key compares by reference | None | A value, as before |
| `HashSet<TypeParameter>` of one key | set | `class StorageWriteSummary`: `Member`, `IsStore`, `Body`, `Writes`, `Absorb(parameters)` | Owns its set | Parameters by reference, in the order found | `Absorb` drops a parameter outside the member's scope and returns whether the set grew | One object and one set per key |
| `StorageEffect` | class | `abstract IStorageWriteBody`: `Direct`, `Defaulted`, `Constructed`, `CallCount`, `IsInScope`, `CalleeOf`, `Passed`, `TakeDefault`, `Construct` | Borrowed for the solve, then held with the solution | By reference | None | `TakeDefault` and `Construct` may add calls to the same body, so calls are read by index |
| `StorageEdge` | record struct | The index of a call in its body. `CalleeOf(call)` gives the key it reaches | Borrowed | `(caller, call, parameter, isConstructed)` closes one parameter once | None | No projection of the edge |
| `FromSignature(member, side)` | static | `abstract IStorageWriteSignatures`: `WritesOf(member, isStore)` | New set for its caller | Parameters by reference | None | On demand, as before |
| The foreach over a callee's set | iteration | The same, over a copy when the callee is the caller itself | The copy lives for one call | Same order | None | One list per self call and pass |

No helper on this path is an iterator method. The only iteration materialized is the copy above, and the copies of
`Defaulted` and `Constructed`, which C# made too.

`IStorageWriteMember` is an empty contract that `Method`, `Property`, `Indexer`, `Field` and `MemberType` implement.
Mist does not store a value typed `unknown`, a union has no name a C# caller can spell, and a wrapper would lose the
entity's identity.

A method has one classification, so `Read` answers a method asked for a store from its body. A constructor also writes
what its signature takes in. Both are decided in Mist.

## Ends

Both loops end. The fixed point only adds parameters of a member's own scope. Closing handles a parameter of a call once,
and a call it adds stands for a part of the construction the argument spells.

## Temporary C# boundary

| File | Role | Removed when |
|---|---|---|
| `StorageWritePropagation.ProgramModelSeed.cs` | Seed twin for the default build | The default build starts from a Mist compiler |
| `StorageWriteBody.cs` | Shows `StorageEffect` and `FromSignature` as contracts and applies `TypeSubstitution` | The collector and the substitutions are Mist's |
| `StorageWriteSummaries.cs` | Gathers roots, finds the canonical member, closes the ledger in a `finally`, and returns sets of `TypeParameter` to the callers | Its callers and the entities are Mist's |
| `IStorageWriteMember` on the entity classes | Names what a summary can be keyed by | The entities are Mist's and share a contract |

## Cost

Measured on an Apple arm64 machine with .NET 10 and Debug assemblies, through the C# callers' own methods: the best of
five runs after warm-up, with 50,000, 1,000 and 1,000,000 iterations for the three kinds of row. Solving includes
reading the bodies. Differences of about 20% in the solving times are noise between runs.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| Solve one member | 2,974 ns, 2,904 B | 2,306 ns, 2,912 B | 2,167 ns, 2,912 B |
| Solve one member that calls itself | 2,516 ns, 4,040 B | 2,613 ns, 4,096 B | 1,992 ns, 4,112 B |
| Solve a chain of 100 members | 196 us, 307 KB | 231 us, 343 KB | 183 us, 343 KB |
| Solve a cycle of 100 members | 176 us, 308 KB | 191 us, 344 KB | 179 us, 344 KB |
| Read a member that writes one parameter | 33 ns, 32 B | 111 ns, 376 B | 118 ns, 376 B |
| Read a member that writes nothing | 33 ns, 32 B | 59 ns, 104 B | 68 ns, 104 B |
| Read a bodiless member | 156 ns, 600 B | 196 ns, 672 B | 194 ns, 672 B |

A read that finds writes copies them into a set of `TypeParameter`, since a set is not covariant. The copy goes when
the callers read the contract. Reads happen only for a receiver closed with `unknown`.

## Proof

| Claim | Where |
|---|---|
| The fixed point equals what the calls reach, with and without cycles, in every order of declaration | `StorageWritePropagationTests`, Tier 1, against a separate search of the calls |
| Direction, scope, bodiless fallback, constructor inputs, defaulted and constructed parameters | `StorageWritePropagationTests`, Tier 1 |
| A known empty answer differs from a deferred one, and an unfinished solve is asked again | `StorageWritePropagationTests`, Tier 1 |
| The collector, the substitutions and the propagation together | `StorageWriteSummaryTests` and `StaticGenericReceiverStorageEffectsTests`, Tier 2 |
| A body asked about while it is being solved is refused once by its own binding, through the selected assembly | `StorageWriteTargetTests`, Tier 4 |
| Everything else is unchanged | The full suite on both builds |
