# Runtime-dependent slot inference

[Port design](../design.md) and [requirements](../requirements.md). The path starts where `TypeArgumentInference`
asks `ISlotInference` for the value of an argument's `unknown` slot, and where a selected method, a method group or
an extension property is asked whether anything carries each dependent slot its closing leaves `unknown`. It ends at
the ordered captures of the selected candidate or at the first `SlotNotInferable` report.
[Runtime dependent values](../../runtime-dependent-values/requirements.md) Requirements 8.3 and 11.8 govern it.
The shape walk that finds a slot (`TypeArgumentInference.Match`), declared domains and the generic call registries
stay with their own paths.

## Mapping

There are no source `out` parameters, iterators or record copies here. The nullable value tuple of a refusal becomes
a named class. Every type, parameter, candidate and capture is the entity the C# model made, borrowed by reference.

| C# form | Mist signature | Ownership, identity and failures | Evaluation and allocation |
|---|---|---|---|
| `SlotInference(interner, written)` | `DependentSlots(ISlotFacts facts, IReadOnlyList<SyntaxNode> written)` | One per selection attempt, so a rejected attempt's captures go with it. Written arguments are borrowed. | Two dictionaries, as before, keyed by candidate reference through the comparer the adapter supplies. |
| `Unknown(candidate, parameter, argument, closing, ordinal)` | `ITrialCapture? DependentSlots.Capture(ISlotCandidate candidate, ITypeParameter parameter, ISlotArgument argument, IConstructedType closing, int ordinal)` | The first declared slot with the ordinal must be dependent, have an argument and have a contract. Otherwise absent, with nothing recorded. The read is typed by that slot's contract, not by the parameter's. A refused capture is absent too. | Facts are read in the original order. One capture request per accepted slot, and a candidate's list only after its first capture. |
| `path` and `Spanning` | `Path(argument, closing)`, `Spanning(argument)` | The ancestor path is present only where the held definition is another type than the slot's member type. The first written argument that spans the bound node names the capture, otherwise the bound node. | One path search at most. Direct indexing over the written arguments. |
| `Nested(candidate, parameter, argument)` | `void DependentSlots.Nested(...)` | The first refusal of each candidate is kept. | The shown type is built for every call, as before, since building interns. |
| `CapturesOf`, `RefusedFor` | `IReadOnlyList<ITrialCapture> CapturesOf(candidate)`, `SlotRefusal? RefusedFor(candidate)` | Captures in the order made. Empty for a candidate with none. The adapter reads them as `SlotCapture`. | One array for the selected candidate, in place of its live list. Nothing is added after selection. |
| `RefuseCall` | `SlotRefusal? DependentSlots.Refuse(ISlotUse? selected, IReadOnlyList<ISlotCandidate> uninferred)` | A selected candidate is judged by what carries its slots. Without one, only the first uninferred candidate's nested refusal counts. | A selected candidate never reads the recorded refusals. |
| `RefuseUncarriedReceiver`, then `RefuseUncarriedMethod` | `SlotRefusal? SlotCarriers.FirstUncarried(ISlotUse use, bool readsArguments, ISlotFacts facts)` | Block slots come before method slots, each in declaration order. Only an instance member with a value receiver reads the block's receiver, and only where the slot is its direct argument. A method group's argument carries a slot of its closing or of an enclosing one. A method slot no parameter mentions is passed over. | A substitution is applied only to a dependent slot that is not a pack, then to the source of the one refusal. One `SlotUse` per selected call, method group and extension property. |
| `Unknowing` | `IMistType SlotCarriers.Shown(IMistType type, ISlotFacts facts)` | An unknown value becomes the one `unknown` type, through arguments, enclosing types, inputs and results. Purity is kept. Another type is returned as it is. | Arguments, then the enclosing type, then the construction. One list per construction, as before. |

`ISlotCandidate` is an empty contract that `IOverload` extends, because Mist's `object` is `unknown` and cannot key a
dictionary. `ISlotArgument` gives one argument's held type, node, text and contracts, and makes the capture through
`SlotValueBinder`. It holds the bound expression, which the slice cannot name.

## Bridge lifetime

Paths are under `Source/Mist/ProgramModel/Construction/Binding`.

| File | Role | Removed when |
|---|---|---|
| `DependentSlots.ProgramModelSeed.cs`, `SlotCarriers.ProgramModelSeed.cs` | Default-build twins | The default build starts from a Mist compiler |
| `SlotInference.cs` | The `ISlotInference` entry points, and the diagnostic | Inference, overload choices and diagnostics are Mist's |
| `SlotFacts.cs` | Slot facts, the capture request, a use's closings and the interner | Parameters, expressions, substitutions and the interner are Mist's |

`ProgramModelContracts.props` excludes both twins by filename, so the Mist build has no C# decision to fall back to.

## Cost

macOS arm64, .NET 10.0.13, a Release harness over the Debug compiler assemblies, best of five rounds after 20,000
warm-up calls. Each row makes a fresh `SlotInference`, as a selection attempt does. "C# before" is the replaced class
in the same process.

| Operation | C# before | Default twins | Mist slice |
|---|---|---|---|
| Judge a call of an ordinary method | 59 ns, 208 B | 85 ns, 336 B | 108 ns, 336 B |
| Judge a call of a method with one known slot | 95 ns, 296 B | 205 ns, 440 B | 181 ns, 440 B |
| Capture one slot and take the captures | 1,244 ns, 1,312 B | 1,141 ns, 1,464 B | 1,173 ns, 1,464 B |
| Record one nested refusal | 256 ns, 676 B | 234 ns, 560 B | 249 ns, 560 B |

An ordinary call pays 128 bytes for its `SlotUse`, `SlotFacts` and decision object.

## Proof

| Claim | Where |
|---|---|
| Eligibility, ordinals, ancestor path, written name, order, isolation by candidate, first refusal, one request per slot | `DependentSlotsDecisionTests`, Tier 1 |
| Direct and enclosing carriers, static and instance receivers, packs, block before method, shown types | `SlotCarrierDecisionTests`, Tier 1 |
| The real inference consumer | `SlotInferenceDecisionTests`, Tier 1 |
| Method groups, extension methods and properties, and the report | `SlotMethodGroupBindingTests`, `ExtensionPropertyClosingTests`, `BodySiteClosingBindingTests`, Tier 2 |
| The selected build supplies the decisions alone | The assembly theory of `DependentSlotsDecisionTests` |
