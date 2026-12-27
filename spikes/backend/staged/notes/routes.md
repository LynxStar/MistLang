# Routes and value closings

## Responsibilities

The Routes programs each isolate an observable conversion, closing or dispatch decision for manual comparison. Their manifests make them independently runnable.

* `Facts/PackedFacts.cs` projects the packed shape, valid bit ranges and comparison information into storage inputs.
* `Storage/PackedRegionLayout.cs` describes the byte locations and C# field representations for a packed region.
* `Tree/TreeBuilder.Packed.cs` constructs C# storage access, initialization and nested component writes.
* `Tree/TreeBuilder.PackedBits.cs` holds the reversible mapping from a component to its bits.
* `Tree/TreeBuilder.PackedNumbers.cs` builds checked numeric entry and exit on the same layout.

## Conversion decisions

I recorded the input, target and explicitness at the route query in a temporary census build. These are all the distinct missing pairs at the starting revision. Repeated uses of a pair share the answer.

| Input and destination | Decision |
| --- | --- |
| `Header ↔ ushort`, `IdentityPacket ↔ byte`, `SignedByte ↔ sbyte`, `Protocol → ushort`, `int → Protocol`, `int → OffPacket`, `uint → RealPacket` | Packed-types requirement 7. `ValueConversions.Route` consults `PackedCasts` for an explicit cast. The outbound step assembles the number. The inbound step returns an optional, checking excess high bits, enum membership and refinements. Skipped bits do not participate. |
| `BaseTag<unknown>?` to `ExtraTag<unknown, 3>`, `BaseClassTag<unknown>?` to `DerivedClassTag<unknown>`, `LoopTag<unknown>?` to `LoopTag<15>` | No such conversion. Optional-types requirement 5.8 makes `??=` a statement. `BodyLowering.Writes` follows the absent branch, converts the incoming value into storage and finishes with unit. Reading the optional back as the incoming type would require an unjustified narrowing even on the present path. |
| `Both` to `ISized<Above1>`, `UpdatingMeter` to `IUpdatingMeter<Above1>` | Runtime-dependent-values requirement 11. The fixed implementations close the contract at 1 and 2. Only 2 satisfies the requested refinement. `RuntimeValues.FixedContract` keeps that closing and `FixedArgument` carries its projected literal. The existing upcast route applies. |
| `TupleSlot` to `ITupleSlot<unknown>`, `ResultSlot` to `IResultSlot<unknown>` | The same unique closing query supplies 3 and 7 respectively. The route remains an upcast inside the tuple or callable. |
| `GridClassGet<unknown>` to `GridGet<15>` | `RuntimeValues.ForwardedContracts` sees forwarded slots across both classes and structs. They share storage and report the slot on the receiver. The existing upcast applies. |

`PackedStorage.Compares` answers the built-in packed equality question. The existing anonymous comparison answer is unchanged. Packed-types requirement 8 compares component values. The generated equality method reads the same leaves as hashing and uses numeric equality for floating point. Bit copying uses the same pieces for reads and writes, including unaligned components. The generated wrapper constructor and enum position are assembly-visible so packed accessors can reconstruct immutable values and distinguish equal-number variants.

## Closing and member ownership

* `RuntimeValues` supplies slot domains, fixed and forwarded contracts, nested witnesses, operator carriers and test evidence. `ProgramFacts` supplies the per-program lookup. `ExtensionReceivers` locates a dependent argument on the receiver. The slot reader already knows how to read that argument.
* `ValueClosings` canonicalizes storage. A union can coalesce equal layouts. Its carrier preserves a callable's entry separately from the storage type. `ValueConversions.Probes` asks for callable entry identity. `FlowContent` supplies array stamp operands, default captures and the original test target. `BodyLowering` consumes those answers in the existing allocation, construction, pattern and conversion paths. Runtime-dependent-values requirements 9.5 and 9.7 require `as` and mixed unknown and literal tests to check the retained slots.
* Requirement 10 gives each closing its own static values. The existing lazy store uses the closing arguments as keys. The declaration queue reaches the initializer body, and the store constructor executes that checked body against its own fields. This avoids recursively requesting the same lazy value while it is being initialized.
* Method-overloading requirements 3.11 and 3.12 leave selection with Mist. `Representation` distinguishes colliding C# signatures at name allocation. A reference, a method group and a forwarder all use the chosen member's signature.
* The only wait-related adjustment adapts a retyped delegate whose destination has a different calling convention. A pure function widened in a tuple or union needs the existing callback bridge. Constructor waits and other place work stay outside this change.
