# Distinct closings get distinct copy names (L23, MIST-4574)

Exploration only. Base: `dd1abf332` (main at `4cccd11ff` plus the example programs). Source measured: `6cdb93e80`.

**Both programs now run, with a separate copy for each closing.** One routine, `DistinctNames.Of`, hands out the names. The emitted C# of `AllFeaturesV2` does not change by a line, and no existing test changed its expectation.

The defect was wider than L23. Five more shapes failed on the base for the same reason, two of them outside copy names, and they work now. One related clash is still open: a user type that already has a copy's exact name.

## The two programs

| Program | Before | After |
|---|---|---|
| `L23/a` | `error MIST0003: Argument 1: cannot convert from 'A.B_C' to 'A_B.C'` | `first holds a number:  False`, `second holds a number: False` |
| `L23/b` | `error MIST0003: Argument 1: cannot convert from 'L23b.Sign<Const_Char_0x002d>' to 'L23b.Sign<Const_Char_0x002b>'` | `plus:  sign`, `minus: sign`, `minus is Keep<Sign<'+'>>: False` |

The copies are `Keep__A_B_C` and `Keep__A_B_Cǀ2`, and `Keep__L23b_Sign___` and `Keep__L23b_Sign___ǀ2`.

## The shared routine

`Lowering/DistinctNames.cs`, 96 lines:

- `Of(readable, identity)` gives the readable name to the first identity that asks. A later identity that reads alike gets `ǀ2`, `ǀ3` and so on. Asking again gives the same answer. The table lasts for one emission (`CSharpEmitterV2.Transpile`).
- `Key(type)` is the identity: the full structure of the type.
- `Letters(text)` is the one place that turns punctuation into `_`.

`FullyQualifiedName` could not serve as the identity. It spells type arguments, tuple elements and function types by their **short** names, so `Box<X.C>` and `Box<Y.C>` are both `Box<C>`.

## More programs that failed for the same reason

These are in `probes/` beside this file. Each gives C# errors on the base and runs now.

| Program | Collision |
|---|---|
| `short`, `tuple`, `func` | `Keep` over `Box<X.C>` and `Box<Y.C>`; over `(X.C, string)` and `(Y.C, string)`; over the matching function types |
| `method` | the same collisions in the copies of a generic method |
| `nested` | a copied class with a nested class |
| `slots2` | one class answering `Slot<A_B.C, 1>` and `Slot<A.B_C, 1>` from a default: two members called `Say...Probe_Slot_A_B_C_Const_1` |
| `hidden` | struct `Y.Shape` deriving from struct `X.Shape`, each with a qualified member: two members called `__Say_Shape0` |

## Every routine that makes such a name

Paths are under `Source/Mist/Backends/CSharpTranspiler/`; lines are at `6cdb93e80`.

### Now on the shared routine

| Routine | Names | Collision shown by |
|---|---|---|
| `Lowering/UnionSpecialization.cs:477` `Name`, and `:429` `Marked` | type and method copies | a program |
| `Emitter/AbstractDispatch.cs:657` `Closed` | restated, default and dispatch members | a program |
| `Lowering/QualifiedCall.cs:686` `HiddenName` | qualified members | a program |
| `Emitter/AccessorHolder.cs:73` `Flat` | accessors and their holders | a unit test |
| `Lowering/RefinedConstituentNames.cs:17` `Of` | refinements | a unit test |
| `Lowering/ConstructorConstraintInterfaces.cs:69` `InterfaceName` | constructor constraint interfaces | a unit test |
| `Lowering/MonomorphSet.cs:65` `SpecializedName` | pack widths | a unit test |
| `Lowering/NestedUnionPlacement.cs:287` `InheritedName` | copies moved into another type | reading only |
| `Emitter/ConfinedDefaultRelays.cs:333` `RelayName` | relays to a default | reading only |
| `Emitter/OperatorMethods.cs:317` `TargetName` | conversions emitted as methods | reading only |
| `Emitter/CloneCopyEmitter.cs:127` `AccessorName` | accessors a clone uses | reading only |

`Emitter/UnsafeAccessors.cs` and `Emitter/HiddenSlotRelays.cs` make their names through `Flat`. Their lookup tables were keyed by `FullyQualifiedName` and now use `Key`.

**Deleted:** `UnionSpecialization.Identifier`, `RefinedConstituentNames.Identifier`, `AbstractDispatch.Mangled`, `ConstructorConstraintInterfaces.Suffix`, and the inline character replacement in `AccessorHolder` and `ConfinedDefaultRelays`.

### Left as they are

| Routine | Reason |
|---|---|
| `Lowering/UnionCarrierNames.cs:72` `CarrierName` and its helpers | Already compares all unions of the program and tells equal names apart. Its identity depends on emission state (slot routes and anchors), so asking at different times could give one union two names. |
| `Emitter/OverloadNames.cs:463` `Encoded` | The encoding is reversible, so distinct text stays distinct. `ConstructorConstraintInterfaces.Identifier` (`:197`) stays as a caller of it. |
| `Emitter/OverloadNames.cs:453` `Named`, `:212` `MarkerName` | Built from short type names, but the callers that need uniqueness add an ordinal over the overload set. |
| `Emitter/OperatorMethods.cs:332` `Escaped` | Also reversible. Replacing it with `Encoded` would rename conversions that collide with nothing. |
| `Lowering/DependentCarrierNames.cs:236` `Carrier`, `Lowering/SlotAnchors.cs:318` `Of` | Constants already map to distinct names: characters in hex, negatives with `Neg`. |
| `Emitter/PackedEmitter.cs:265` `PathName` | Field names, each with its length in front. |
| `Emitter/CloneCopyEmitter.cs:167` `Sanitized` | A storage name, not a type. `AccessorName` covers its use beside a type; its use alone inside a holder is unchanged. |
| `Emitter/IdentifierSpelling.cs:45` `Namespace` | A namespace, spelled by C#'s own project rule and visible to reflection. |
| `Lowering/NestedUnionPlacement.cs:294` `RelocatedName` | Each part has its length in front, and the copy name in it is already distinct. |
| `Lowering/SlotBases.cs:417` `Name`, `:338` | Declared name, parameter count and `ǀ` separators. |
| `Emitter/InheritedDefaultBridges.cs:217`, `Emitter/UnknownClosingRelays.cs:89` | The declared type's full name in hex. |
| `Lowering/ConstructionLowering.cs:232` `FieldName`, `Emitter/AsyncSlotReceiver.cs:54` | A declared type's full name through `Encoded`. |

## Size and checks

| | Added | Removed |
|---|---|---|
| Source | 139 | 45 |
| Tests | 149 | 0 |

- **Existing tests with changed expectations:** 0.
- **New tests:** 13 cases in `DistinctNamesTests`, all Tier 1. None compiles a program.
- **`samples/AllFeaturesV2/out`:** 0 of 78,591 emitted lines differ, across 248 files. The output matches the baseline.
- **`dotnet build Mist.slnx`:** 0 warnings.
- **`dotnet format Mist.slnx --verify-no-changes`:** clean.
- **Full suite at `6cdb93e80`:** 39,314 passed, 0 failed (38,002 + 331 + 935 + 46).

## What got worse

- **Names depend on order.** Which of two colliding closings keeps the short name depends on which is asked for first, so an unrelated edit can swap them.
- **Some names grow without need.** The table covers the whole program. Two names that read alike in different C# namespaces, or overloads that C# told apart by parameter types, now get an ordinal. A closing considered during planning but never emitted can also hold the short name. `AllFeaturesV2` has no such case.
- **There is one more key for a type.** `Key` sits beside `UnionTypeKey`, which merges types on purpose and so could not be reused.
- **More work per name.** Every request builds the key. Two alternating runs of `AllFeaturesV2` took 23.0 and 28.6 s of CPU before, 27.9 and 26.3 s after. That is too noisy to say whether there is a cost.

## Limits

- **Still open: a user type with a copy's name.** A class declared as `Keep__Standard_String` beside `Keep<string>` is a C# error before and after (`already contains a definition`). The table does not know the names a program declares.
- **Uniqueness holds only during an emission.** A unit test that calls a naming routine without `DistinctNames.Enter()` gets the plain readable name.
- **`Key` uses the full name for simple types.** Two types with one full name from different assemblies are one identity. It also ignores which .NET delegate a function type came from, as Mist's own type identity does.
- **Other uses of `FullyQualifiedName` as an identity were not audited.** One is `UnionSpecialization.Dispatch.cs` `NameOver`.
- Extension methods were not tried with colliding closings; my program for that did not parse as intended.
- Everything ran on macOS with SDK 10.0.113.
