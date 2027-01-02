# Assignment targets and compound updates

This slice follows Assignment, Unary and Postfix in `Grammar/Mist.storm`, readonly-locals
requirements 3–4 and unknown-type's storage restrictions. It owns AssignmentTargets and
CompoundAssignmentBinder's decisions; operator binding, conversions, arithmetic proof,
analysis and the other expression binders remain their existing services.

## Contracts before implementation

| Source path | Mist signature and responsibility | Ownership, equality, failure and evaluation |
|---|---|---|
| AssignmentTargets.BarePostfix overloads | `object? WriteTargets.BarePostfix(object, IAssignmentSyntaxFacts)` | Borrow syntax identities. Walk only empty precedence repetitions, the comparison relational form, nonrange and postfix unary. Stop at any unsupported form without visiting children. No lists or syntax copies. |
| AccessNodeOf and AccessNodeBefore | `object? WriteTargets.Access(object, IAssignmentSyntaxFacts)` and `Before(object, int, IAssignmentSyntaxFacts)` | Return the exact preceding suffix or primary. Unwrap parenthesized assignments only without an assignment tail. Preserve source anchors and no access through unsupported syntax. |
| HasFailedType, ContextualTypeOf, HasFailedMemberType | `bool WriteTargets.HasFailedType(IFailureValue, IAssignmentTargetFacts)`, `IMistType ContextualType(IFailureValue, IAssignmentTargetFacts)`, `bool HasFailedMemberType(LookupResult?, IAssignmentTargetFacts)` | Borrow entities. Local initializer failure alone does not fail its usable declared type. Retain contextual storage types on errors. Field/property failure bits are interop facts, never recomputed. |
| Bind | `IFailureValue CompoundUpdates.Bind(object, string, ICompoundUpdateSite)` | Bind target once under read-write and null target contexts. Return immediately on rejected type arguments. Bind value under the unnarrowed storage type and original failure flag, then map the operator. Context scopes close before the next step, also on exceptions. |
| BindIncrement, Increments, OwnOne | `IFailureValue CompoundUpdates.Increment(IFailureValue, string, ICompoundUpdateSite)`, `bool Increments(IMistType, ICompoundUpdateFacts)`, `IFailureValue? OwnOne(IMistType, ICompoundUpdateSite)` | Own typed boxed integral one before fallback literal. Error and parameter recovery remain admissible; Char, Decimal and nonnumeric types do not increment. Borrow underlying entities. Preserve prefix/postfix form from the site. |
| Make, Unnarrowed | `IFailureValue CompoundUpdates.Make(IFailureValue, BinaryOperatorKind, IFailureValue, ICompoundUpdateSite)`, `IFailureValue Unnarrowed(IFailureValue, ICompoundUpdateFacts)` | A narrowed local gets a fresh declared read with the same local and anchor. Bind the operator on the original narrowed read. Binary projection retains converted right, selected operator, closing, parameter types and ambiguous operators. Exactly two helper arguments select the divisor; guarded remainder comes from the proof verdict. Fallback retains the original value and operation type. Finished nodes are immutable. |

The two source `out` results stay inside ordinary service adapters: BindVoidCoalescing's
rejected-type-arguments flag is read through the binding site after the target, and
MakeBinary's verdict is exposed as its exact SafeGuardedRemainder fact. No source iterator,
record or record copy belongs to either owned file. Existing external operator selection
and proof services retain their lazy behavior; this slice never enumerates their candidates.
The site borrows its BindingContext and BuilderContext for one call. Its stored transient
flags never enter the model or a registry. Result objects share existing entity objects,
conversion nodes and metadata lists. No structural key or equality implementation changes.

## Bridges and retirement

* WriteTargets and CompoundUpdates `.ProgramModelSeed.cs` files are default-build twins;
  remove them when the default compiler bootstraps from Mist.
* AssignmentTargets.cs retains its signatures and forwards to WriteTargets.
  AssignmentTargetFacts.cs reads bound-node and member bits. AssignmentSyntaxFacts.cs
  exposes grammar fields and tags, without choosing a write site. Remove these when
  syntax and bound entities can be named directly by the Mist slice.
* CompoundAssignmentBinder.cs forwards to CompoundUpdates. CompoundUpdateSite.cs handles
  context lifetimes, service calls and immutable C# node construction. CompoundUpdateFacts.cs
  exposes entity shape and the existing numeric/underlying services. Remove these when
  contexts, operator services, bound entities and constructors are callable directly in Mist.
  CompoundLiteralSite in that file only constructs typed literals and has the same retirement condition.

## Verification and cost

Dedicated Tier 1 tests cover direct target and update decisions. Existing Tier 2 compound
binding tests cover the internal chain, and existing analysis and storage seam tests protect
its consumers. Assembly assertions select MistProgramModel in the variant and Mist.Core in
the default. Both builds use the same commit with distinct checkouts and fresh external
Storm/ProgramModel output directories. Allocation measurements are recorded below.


On Darwin arm64, .NET 10.0.13, a Release harness over the Debug compiler at
`f5f53112551e7bf05e777c496d0922b260c738eb` used compiled delegates to the real
AssignmentTargets and CompoundAssignmentBinder consumers. Inputs and contexts were
constructed once, outside measurement. After 1,000 warmups,
GC.GetAllocatedBytesForCurrentThread measured 100,000 calls per query and 10,000
bindings of `x += 2` against a hand-built Int32 local.

| Consumer | Default seed, B/call | Mist target, B/call |
|---|---:|---:|
| AccessNodeOf for `x.Y` | 0 | 0 |
| AccessNodeOf for `((x.Y))` | 0 | 0 |
| HasFailedType for a declared local | 0 | 0 |
| OwnOne for Int32 | 88 | 88 |
| Whole compound binding | 4,256 | 5,560 |

The last row includes existing operator binding, conversions and proof services;
it is not an isolated cost of this slice. The target walk creates no list and
keeps no traversal state beyond one borrowed node. Explicit integer comparisons
of its syntax/storage tags avoid boxing through Mist's general enum equality
lowering. Reference identity of the borrowed syntax and entities is unchanged.
