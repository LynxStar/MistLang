# Struct lease locals before the ownership-v3 port

The first implementation is `aa16b2f07` and the destination being inspected is
`4a4d0f67c`. Source and test excerpts in sections 1–3 are read only. Section 4
records the compiler runs. P4 needs the declaration spelling, P7 needs to know
whether a body holds a ref local, and R11 identifies the inference dependencies.
See [inventory B](inventory-B.md#proposed-packets) and
[inventory C](inventory-C.md#proposed-packets).

## 1. What it decides

All excerpts in this section are from
`Source/Mist/ProgramAnalysis/Flow/StructLeases.cs` at `aa16b2f07`.
The result enum at lines 14–19 is `Copy, Location, ReadonlyLocation`.
The nullable overloads can also answer `null`, which leaves the declaration
to the usual local emitter.

**`Of(LocalVariable local, LocalOwnership ownership)`** asks how an inferred
struct local holds its initializer. The inputs are the local's bound type and
candidate flags, and the body's ownership answers. It has no answer for a
non-struct, a noncandidate, or tier `Owned` or `None`. It picks a writable
location for a borrowed value with the by-location convention, and a readonly
location when that same convention and `ReadsLive` both hold for a readonly-ref
tier. Every remaining candidate lease is a copy. Lines 36–50:

```csharp
public static StructLease? Of(LocalVariable local, LocalOwnership ownership)
{
    if(!ThisTiers.IsValue(Requirement.Unrefined(local.Type)) || !LocalOwnership.IsCandidate(local))
    {
        return null;
    }

    return ownership.Of(local) switch
    {
        ThisTier.Owned or ThisTier.None => null,
        ThisTier.Borrowed when LendingConvention.Located(local.Type) => StructLease.Location,
        ThisTier.ReadonlyRef when LendingConvention.Located(local.Type) && ownership.ReadsLive(local) => StructLease.ReadonlyLocation,
        _ => StructLease.Copy,
    };
}
```

**`Of(LocalDeclarationStatement declaration, LocalOwnership ownership)`** asks
how to hold the value declared by this statement. It takes the declaration and
the body's answers. An explicit by-location borrow gets `Location` directly,
even if the initializer will be refused elsewhere. Otherwise it returns the
variable overload's answer. Lines 52–60:

```csharp
public static StructLease? Of(LocalDeclarationStatement declaration, LocalOwnership ownership)
{
    if(!IsDeclaredLease(declaration.Local))
    {
        return Of(declaration.Local, ownership);
    }

    return StructLease.Location;
}
```

**`Locates(LocalDeclarationStatement declaration, LocalOwnership ownership)`**
asks whether this statement needs a C# ref local. It takes the same two inputs
and returns true for either location, false for copy or no answer. Lines 62–65:

```csharp
public static bool Locates(LocalDeclarationStatement declaration, LocalOwnership ownership)
{
    return Of(declaration, ownership) is StructLease.Location or StructLease.ReadonlyLocation;
}
```

**`IsDeclaredLease(LocalVariable local)`** asks whether this local explicitly
declares the writable location form. It takes the local's flags and type.
The flag match excludes parameters, inferred names and explicit refs, and the
type must be a value holder with a location convention or an Owned_Value.
The value-holder predicate includes tuples. An explicit `frozen` or
`readonly ref` declaration fails the flag match. Lines 67–71:

```csharp
public static bool IsDeclaredLease(LocalVariable local)
{
    return local is { InfersOwnership: false, Ownership: OwnershipKind.Borrowed, IsRef: false, Parameter: null } && ThisTiers.IsValueHolder(local.Type)
        && (LendingConvention.Located(local.Type) || OwnedTypes.IsOwnedValue(local.Type, OwnedSlots.Clones));
}
```

**`DeclaredCapped(LocalDeclarationStatement declaration, LocalOwnership ownership)`**
asks whether the backend cannot use the declared borrow's location.
It takes the declaration and the body's capture answer. No initializer yields
true. Otherwise it gives `Capped` the initializer as the single value. Lines 73–76:

```csharp
public static bool DeclaredCapped(LocalDeclarationStatement declaration, LocalOwnership ownership)
{
    return declaration.Initializer is not { } initializer || Capped(declaration.Local, [initializer], declaration, ownership.IsCaptured(declaration.Local));
}
```

**`Holds(Block body)`** asks whether a walked body contains a declaration that
the helper spells by location. It takes a block, filters declarations to
structs with inferable or explicitly located locals, and returns true when
any retained declaration locates under `LocalOwnership.For(body)`. It returns
false when there are no such declarations or they all copy or yield no answer.
The filter is `IsValue`, so the tuple support of `IsDeclaredLease` cannot by
itself make this query succeed. Written `readonly ref` locals use the
emitter fallback and are outside this query. Lines 78–83:

```csharp
public static bool Holds(Block body)
{
    var declarations = BodyWalker.DescendantsAndSelf(body).OfType<LocalDeclarationStatement>().Where(declaration => ThisTiers.IsValue(Requirement.Unrefined(declaration.Local.Type))
        && (LocalOwnership.IsCandidate(declaration.Local) || IsDeclaredLease(declaration.Local))).ToList();
    return declarations.Count != 0 && LocalOwnership.For(body) is var ownership && declarations.Exists(declaration => Locates(declaration, ownership));
}
```

**`Capped(LocalVariable local, IReadOnlyList<Expression> values, Statement? home, bool captured)`**
asks whether this local's source can be held in a C# ref local under the old
backend's restrictions. It needs the declaration syntax, list of possible
values, declaring statement and capture flag. It returns true for capture,
anything other than one initializer identical to the declaration's initializer,
or syntax nested under a lambda, async block or async-hint block. For the
remaining case it strips one pending clone and the ordinary expression
wrappers. It returns false only for a local reference or field expression
which passes the storage, struct-receiver and readonly-storage checks. The
struct-receiver check walks back through field accesses and excludes chains
rooted at struct `this` or an implicit field of a struct. Lines 85–95,
106–110 and 116–121:

```csharp
if(captured || home is not LocalDeclarationStatement { Initializer: { } initializer } || values.Count != 1 || !ReferenceEquals(values[0], initializer)
    || Enclosed(local.DeclarationNode))
{
    return true;
}

var lender = OwnershipAnalyzer.Unwrapped(initializer is CloneExpression { IsPending: true } clone ? clone.Source : initializer);
return lender is not (LocalReferenceExpression or FieldReferenceExpression or MemberAccessExpression { Member: FieldResult })
    || StorageLocations.NotALocation(lender) is not null || InValue(lender) || ReadonlyStorage.Of(lender, member: null) is not null;
```

```csharp
return current switch
{
    ThisExpression self => ThisTiers.IsValue(Requirement.Unrefined(self.Type)),
    FieldReferenceExpression { Field.DeclaringType: { } declaring } => ThisTiers.IsValue(declaring),
    _ => false,
};
```

```csharp
for(var current = node?.Parent; current is not null; current = current.Parent)
{
    if(current is LambdaExpressionNode or AsyncBlockExpressionUnaryNode or AsyncHintBlockExpressionUnaryNode)
    {
        return true;
    }
```

## 2. What it reads

Paths in this section are relative to `Source/Mist/`. An answer being
published means it can be queried on the destination. See the intended
emitter boundary in [the design, lines 722–745](../design.md#reports-and-what-the-emitter-reads).

| Old input at `aa16b2f07` | Published answer at `4a4d0f67c` |
| --- | --- |
| `LocalOwnership.Of(local)` and the per-body `LocalOwnership.For(body)` lookup. `ProgramAnalysis/LocalOwnership.cs:157–164,189–194` returns `FlowGraphs.Shared.OwnershipOf(root, static value => new LocalOwnership(value))` and reads `inferred.TryGetValue(local, out var found)`. | `ProgramAnalysis/Ownership/OwnershipResults.cs:46–54,67–72,89–97` indexes the checked tiers and clone decisions once. Its `Locals = new LocalTiers(TierOf, Takes, derivation)` gives the declaration-aware query. `LocalTiers.cs:25–34` uses `BodyTiers.Written(local) ?? inferred(local)` subject to `OwnedTypes.IsOwnedValue` and calls a nonowner tier a loan. The public answer covers the resulting tier. Candidate selection remains a question about declaration flags and type. |
| `LocalOwnership.ReadsLive(local)`. `ProgramAnalysis/LocalOwnership.StructLeases.cs:19–22,62–70` returns `live.Contains(local)` and records `live.Add(local)` only for location-lent, uncapped values. `ProgramAnalysis/LocalOwnership.cs:127–130` invokes it under `uses.Mutation(local) is { } mutation && ThisTiers.IsValue(local.Type) && inferred[local] == ThisTier.ReadonlyRef && !owners.Contains(local)`. | No published answer for the old mutation-triggered flag. `Locals.Of` publishes the tier, and the design says a readonly-ref struct name is a view of its place throughout. The destination's annotation is `new OwnershipAnnotation(tiers.Inferred, ...)`, with the second entry a clone decision per clone node (`ProgramAnalysis/Ownership/BodyCheck.cs:102–104`). |
| `LocalOwnership.IsCaptured(local)`, plus the possible values and declaring statement passed to `Capped`. `ProgramAnalysis/LocalOwnership.cs:389–392` returns `captured.Contains(local)`. `ProgramAnalysis/LocalOwnership.StructLeases.cs:57–59,62–65` passes `values, home, IsCaptured(local)` and uses `demands!.ValuesOf(local)` for the readonly case. | No published equivalent to the capture bit, incoming-value list or backend cap. The signature field `Needs` covers enclosing uses by nested bodies (`ProgramAnalysis/Ownership/MemberSignature.cs:9–18`, “what its body uses of each enclosing binding and of `this`”). It supplies neither an addressability verdict nor a replacement for the old combined cap. |
| The pending initializer wrapper. `ProgramAnalysis/Flow/StructLeases.cs:93` peels it by `IsPending: true`, independent of the final clone decision. `ProgramModel/Model/Expressions/CloneExpression.cs:18–24` defines `IsPending => PendingInto is not null || PendingFrom is not null || PendingSelf`. The upstream inference also looks at `PendingInto` before promoting a copied lease to an owned construction (`ProgramAnalysis/LocalOwnership.StructLeases.cs:39–47`). | `OwnershipResults.RunsClone(clone)` answers whether an existing clone node runs, with `clones.TryGetValue(clone, out var runs) ? runs : null` (lines 94–97). It replaces a decision such as `LocalOwnership.IsElided` with the opposite polarity (`ProgramAnalysis/LocalOwnership.cs:260–263`, `!locals.Applies(clone)`). It does not identify a pending wrapper or publish its destination, lender or self bit. The tip's model has `Source`, `CopiesOwnedFields`, `IsLifted` and `Type` (`ProgramModel/Model/Expressions/CloneExpression.cs:11–20`). |
| `ThisTiers.IsValue` and `IsValueHolder` are type-shape tests. `ProgramAnalysis/ThisTiers.cs:91–94,675–678` says `IsValue(Requirement.Unrefined(type)) || OwnedTypes.Unwrapped(type) is ITupleType` and `type is StructType or ConstructedType { Definition: StructType }`. These are the direct `ThisTiers` calls. The adjacent receiver convention in `ProgramAnalysis/StructReceivers.cs:20–41` asks `tiers.Required(declaration) == ThisTier.Borrowed`. | Type shape is still read from the type. `ProgramAnalysis/OwnedTypes.cs:27–35` has `IsValue` and `IsValueHolder`. When a downstream caller needs a *member level*, it reads `OwnershipResults.Signatures.Of(member).Level`. `ProgramAnalysis/Ownership/Signatures.cs:18–21` reads the source declaration's signature, and `MemberSignature.cs:18` names its `ThisTier Level`. |
| Old tier inference can return an owner after a synthesized clone. `ProgramAnalysis/LocalOwnership.StructLeases.cs:34–49` returns `Uncapped(local, values, home) ? chosen : copy == ThisTier.Borrowed ? ThisTier.Frozen : copy` for located types. Elsewhere in that method `demands!.Required(local) > copy || lenderChanges` can lead to `constructed.Add(local)` and `return ThisTier.Owned;` when the pending-clone checks succeed. | Use the *new* tier from `Locals.Of` and the clone verdict from `RunsClone` where a clone node exists. There is no published “promote a var lease to an owned clone” result. Requirement 6.5 says “A local declared with `var` is never made owned by a clone” (lines 372–383). |

The other inputs are mechanical. In `ProgramModel/Construction/Binding/LendingConvention.cs:39–45,76–84`,
`Located` checks `ThisTiers.IsValue(unrefined) && Substructural(ResultTransfers.Discipline(unrefined))`
or the type parameter's linear/affine constraint. The storage and readonly guards
ask about the source expression and its field path. The old
`ProgramAnalysis/StorageLocations.cs:18–38` accepts nodes such as
`LocalReferenceExpression or FieldReferenceExpression` and returns
`"a computed value"` for the fallback. `ProgramAnalysis/ReadonlyStorage.cs:88–107`
checks `PositionDecision.ReadonlyReference(current)` and
`Field.Modifiers.IsReadonly: true`. Neither guard is a published ownership verdict.

## 3. Who asks it

Production callers below are the direct matches of
`git grep -n 'StructLeases' aa16b2f07 -- Source Test`, plus the named emitter
and assignment consumers. All paths and lines in this section are at
`aa16b2f07`.

| Caller | Question and resulting action |
| --- | --- |
| `Source/Mist/Backends/CSharpTranspiler/Emitter/BodyEmitter.LentLocations.cs:112–119` | `LeaseLocation` asks `StructLeases.Of(declaration, LifetimeLowering.Active.Ownership ?? LocalOwnership.Empty)`. It returns `"ref "` for `Location`, `"ref readonly "` for `ReadonlyLocation` and `null` otherwise. The caller in `Emitter/BodyEmitter.cs:650–673` uses `lease ?? RefKeywords.For(local.IsRef, local.IsReadonly)` for the type prefix and `local.IsRef || lease is not null ? " = ref " : " = "` for the initializer marker. A written `readonly ref` therefore aliases via the ordinary ref path even when the helper returns null. |
| `Source/Mist/Backends/CSharpTranspiler/Lowering/TaskReleases.cs:23–32` | `CanAwait` asks whether `StructLeases.Holds(body)` and vetoes async promotion via `&& !(declaration.Body is { } body && StructLeases.Holds(body))`. `Lowering/AsyncPromotion.cs:119` filters candidates with `!method.Modifiers.IsAsync && TaskReleases.CanAwait(method)`. `Emitter/BodyEmitter.cs:89` sets `blockingAwaits |= !method.Modifiers.IsAsync && !TaskReleases.CanAwait(method);`. |
| `Source/Mist/ProgramAnalysis/LocalOwnership.StructLeases.cs:31–37,57–70` | `Uncapped` asks `!StructLeases.Capped(local, values, home, IsCaptured(local))`. The answer preserves the chosen tier or keeps the copy's cap for a located type. `ReadLive` also uses it to admit the live alias and add the flag consumed by `Of`. |
| `Source/Mist/ProgramAnalysis/LentLocationDecision.cs:134–144` | `Assigned` asks `StructLeases.IsDeclaredLease(local)` and returns `"assigning the lease would overwrite its lender's value"`. `Rules/SlotBorrowAnalyzer.cs:307–312` turns the reason into `LentLocationUnsupported` on the assignment target. |
| `Source/Mist/ProgramAnalysis/Rules/SlotBorrowAnalyzer.cs:96–108` | Asks `StructLeases.Locates(declaration, ownership)` for declarations in an explicitly async method or local function, excluding nested local-function nodes for that body. Reports `LentLocationInAsync` with `"an async member cannot hold a lease local by location"`. |
| `Source/Mist/ProgramAnalysis/Rules/SlotBorrowAnalyzer.cs:111–121` | Selects declarations with `StructLeases.IsDeclaredLease(declaration.Local)`, then tests `StructLeases.DeclaredCapped(declaration, LocalOwnership.For(context.RootOf(declaration) ?? declaration))`. On true it reports `LentLocationUnsupported` with `"the backend cannot hold the lender's location in this lease"`. For uncapped declarations the subsequent `ReceiverSites.Copied(...)` branch can still reject a copied lender. |

Internal callers are visible in the excerpts in section 1. The declaration
overload calls `IsDeclaredLease` and can fall through to the variable overload.
`Locates` calls the declaration overload. `Holds` calls `IsDeclaredLease` during
filtering and `Locates` for the final decision. `DeclaredCapped` calls `Capped`
when it has an initializer.

The direct test callers below were read only. The emitter test in
`Test/Mist.Tests/Backend/LentLocationBodyEmissionTests.cs:43–59` is indirect:
it expects `$"{keyword}Ticket s = ref this.T;"` for inferred borrow, declared
borrow and the inferred readonly case after mutation.

| Direct test callers under `Test/Mist.Tests/ProgramAnalysis/` | Read-only assertion |
| --- | --- |
| `DeclaredStructLeaseTests.cs:40–62,65–79` | Uses `Assert.Equal(expected is not null, StructLeases.IsDeclaredLease(s))` and the declared overload's `?.ToString()` to check linear struct, Owned_Value struct and tuple locations, with frozen and copyable cases yielding null in the test. `Assert.False(StructLeases.IsDeclaredLease(s))` covers an inferred local, borrowed ref local and borrowed parameter. |
| `InferredTierTests.cs:269–281` | Asserts `StructLease.Copy` for the inferred readonly view after mutating a noncopyable struct lender by method call, with `MIST0569` before emission. |
| `StructLeaseFlowTests.cs:63–66,79–81,93,105,133–135,147,162,191–192` | The variable overload checks `Location`, `ReadonlyLocation`, `Copy` and `Assert.Null(StructLeases.Of(s, locals))` for clone-as-owner cases. The declaration overload checks `Assert.Equal(StructLease.Location, StructLeases.Of(declaration, LocalOwnership.For(member.Body!)))` for the declared borrow, including the missing-initializer case. The test at lines 185–192 pairs the location answer with a refusal in an inferred assignment case. |
| `StructLeaseTests.cs:16–49` | Calls `StructLeases.Capped(local, [initializer], Declare(local, initializer), captured: false)` across lender shapes. It also asserts true with `captured: true`, with a missing or null declaration home, and with two input values. |

## 4. What a lease sees when the lender changes

### Rules for these probes

The criterion numbers and quotes below are from
[ownership-v3 requirements at the destination](../requirements.md).

| Criterion | Contract used here |
| --- | --- |
| 3.2, lines 237–239 | “ON an Ordinary_Type, `readonly ref` SHALL remain a readonly alias of a Storage_Location” and “It grants no ownership Tier.” For an Owned_Value the view comes from 21.4: “a `readonly ref` parameter or name” makes a “Live View.” |
| 6.5–6.6, lines 372–386 | “A local declared with `var` is never made owned by a clone.” A copy into an owned place is a construction: “From its owner the copy is a move of the source … From a Lease it is a clone.” |
| 7.1, lines 402–408 | For an Object_Borrow of a struct, “it passes a copy, which is a clone.” For a linear or affine struct, “it is lent as its Storage_Location and is never copied.” |
| 8.3, 8.7–8.8, lines 467–470, 494–501 | Swap “exchanges the contents of two writable Storage_Locations of the same type.” For an Owned_Value, an exchange “is both a write and a move” and requires an “Owning_Slot in the Live state.” For an Ordinary_Type the compiler applies no ownership rule to the exchange. |
| 9.1, 9.3–9.4, lines 547–576 | Moving an Owned_Value out of a field, tuple element or `borrowed ref` parameter outside an exchange is refused and names `:=` and `=:`. “Moving out of an owned local or an owned parameter SHALL keep the rules of ownership-v2 Requirement 6.” A readonly ref naming a Copyable_Value **field of an Owned_Value** is also a “Live View of that field” and “The value that holds the field cannot be moved, replaced or ended meanwhile.” |
| 13.1–13.3, lines 696–702 | Inference on Owned_Value locals follows “`owned`, `borrowed`, `frozen`, `readonly ref`, and stops there.” If none fits, report “at the first use that is invalid under `readonly ref`.” For an Ordinary_Type “no Tier SHALL be inferred for it.” |
| 21.2–21.4, lines 1082–1143 | “**Write** changes a Copyable_Value in place.” The `LentReadonly` row allows Write and bars Move and Replace. `LentFrozen` bars Write and `LentRef` bars every action through the lender. The holder table permits Write through `borrowed` and bars it through `readonly ref` or `frozen`. A store of an Owned_Value into an owning slot is Replace. |
| 21.8–21.10, lines 1225–1273 | The grant lasts “until the end of that name's scope, whether or not the name is used again.” A Lease has one source, and a local inferred from a Lease is “a Lease of the same value.” The state of each value through which the field is reached also applies to the field use. |

The executable probes use .NET SDK 10.0.113. The first compiler was built with
`dotnet build Source/Mist.CLI` in a detached scratch worktree at `aa16b2f07`
and invoked as `dotnet Source/Mist.CLI/bin/Debug/net10.0/osx-arm64/mist.dll run ../<probe> --quiet`
with an explicit `--output` directory for the field-write and ordinary-alias runs.
The programs below share the header `using Standard;` and
`namespace LeaseProbe;`. The C# excerpts omit surrounding generated code.

The destination's normal compiler still runs the old analysis suite.
`Source/Mist/ProgramAnalysis/ProgramAnalysisRunner.cs:43–47` registers
`new OwnershipAnalyzer(), new TierAnalyzer()`. To measure the newer checker,
a scratch harness used the untouched `4a4d0f67c` compiler's parser and binder,
then ran `OwnershipCheckAnalyzer` on the probe bodies with the full program
available for signatures. The harness asked `OwnershipResults.Locals.Of` for the
tier and stopped at analysis. `OwnershipCheckAnalyzer.cs:17–26` gets
`OwnershipResults.Of(context)` and forwards each finding with
`context.Report(finding.Descriptor, finding.At, finding.About, finding.Args)`.
Those runs establish the new check's verdict on the bound input.

The new checker processes an owned local's declaration in
`UsesTable.Declarations.cs:84–102,133–147`: the branch for a borrowed struct
that holds its own copy calls `Copying(...)` at declaration time, and the
other lease branch calls `Takes.By(value, grant, from, view, local)`.
In `UsesTable.Stores.cs:170–174`, a Copyable_Value target reached as
`StandsAs.Copy` makes `UseAction.Write`, and a place holding an Owned_Value
makes `UseAction.Replace`. `OwnershipTable.cs:15–17` includes
`[PlaceState.LentReadonly] = [UseAction.Read, UseAction.Write, UseAction.LiveView, UseAction.Freeze]`.
`OwnershipWalk.cs:38–45` checks grants on the place and its ancestors or
descendants and returns `new Refusal(use, Lent: grants[0])` when blocked.
`OwnershipReports.cs:61–65` maps that refusal to `LeaseViolation` (MIST0229
in the runs). These are paths under `Source/Mist/ProgramAnalysis/Ownership/`
at `4a4d0f67c`.

### A. Copy from an owned local

```mist
public owned class Marker { public int Tag; }

public owned struct Counter
{
    public int N;
    public Marker Mark;
    public Counter(int n) { N = n; Mark = new Marker(); }
    public void Set(int n) with borrowed { N = n; }
}

public class Program
{
    public static void Main(string[] args)
    {
        owned Counter lender = new Counter(1);
        var lease = lender;
        lender.N = 2;
        Console.WriteLine(lease.N);
    }
}
```

`Mark` makes the example an Owned_Value, so `StructLeases.Of` can select a
spelling. The ordinary `aa16b2f07` CLI run refused this input at the write
with MIST0229 (“Cannot mutate 'lender' while a readonly ref lease of it is
outstanding”) and MIST0569 (“its type is a struct, which is lent as a copy,
and its lender changes here while it is still used”). It emitted no C#.
An emitter-only run used that same commit's parser, binder, `LocalOwnership`
and C# emitter with the Stage 5 diagnostic gate bypassed in a scratch harness.
The run queried the helper and reported `lease tier=ReadonlyRef; spelling=Copy`.
The C# from that run is shown below.

```csharp
LeaseProbe.Counter lender = new LeaseProbe.Counter(1);
LeaseProbe.Counter lease = lender;
lender.N = 2;
System.Console.WriteLine(lease.N.ToString(System.Globalization.CultureInfo.InvariantCulture));
```

Running the bypass build's `LeaseProbe.dll` printed `1`, the old value of
`N`. The generated initializer is a raw struct copy. The new check accepts
the program and infers `Borrowed`. In
`UsesTable.Declarations.cs:41–45,133–136`, the copy branch requires
`view.HolderOf(place) == Holder.Borrowed && RunsInPlace(name.Type)` and
excludes the linear and affine disciplines. It uses `Copying(...)`.
Requirements 7.1, 13 and 21.4 therefore account for a cloned borrow with
an independent `N` in this program. Requirements 8 and 9 impose no exchange
or move restriction on this write. The clone's predicted output of `1` is
read only. Its numerical agreement with the bypass build does not establish
that the raw copy meets the clone contract for `Mark`.

As a paired probe, replacing `var lease = lender;` with
`readonly ref Counter lease = lender;` in the same input ran through the
normal `aa16b2f07` CLI and printed `2`. The declaration above became
`ref readonly LeaseProbe.Counter lease = ref lender;` and the last two
lines were identical. The helper's candidate guard and the ref fallback
from sections 1 and 3 account for that path. The new checker accepted the
written lease with tier `ReadonlyRef`. The permitted in-place change is
visible through the live view under Requirement 21.2. Requirement 3.2's
ordinary alias rule is separate, and Requirement 13 never chooses the
tier of the written lease.

### B. Readonly location of a field

```mist
public affine struct Counter
{
    public int N;
    public Counter(int n) { N = n; }
    public void Drop() {}
}

public affine class Box
{
    public Counter Field;
    public Box() { Field = new Counter(1); }
    public void Run() with borrowed
    {
        var lease = this.Field;
        this.Field.N = 2;
        Program.Peek(lease);
    }
    public void Drop() {}
}

public class Program
{
    public static void Peek(readonly ref Counter value) { Console.WriteLine(value.N); }
    public static void Main(string[] args)
    {
        owned Box box = new Box();
        box.Run();
    }
}
```

The normal `aa16b2f07` CLI emitted this body and printed `2`.

```csharp
ref readonly LeaseProbe.Counter lease = ref this.Field;
this.Field.N = 2;
LeaseProbe.Program.Peek(in lease);
```

The destination checker accepted the program with `ReadonlyRef` inferred
for `lease`. Requirement 13 allows that inference, and Requirements 21.2,
21.4 and 21.10 permit an in-place write to the copyable field `N` and
preserve the view of `Field`. Requirement 3.2 does not supply this tier,
since `Counter` is affine. The program leaves `Field` in place, so the
exchange and move restrictions of Requirements 8 and 9 do not refuse it.

A second run replaced the write with `this.Field.Set(2);` and added
`public void Set(int n) with borrowed { N = n; }` to `Counter`. The normal
`aa16b2f07` CLI emitted `this.Field.Set(2);` between the same declaration
and call and printed `2`. The new check inferred `ReadonlyRef` and refused
the call with MIST0229 (“Cannot borrow 'this.Field' while a readonly ref lease
of it is outstanding”) and MIST0569 (“No ownership tier fits local 'lease'”).
The field-call row of Requirement 21.4 says “Write otherwise” for a
synchronous in-place call that can change the struct field. The tip currently
uses `RunOn(!CannotChange(member, signature), pending)` only inside
`if(stands.As == StandsAs.Copy)`. On the Owned_Value field in this probe,
the branch uses `OwnershipTable.Receiver(level)`, where `ThisTier.Borrowed
=> UseAction.Borrow`. See `UsesTable.Calling.cs:160–199` and
`OwnershipTable.cs:103–111` at the destination. The old output demonstrates
the alias behavior even though the new check refuses this call shape.

### C. Writable location of a parameter

```mist
public affine struct Counter
{
    public int N;
    public Counter(int n) { N = n; }
    public void Drop() {}
}

public class Program
{
    public static void Probe(owned Counter lender)
    {
        borrowed Counter lease = lender;
        lease.N = 2;
        Console.WriteLine(lease.N);
    }
    public static void Main(string[] args)
    {
        Probe(new Counter(1));
    }
}
```

The normal `aa16b2f07` CLI emitted this body and printed `2`. The write goes
through the lease and lands in the parameter storage it names.

```csharp
ref LeaseProbe.Counter lease = ref lender;
lease.N = 2;
System.Console.WriteLine(lease.N.ToString(System.Globalization.CultureInfo.InvariantCulture));
```

The destination checker accepted it with tier `Borrowed`. Requirement 7.1
lends the affine struct in place and the holder table in 21.3 allows the
write. Requirement 13 does not infer a tier for this written borrow, 3.2
concerns a different kind of alias, and neither 8 nor 9 prohibits a write
to the copyable field through the borrow. Moving the write to
`lender.N = 2;` instead of writing through the holder is a different action.
That variant was refused by the normal `aa16b2f07` CLI and by the destination
check with MIST0229 for the outstanding `borrowed` lease. Neither run
emitted C# for that variant.

### D. Ordinary readonly alias control

```mist
public struct Counter
{
    public int N;
    public Counter(int n) { N = n; }
}

public class Program
{
    public static void Main(string[] args)
    {
        Counter lender = new Counter(1);
        readonly ref Counter lease = lender;
        lender.N = 2;
        Console.WriteLine(lease.N);
    }
}
```

The normal `aa16b2f07` CLI printed `2` with the following C#. The
destination check accepted it and published no tier. Requirement 3.2 gives
it alias semantics even outside the Owned_Value rules. Requirements 8, 9 and
13 supply no ownership restriction on the in-place write.

```csharp
LeaseProbe.Counter lender = new LeaseProbe.Counter(1);
ref readonly LeaseProbe.Counter lease = ref lender;
lender.N = 2;
System.Console.WriteLine(lease.N.ToString(System.Globalization.CultureInfo.InvariantCulture));
```

### Move and exchange controls on the Owned_Value

Use the written readonly version of A and replace the write with either
`owned Counter other = lender;` or
`owned Counter other = new Counter(2); lender :=: other;`, keeping the
final read. Both normal `aa16b2f07` CLI runs and both destination checker
runs refused these inputs. The old compiler reported MIST0229 on the move
and MIST0227 at the subsequent access, and MIST0229 on the swap. The new
check reported MIST0229 on each disallowed operation. The old compiler
emitted no C# in these two normal runs.

Requirement 9.3 permits a move out of an owned local under the ordinary
move rules, and 21.2 refuses Move with the view outstanding. This is
distinct from the field-out refusal in 9.1. For swap, 8.7 requires Live,
and 21.2 forbids replacing the lent value. A whole-value assignment or
`=:` has the same restriction while this lease lives. That last statement
is read only. At the tip, `UsesTable.Stores.cs:219–263` makes
`UseAction.Exchange` for both swap and `=:` on owned places, and the assignment
row uses `UseAction.Replace` as quoted above.

## 5. Options for the port

These are emission choices. A destination checker refusal keeps the program
from emission under any of them. The proposed ports were read only. The
one altered C# build below tests the specific readonly rewrite of C.

| Option | Effect on the probes | Cost and dependency |
| --- | --- | --- |
| Port as it is | Keeps the old writable alias for C, the old readonly alias for B when the old live flag is set, and the ordinary ref path for the written version of A and D. For A the old pipeline refused the write and the unguarded old spelling takes a raw snapshot. Even fed the new `Borrowed` tier, the old nondisciplined branch yields `Copy`. The old spelling alone supplies no cloning guarantee for `Mark`. | Plain struct assignment for `Copy`, a managed reference for either location, and the existing restrictions on ref locals and async promotion. Preserving the selector exactly requires the unpublished live flag and the old cap inputs documented in section 2. |
| Port with tier-based spelling for live views and struct borrows | Spell every addressable `ReadonlyRef` view as `ref readonly` for the whole scope, including B and the written version of A. Keep writable `ref` for in-place linear or affine borrows such as C. Use a real clone for a borrowed nondisciplined struct such as the tier now inferred for A. A frozen lease remains governed by the frozen grant. D keeps its written ordinary alias. Where C# cannot represent a live view, the design calls for a backend limit diagnostic. | A readonly alias has no struct copy at the declaration and can constrain async lowering. A borrowed clone adds construction or a clone call and the copy's lifetime handling. The declaration tier and the type determine the convention, and backend addressability still needs its own check. The rule takes no old mutation flag. |
| Always spell a struct Lease local `ref readonly` | Keeps the addressable reads of B, the written version of A and the ordinary alias in D. For A it would read the changed `N` through the lender, whereas the published `Borrowed` tier calls for an independent copy. For C, changing only the emitted declaration from `ref` to `ref readonly` in a copy of the `aa16b2f07` C# and running `dotnet build` failed at `lease.N = 2;` with CS0131. The rule also has to handle the same addressability limits for every lease. | No struct copy at declaration, a managed readonly reference per binding, and the broader restrictions on ref-local storage and async lowering. It would require a change in the semantics or lowering of writes through `borrowed` and of borrowed struct copies. |
