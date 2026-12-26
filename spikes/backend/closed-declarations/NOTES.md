# Closed declarations before emission (MIST-4564)

**The existing lowering accepted 46 of the 82 bodies on new declarations.** Counting each original
body once, coverage rose by 44 bodies and 143 statements. Thirty-nine newly covered bodies are inside
generics and five are callers. Two callers account for 91 statements between them,
`TargetTypedNew.Program.RunDemo` and `ReadonlyContexts.Program.RunDemo`.

Of the 735 generic definitions in the source model, 42 became 51 closed declarations.
All the gains came from generics the backend could already print in generic form, or their callers.
**None of the 13 converted bodies previously printed under a specialization scope lowered** after
the step removed that scope. They still need the operations that forced specialization.
For example, `OptionalTypeParameters.Api.Bare` loses its generic method and copy blockers, but still
tests an optional. `SubstructuralFieldDiscipline.LinearHolder.Drop` has concrete storage to release.

## Observable output

On macOS arm64, .NET SDK 10.0.113, all four configurations compiled and ran
`samples/AllFeaturesV2`. With both switches absent, lowering alone, closing alone, and both enabled,
`cmp` found **zero differences** from `samples/__baselines__/AllFeaturesV2.out`, including type-name
lines. Each stdout file contains 3863 lines and 112314 bytes, with SHA-256
`2a07f1aea9bc67700f4085ec700e683ebd557c65060a595d0ef22d790739cb52`.
The comparison covers stdout only. Reflection, binary compatibility and exceptional exits may differ.

The solution build at `f72a1965f` finished with zero warnings and zero errors. Solution-wide format
verification passed. The original lowering-only run on `5730cf47a` and the final control agreed on
every emitted body's key, kind, statement count, outcome, reasons and release count. No tests were
added and the full suite was outside the spike.

## Design

`MIST_SPIKE_CLOSED_DECLARATIONS=1` selects the experiment. At the start of `StandardPipeline.Emit`,
after the diagnostics gate and before constructing the emitter, build a separate view of the bound
program. There is no change to declaration printing or the lowering gate. The only backend edit adds
columns to the optional measurement output.

1. **Find declarations and uses.** `Families` walks source units, nested types, extension blocks,
   delegates and local functions. It uses Stage 5's `DeclarationClosings.Reach` with source seeds from
   recorded applications and bodies. Include callable substitutions, `GenericCalls`, bound invocations
   and function references. Deduplicate by declaration identity and ordered arguments using
   `TypeIdentity.Same`. Enumerating only the interner picked up projected library signatures, including
   large numbers of array shapes. The source survey also follows dependencies through other closings.
2. **Choose the whole declaration.** Require known arguments for each use, except a type's self form
   over exactly its own slots. Clone synthesis often contributes that self form even if no source
   member uses it. Allow its derived conformance and rebuild it over the new type. Reject other bases
   and dispatch contracts. If any closing or reference fails, retain the entire original declaration.
   Rescan after a removal because the fallback can bring back references in its original body.
3. **Build the copies.** `Closing` allocates a distinct graph per argument vector. New names use a
   serial suffix so equal simple argument names cannot collide with one another. They are local to a
   compilation. Memoize by reference before following edges, including the member's link to its owner.
   This preserves shared locals and ties recursive references to the new definition. Copy parameters,
   fields, accessors, constructors, methods, scopes and bodies. Empty the declaration's parameter list,
   substitute types, and turn the self application into the declaration itself. Retain syntax anchors.
   A weak table links each copied model node to its original, including through a second copy.
   Type arguments substituted for slots stay the actual argument objects.
4. **Redirect uses.** `Projection` starts at every source unit. Expand declaration lists, match class
   members and constructors through the receiver's construction, and match generic callees through the
   inferred or written arguments on the reference. Update both the selected method and the reference
   used to name it. Clear its type arguments. An explicit static call such as
   `Program.Identity<string>` also carries the old method result on the access. Leaving that edge in
   place took the walk back to the generic method through its parameter.
5. **Reconnect by identity.** Record reverse edges and allocate shells for all affected parents before
   filling any of them. Unchanged subgraphs can stay shared. Project compilation units, entry points,
   the qualified type table and the generic call registry. Filter the constructed-type sequence for
   removed definitions. Build a clone derivation over the projected types. Pass this model into the
   ordinary emitter. Every name needed by a closed body is available before the emitter runs.

The first working subset covered 31 definitions and 36 closings. It lowered 42 of 58 resulting bodies
with identical stdout. The small widening uses the existing substitution for composite types including
optionals and functions, and allows some classes with owned storage. This reaches cases that were
already being emitted several times. The experiment stops short of general nested constructions.

## What was counted

A declaration is a distinct source-model object that declares slots. This includes Standard, synthesized
storage projections and cloned declarations. A closing in this census is a distinct vector with no free
parameters found by `TypeParameterOccurrences.In`. A captured value or `unknown` may therefore count as
a closing for the census and still disqualify the declaration. Open vectors are a separate column.
The counts describe what the survey and call records see, including transitive forms. Dynamic call
counts and emitted specializations can differ. The key uses a declaration's own arguments.
Enclosing arguments on nested types and receiver arguments on generic methods are not extra dimensions.
Aliases may already have expanded and extension blocks can have no recorded vector of their own.

| Kind | Definitions | Closings | Open vectors | Definitions converted | New declarations |
|---|---:|---:|---:|---:|---:|
| Class | 264 | 1713 | 1179 | 24 | 29 |
| Struct | 41 | 306 | 78 | 2 | 2 |
| Method including local and extension methods | 197 | 457 | 61 | 16 | 20 |
| Abstract type | 49 | 1603 | 799 | 0 | 0 |
| Operator | 165 | 7 | 0 | 0 | 0 |
| Alias | 13 | 71 | 16 | 0 | 0 |
| Extension block | 6 | 0 | 0 | 0 | 0 |
| **Total** | **735** | **4157** | **2133** | **42** | **51** |

**693 definitions and 4106 closings** stay on the existing path. First refusal wins, so rows are
exclusive. The large numbers for dependent slots and other declaration kinds include Standard's
sized arrays and the automatically derived `IClonable` applications respectively.

| Reason in descending order of definitions | Definitions | Closings |
|---|---:|---:|
| Dependent slot | 173 | 1908 |
| Special method, including operators | 165 | 7 |
| Method outside an ordinary non-generic top-level concrete type | 45 | 117 |
| Mix of closed and open uses beyond self | 42 | 162 |
| Pack | 41 | 131 |
| Other declaration kind | 40 | 1483 |
| Supplied type, inheritance or conformance | 37 | 109 |
| Argument outside the simple concrete or enum subset, or arity mismatch | 30 | 60 |
| Open uses only | 22 | 0 |
| Nested type or generic member | 21 | 29 |
| Constructed type over a parameter in the copy | 21 | 33 |
| Newtype clone or ownership projection | 11 | 12 |
| Construction through a type parameter | 11 | 12 |
| Indexer, operator, default block, packed region or Standard type | 6 | 10 |
| No recorded closing | 5 | 0 |
| Unknown argument | 4 | 8 |
| Call to another generic method | 4 | 6 |
| Unit argument | 3 | 6 |
| Contract on method host | 3 | 3 |
| Type used inside another type | 2 | 2 |
| Pattern directly on a parameter | 2 | 2 |
| Reference missing from the closing set | 1 | 1 |
| Parameter outside the substitution | 1 | 1 |
| Local function, capture or context | 1 | 2 |
| Pack on same method host | 1 | 1 |
| Constructed constraint | 1 | 1 |

## Lowering

MIST-4560 milestone 3, unchanged eligibility. A distinct body key is (owner, member, source offset).
Count non-block statements once per body, and require every emission of that body to lower. New names
increase the denominator. Repeating the calculation with original names via the origin link gives the
same 2605 keys as the control, with 44 gains and zero losses.

| Run or subset | Emissions lowered | Distinct bodies lowered | Statements lowered |
|---|---:|---:|---:|
| Lowered only | 862 / 3187 | 857 / 2605 (32.9%) | 1205 / 11544 (10.4%) |
| Both | 913 / 3197 | 908 / 2619 (34.7%) | 1361 / 11568 (11.8%) |
| Both, grouped by original names | same | 901 / 2605 (34.6%) | 1348 / 11544 (11.7%) |
| New declarations only | 46 / 82 | 46 / 82 | 59 / 112 |
| New declarations grouped by origin | same | 39 / 68 | 46 / 88 |

Each cell below gives **bodies / statements in those bodies / bodies blocked only by this reason**.
Ranked by the larger body count across the two runs. As in the first spike a body can contribute to
several reasons. Each run had 211 distinct reasons.

| Blocker | Lowered only | Both |
|---|---:|---:|
| type: constructed generic | 789 / 6140 / 15 | 757 / 5872 / 15 |
| member: declared in a generic type | 601 / 1354 / 34 | 549 / 1288 / 30 |
| call: member of a generic type | 363 / 4727 / 0 | 353 / 4487 / 0 |
| type: type parameter | 362 / 741 / 0 | 306 / 666 / 0 |
| construction: not a class or struct | 268 / 3987 / 0 | 260 / 3746 / 0 |
| type: optional | 240 / 2466 / 12 | 242 / 2470 / 17 |
| operator: built-in operator over a non-primitive | 204 / 1905 / 7 | 204 / 1905 / 7 |
| type: refined | 198 / 1924 / 15 | 198 / 1924 / 15 |
| type: array or span | 173 / 2772 / 6 | 173 / 2772 / 6 |
| member: generic method | 168 / 298 / 2 | 152 / 276 / 2 |
| conversion: constructed generic to constructed generic | 160 / 3158 / 0 | 160 / 3158 / 0 |
| call: generic method | 130 / 2391 / 0 | 127 / 2323 / 0 |
| expression: IndexExpression | 127 / 2387 / 1 | 127 / 2387 / 1 |
| pattern: type test through a union, a refinement or dependent captures | 121 / 1826 / 0 | 121 / 1826 / 0 |
| type: function | 107 / 1535 / 1 | 107 / 1535 / 1 |
| access: TypeResult | 97 / 867 / 0 | 97 / 867 / 0 |
| backend: member emitted async | 89 / 1329 / 16 | 89 / 1329 / 16 |
| call: closing, spread or catch machinery | 88 / 1229 / 0 | 88 / 1229 / 0 |
| type: union | 84 / 999 / 0 | 84 / 999 / 0 |
| call: callee MemberAccessExpression | 83 / 1447 / 0 | 81 / 1383 / 0 |

The top four blockers still involve generics. The 36 new bodies that fell back include ten blocked
by optionals, five by enum values, four by storage releases and three by calls through abstract types.
Counts overlap. A body that loses one blocker can acquire a more specific one when the argument is known.

## What actually disappeared from emission

The following are counts at `LoweredBodyPath.Record`, before returning to the existing body emitter.
The first two rows include all bodies. The last two compare the original definitions that this step
replaces with the new bodies. Each column counts emissions with that scope or plan active. The probe samples these values once per emission.

| Group | Lowering requested lifetime plan | Current type copy | Method copy | Width scope | Carried or renamed receiver |
|---|---:|---:|---:|---:|---:|
| Lowered only | 268 | 712 | 47 | 70 | 2 |
| Both | 277 | 704 | 42 | 70 | 2 |
| Replaced originals | 0 | 8 | 5 | 0 | 0 |
| Their replacements | 9 | 0 | 0 | 0 | 0 |

The eight type-copy emissions were constructors and `Drop` on the two `LinearBox` declarations and
the two closings of `LinearHolder`. The five method-copy emissions were `Bare`, `Spelled` and `Echo`
on `OptionalTypeParameters.Api`. **None of those 13 bodies lowered** after closing. The linear
constructors hand off an owned value, the drops release storage, and the optional methods still use
optionals. For this part of the hypothesis the experiment removed the ambient decision and gained
zero bodies. All the observed gains came from other declarations and their callers.

The distinction matters for estimating what code could go away.

- In `TypeEmitter.Declarations.Emit` an existing specialized type uses
  `UnionSpecialization.InstancesInScope`, `OpenedIn`, `TypeNameEmitter.Opening` and
  `TypeEmitter.Specializing(instance)`. It can also need `SlotBases.Separate` and
  `SlotBaseEmitter.EmitDeclaration`. The newly declared type takes the single `EmitDeclaration` path.
- In `TypeEmitter` the corresponding method loop uses `UnionSpecialization.CopiesIn` and
  `TypeEmitter.Specializing(method, arguments)`. Both specializing overloads enter
  `SlotReach.OfSpecialized`, `UnionSpecialization.For` and `TypeNameEmitter.Substituting`.
  These scopes are unnecessary for the new declarations. Constructors and calls can use the member's
  actual name. No new spelling routine was needed.
- **Shared checks remain.** The existing emitter still asks `UnionSpecialization.Specializes`,
  checks `MonomorphSet.MethodSpecializations` and `Monomorph.PacksIn`, and consults ambient state
  in common routines. The lowered gate itself still asks `Monomorph.InScope`,
  `UnionSpecialization.CopyOf`, `ReceiverSpelling.Carries` and `ReceiverSpelling.This`. The answers
  are ordinary. This branch cannot remove those queries while other declarations still use the
  original representation. No widths or receiver rewrites were eliminated in this subset.

## Analysis facts and identity

The original analysis gate runs once. The emitter sees a new model identity. This has an important
cost even for bodies the projection did not touch. `FlowGraphs.Enter(model)` selects a fresh cache.
The origin link lets the probe compare measurements and inspect keys. Applying a parameter can change ownership, releases and what is reachable.

| Fact | Key and consumer | How the copy gets it |
|---|---|---|
| Control flow and readings | `FlowGraphs` holds a weak entry per model and reference-keyed body roots inside it. Graphs refer to bound nodes. | Built on demand over projected roots. A graph of the original would point at the wrong expressions and locals. |
| Constructor signatures | `FlowGraphs.Shared.PublishConstructors` uses types, bodies and constructor identities. | The emitter publishes for its model. Chain and storage queries must refer to that model's constructors and fields. |
| Ownership and purity | `FlowGraphs.Check` reaches `OwnershipResults.Of(model)`. Signatures are per member, findings per root and member, tiers by local, clone decisions by clone expression. | A fresh model triggers the signature and ownership computation including its purity seed. A source local alone cannot describe the tier of all its instantiations. This can mean whole-program work. |
| Clone derivation | `CloneDerivation` indexes concrete and abstract types, subclasses and conformers. Lowering receives `FlowGraphs.Shared.Clones`. | Rebuild the index from the projected types. Copy the synthesized method with the new self result and rebuild its self conformance. Merely looking up the generic definition loses the new storage types. |
| Releases | `LocalLifetimes.Plan` takes root, method and storage holder. It keys releases by declaration or owner and other decisions by expression or local. | Computed on the projected body. Nine lowering attempts asked for a plan where the originals asked for none. Eight fell back. The `AutomaticClone.Box` constructor lowered with zero explicit releases. Existing emission also plans via `LifetimeLowering.Enter` when it handles a body. |
| Refinements | `SlotRefinements.kept` by capture, `entered` by position, `present` by expression, `proven` by expression and slot. | Passed through. The key probe found zero overlaps between changed body nodes' origins and the 454 kept keys. The other three maps were empty. No rerun or origin translation was needed here. A changed capture or narrowed slot would need translation of keys and types or a new proof. |
| Well-known types and type relations | Boolean by well-known name, conversions and ownership predicates by type, `OwnedReceivers.Of` by method. | Reuse the well-known declaration and ask the pure predicates on the new inputs. |

These are the dependencies exercised by the design. Plan and scope counts and refinement key overlap
are measured. Graph and ownership behavior follows the cache and call paths in the source. The
experiment does not establish which computations could safely be shared by an incremental solver.

## Why this stops here

- **No general copy API.** Names, result types, owners and most body edges are get-only or init-only.
  A parameter's local is a distinct object pointing to it. An invocation can carry a selection, a
  method reference, an access with another result type, and already substituted parameter types.
  Updating only the definition or only the invocation leaves a split graph. The prototype uses
  `MemberwiseClone` and reflective field replacement on fresh shells. This depends on backing field
  names and list shapes. It does not provide an exhaustive traversal of value records, maps, scopes
  or future node kinds. A production implementation needs typed construction and rewriting, explicit
  reference edges and stable declaration identities. The measurements use the normal `BodyWalker`.
- **Interning is observable.** Each closing has a local interner for substitution. The projected
  model filters the enumerated constructions but shares other interner caches. It does not rebuild
  every key, nested application, attached binding scope, assembly back-reference or namespace index.
  A complete phase needs one canonical projected type space and the ability to rebuild every
  containing type, including functions, aliases, qualified types, arrays and nested owners.
- **Binding registries are inputs to printing.** Redirecting a method can copy its host and change
  the identities of unrelated siblings. `GenericCalls` is rebuilt, but `VariadicUses` keys widths
  by original method and constructor constraints, task drops, optional and composite applications
  and type namings retain binding identities. A trial accepting a method beside pack methods lost
  pack handling and produced MIST0026 at `VariadicSpecialization.Program.Maybe`. A wider trial with
  constructed constraints and nested generic signatures produced missing specialized types,
  incompatible calls and misplaced awaits in `OpenUnions`, `ResultFoundation` and `StandardList`.
  These were failures of the experimental projection. The conservative checks leave those shapes
  alone. A general solution would rebuild the use tables and the transitive closing set together,
  including a consistent mapping for siblings in fallback declarations.
- **Validity after substitution.** With both switches on, a switch on `T` in
  `BitwiseOperators.Program.Generic` worked. With closing alone, the original emitter tried a
  string pattern against an integer and the generated program failed to compile. Both pattern
  forms directly on a parameter now cause fallback. Supporting them needs a decision on the
  reachable arms after substitution while preserving evaluation and diagnostics.
- **Other exclusions.** Construction through a parameter needs the selected closed constructor.
  Inheritance, abstract and external contracts need slot and dispatch mappings. Open recursion
  and calls through generic hosts need propagation and a bound on expanding cycles. Dependent
  values, packs and unknown views need explicit runtime identity, widths, carriers or witnesses.
  Owned projections, newtype clones, packed storage, captures and local functions need remapped
  storage, scopes and lifetime facts. Names also need collision checks and stability across separate
  builds. This prototype assumes a single whole program and the observed sample shapes.

## Size

Physical lines including blank lines, then nonblank lines. Counted with `str.splitlines()` because
the source convention omits the last newline. The five files under `Source/Mist/ClosedDeclarations`
contain no comments. Reflection makes a line count per expression or statement class misleading.

| File | Responsibility | Lines | Nonblank |
|---|---|---:|---:|
| Families.cs | Declaration inventory, application survey, early refusals, report | 205 | 181 |
| Closing.cs | Declaration, method, member, local and body copies, scope and type substitution | 220 | 184 |
| NodeCopies.cs | Shared field and list copying, origin table | 103 | 86 |
| Projection.cs | Receiver and call selection, references, parent graph, reconstruction and registries | 381 | 337 |
| Survey.cs | Node and analysis-key probes | 69 | 62 |
| **Step** | | **978** | **850** |

Within `Projection.cs` lines 103–181 handle receivers, invocations, function references, constructions
and member selections. Lines 182–198 expand declaration lists, 199–303 handle field edits and
reconnection, and 304–381 build the model view. Outside the step there are six added driver lines,
twelve added and two removed lines of backend measurement, and a Python summarizer.

## Reproduction

Use a .NET 10 SDK. These commands assume macOS arm64 and unset spike variables on entry. Start with
a fresh report directory because the lowered report appends. The compiler runs once per row.

```sh
taskpolicy -a dotnet build Mist.slnx
reports=$(mktemp -d)
mist=Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll
run_sample() {
    mode=$1
    shift
    env "$@" MIST_SPIKE_CLOSED_REPORT="$reports/$mode.families" \
      MIST_SPIKE_LOWERED_REPORT="$reports/$mode.tsv" \
      taskpolicy -a dotnet "$mist" run samples/AllFeaturesV2 --quiet > "$reports/$mode.out" &&
      cmp samples/__baselines__/AllFeaturesV2.out "$reports/$mode.out"
}
run_sample off
run_sample lowered MIST_SPIKE_LOWERED_BODIES=1
run_sample closed MIST_SPIKE_CLOSED_DECLARATIONS=1
run_sample both MIST_SPIKE_CLOSED_DECLARATIONS=1 MIST_SPIKE_LOWERED_BODIES=1
python3 spikes/backend/closed-declarations/measure.py "$reports/closed.families" \
  "$reports/lowered.tsv" "$reports/both.tsv" 250
cat "$reports/closed.families.nodes"
taskpolicy -a dotnet format Mist.slnx --verify-no-changes
```

`MIST_SPIKE_CLOSED_REPORT` names a tab-separated census with kind, declaration, closing count, open
count, outcome and readable argument vectors. Its presence also adds original owner and method, copy
status, lifetime plan and four scope flags to the MIST-4560 report. The original nine columns remain
usable by `spikes/backend/lowered-bodies/measure.py`. In the comparison a changed owner or method name
identifies a new closed declaration. Other projected nodes can also be copies.

The node survey found 31 types, 82 methods including constructors, 82 body roots and 618 distinct
body nodes under the new declarations. Every one of those nodes had an origin. It found zero open
types among member signatures, field and property types, local declarations, expression results
and pattern narrowings. Across source bodies it counted 93 invocations, function references and
constructions targeting new members, zero targeting their original members, zero old expression types
and zero old explicit field or property targets. This check does not cover every side table or prove
the absence of generic references in arbitrary future bound node kinds.
