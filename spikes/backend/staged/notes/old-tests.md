# Old emitter test audit

MIST-4633 measured at `3000cae492b3ee5ab3420206043809a70947bc4f`. A normal staged build loses or changes **24** of the 47 distinct emitted-program properties probed here. **2** properties share a declaration-only generic probe that stops before C# output. The largest gaps are CLR member shape, nested types, and metadata on declarations and signatures.

## Inventory

The [TSV](old-tests.tsv) covers 694 classes, 5,367 methods and 10,587 executed xUnit cases. It has one row per uniform class and one row per candidate method in a mixed class. Its class identifiers include the namespace. The method and case totals are additive. A mixed class contributes to each category it contains, so the class column is counted distinctly within each row.

| Category | Classes | Methods | Executed cases |
| --- | ---: | ---: | ---: |
| P. Emitted program property | 69 | 201 | 387 |
| B. Observable behavior | 76 | 314 | 551 |
| R. Language rule | 29 | 80 | 188 |
| S. Old emitter implementation | 622 | 4,772 | 9,461 |
| Unique total | 694 | 5,367 | 10,587 |

I used the trial switch deletion criteria and resolved test source references transitively through fixture members and helpers to `Emitter`, `Lowering` and their exclusive naming and analysis support. Joining the resulting class and method keys to the fresh standard-default TRX reproduced the five namespace totals exactly. I used the assertion inventory for every class and opened fixtures or helpers selectively when deciding what an assertion witnessed. FsCheck trials inside a single runner result count as one executed case. Classification is at the method boundary, so one theory row can exercise only part of a method’s listed contract. [Trial switch deletion inventory](https://github.com/LynxStar/MistLang/blob/eb3d940c550045f83e7ba7ca89c772b69e2d3624/spikes/backend/staged/notes/trial-switch.md#deletion-inventory).

A specific CLR or project contract takes P even when an assertion also constrains spelling. A concrete observable result, call route, release count or effect order takes B when the assertion pins it down. Model or analysis admission takes R. Generated helper names, wrappers, qualification choices, temporary shapes and target-specific lowering refusals take S when those alone are asserted. For example, the numbered suffix for a collision is a spelling choice. Whether C# still sees an indexer is a property. The CLR delegate arity ceiling is conditional on choosing Func/Action, so that guard is S. All classes were placed. Zero remained unclassified.

## Emitted program properties

24 not held, 2 not reached, 21 held. Each result describes the linked probe and the named facet. A representative pass is evidence for the linked inputs. Counts in this section are executed cases of the listed methods within each guarding class. A method can guard multiple properties, so these counts overlap across properties. The numbered stages refer to [STAGES.md](../STAGES.md). The suggested tier applies to a future proof of the relevant decision, using hand-built stage inputs. The separate/composed ABI case needs the project-to-emission seam.

### P02 Nested type identity and access — not held

Nested types retain their CLR declaring type and effective accessibility.

Old guards and cases — `Backend.NestedCarrierVisibilityTests` (2), `Backend.TypeModifierEmissionTests` (5), `Backend.UnknownViewAccessTests` (2).

These are namespace-level declarations. In standard, Priv and Prot are nested private and protected classes under Outer.

Proof scope — 5 layout, Tier 2. [Modifiers](old-tests/Modifiers/Program.mist), [Generics](old-tests/Generics/Program.mist).

```csharp
internal class Priv__3
internal class Prot__2
public class Pub__4
public class Item__2
```

### P04 Member accessibility — not held

Members retain their effective access, including the internal representation of protected struct members and restrictions imposed by their signature types.

Old guards and cases — `Backend.ExtensionCarrierEmissionTests` (11), `Backend.InPlaceUnionCopyAccessTests` (14), `Backend.MemberAccessibilityTests` (19), `Backend.PackedRepresentationTests` (1), `Backend.SpreadFieldStorageEmissionTests` (1), `Backend.StructFlattenerTests` (4), `Backend.StructProtectedMemberEmissionTests` (8), `Backend.StructProtectedMemberGrantTests` (7).

The protected struct field becomes internal, but its method stays protected and Roslyn rejects it with MIST0003. Ordinary class access survived.

Proof scope — 5 layout and signature access, Tier 2. [StructAccess](old-tests/StructAccess/Program.mist), [Modifiers](old-tests/Modifiers/Program.mist).

```csharp
internal int Number;
protected int Read()
private int Secret;
```

### P05 Readonly type metadata — not held

Readonly structs, including stack-only structs, advertise readonly type semantics to CLR consumers.

Old guards and cases — `Backend.IntrinsicCloneEmissionTests` (1), `Backend.NewtypeEmissionShapeTests` (3), `Backend.ReadonlyTypeEmissionTests` (1), `Backend.RefStructEmissionTests` (1).

Each staged header lacks the corresponding readonly modifier.

Proof scope — 5 layout, Tier 1. [Storage](old-tests/Storage/Program.mist), [StackOnly](old-tests/StackOnly/Program.mist), [Newtypes](old-tests/Newtypes/Program.mist).

```csharp
public struct FixedStruct
public ref struct FrozenCursor
public struct Meters
```

### P07 Readonly receiver metadata — not held

A struct method or getter that is readonly keeps that calling contract for C# consumers.

Old guards and cases — `Backend.ReadonlyEmissionDecisionTests` (6), `Backend.ReadonlyIndexerAccessorEmissionTests` (2), `Backend.ReadonlyInferenceEmissionTests` (6), `Backend.ReadonlyTypeEmissionTests` (1).

Writable.Read has an explicit readonly receiver in Mist.

Proof scope — 5 signature, Tier 1. [Storage](old-tests/Storage/Program.mist).

```csharp
public int Read()
```

### P09 Field versus property and accessor visibility — not held

A declared CLR-facing field stays a field and a property keeps its accessor shape and visibility.

Old guards and cases — `Backend.NewtypeEmissionShapeTests` (2), `Backend.PropertyBackingStorageEmissionTests` (14), `Backend.ReadonlyStructAbsorptionTests` (1), `Backend.RefFieldEmissionTests` (1).

Number loses its property shape in the defining assembly, and Size's private setter becomes a public method. Attributed Rating keeps its property shape.

Proof scope — 5 storage and signatures, Tier 2. [Storage](old-tests/Storage/Program.mist), [Setters](old-tests/Setters/Program.mist), [Attributes](old-tests/Attributes/Program.mist).

```csharp
public int Raw;
public int Number;
public void Set_Size__2(int arg0)
public int Rating { get; set; }
```

### P10 Init-only setter metadata — not held

An init-only or constructor-only property exposes the corresponding initialization contract.

Old guards and cases — `Backend.ReadonlySetterEmissionTests` (20), `Backend.ReadonlyStructAbsorptionTests` (8).

Limit has a written init accessor. The emitted public field and public setter method both permit post-construction changes.

Proof scope — 5 accessor layout, Tier 2. [Setters](old-tests/Setters/Program.mist).

```csharp
public int Limit;
public void Set_Limit__4(int arg0)
public int Rate;
```

### P11 Declaration attribute target — not held

A supported declaration attribute remains on the intended type, member or constructor, exactly once.

Old guards and cases — `Backend.AttributeEmissionTests` (4), `Backend.AttributeEmitterDecisionTests` (2), `Backend.ClosingWitnessConstructionTests` (3), `Backend.MemberAttributeEmissionTests` (6), `Backend.RefStructEmissionTests` (1).

Type, method, property, constructor, abstract slot, extension and operator controls carry their attributes. The written Range on Field is absent. The operator attribute is on the replacement method (P24).

Proof scope — 7 declaration tree, Tier 2. [Attributes](old-tests/Attributes/Program.mist), [NativeExtension](old-tests/NativeExtension/Program.mist), [ValueLayout](old-tests/ValueLayout/Program.mist), [AttributeTargets](old-tests/AttributeTargets/Program.mist).

```csharp
[global::System.SerializableAttribute()]
[global::System.ObsoleteAttribute("marker", DiagnosticId = "AUDIT001")]
public int Field;
[global::System.ObsoleteAttribute("slot")]
[global::System.ObsoleteAttribute("constructor")]
[global::System.ObsoleteAttribute("sum")]
[global::System.ObsoleteAttribute("marker")]
```

### P12 Parameter attribute target — not held

A parameter attribute is attached to the parameter in CLR metadata.

Old guards and cases — `Backend.AttributeEmissionTests` (1).

The source declares NotNull on name.

Proof scope — 7 signature tree, Tier 1. [Attributes](old-tests/Attributes/Program.mist).

```csharp
public int ReadLabel(string name)
```

### P15 Final CLR override — not held

A sealed fill prevents further overrides of the CLR slot.

Old guards and cases — `Backend.MethodEmitterOverrideTests` (4).

Known.InsertItem is declared sealed in Mist.

Proof scope — 7 declaration modifiers, Tier 1. [Override](old-tests/Override/Program.mist).

```csharp
protected override void InsertItem(int index, int item)
```

### P16 CLR slot nullability — not held

CLR-facing fills preserve the slot's nullable reference parameter annotations.

Old guards and cases — `Backend.MethodEmitterOverrideTests` (1), `Backend.NativeSlotNullabilityEmissionTests` (6), `Backend.NativeSlotParameterSpellingTests` (15).

IFormattable.ToString takes nullable format and provider. Standard widens both annotations.

Proof scope — 5 signature, Tier 2. [NativeSlot](old-tests/NativeSlot/Program.mist).

```csharp
public string ToString(string format, global::System.IFormatProvider provider)
```

### P17 Optional signature types — not held

Optional reference types carry nullable annotations and optional primitives have nullable value signatures.

Old guards and cases — `Backend.NullableEmissionTests` (7), `Backend.OptionalOverTypeParameterEmissionTests` (1), `Backend.OptionalSpellingTests` (1), `Semantics.UnionTypeResolutionTests` (1).

The optional int has nullable value storage. The optional string parameter and result are printed as nonnullable references.

Proof scope — 5 optional signature storage, Tier 1. [Nullability](old-tests/Nullability/Program.mist).

```csharp
#nullable enable annotations
public string Read(string fallback)
public global::System.Nullable<int> Count;
```

### P19 CLR indexer shape — not held

An exposed Mist indexer is a C# indexer with the corresponding default member and get/set surface.

Old guards and cases — `Backend.IndexerMetadataNameTests` (2).

C# consumers cannot use the staged declaration as table[index].

Proof scope — 5 accessor signatures, Tier 2. [Indexers](old-tests/Indexers/Program.mist).

```csharp
public int GetItem__1(int index)
public void Set_Item__2(int index, int value)
```

### P20 Indexer metadata collision — not held

A CLR indexer competing with a member named Item has a noncolliding metadata name while retaining bracket access.

Old guards and cases — `Backend.AbsorbedIndexerEmissionTests` (1), `Backend.IndexerMetadataNameTests` (3).

The standard control uses IndexerName and an indexer. The exact alternative name is a spelling choice.

Proof scope — 5 name and accessor signatures, Tier 2. [InteropNames](old-tests/InteropNames/Program.mist).

```csharp
public int Item;
public int GetItem__1(int key)
```

### P22 Packed layout — not held

An explicitly packed value preserves its byte-size and packing contract, including when ordinary values use normal struct layout.

Old guards and cases — `Backend.NewtypeEmissionShapeTests` (4), `Backend.PackedRepresentationTests` (1).

Standard has a packed backing region with Size = 1 and Pack = 1. Staged emits independent int and bool fields. The ordinary ValueLayout.Record control is a struct.

Proof scope — 5 type layout, Tier 2. [Packed](old-tests/Packed/Program.mist), [ValueLayout](old-tests/ValueLayout/Program.mist).

```csharp
public struct Packet
public int Kind;
public bool More;
```

### P23 Packed equality's CLR interface — not held

Automatic packed equality exposes a typed IEquatable implementation and compatible object equality without displacing a written implementation.

Old guards and cases — `Backend.PackedEnumEmissionTests` (1), `Backend.PackedOperatorTests` (10), `Backend.PackedRepresentationTests` (3).

The staged Packet declaration has no interface list, Equals members or GetHashCode. Standard declares IEquatable<Packet>.

Proof scope — 5 slot signatures, Tier 2. [Packed](old-tests/Packed/Program.mist).

```csharp
public struct Packet
```

### P24 Operator and conversion metadata — not held

An eligible source operator or conversion is bindable as a CLR operator with its original parameter and result shapes.

Old guards and cases — `Backend.CloneCopyEmissionTests` (1), `Backend.NewtypeEmissionShapeTests` (3), `Backend.OperatorEmissionTests` (5), `Backend.PackedRepresentationTests` (1).

Staged Mist call sites can invoke the generated methods. C# operator syntax cannot bind to these ordinary methods.

Proof scope — 5 operator signatures, Tier 2. [Operators](old-tests/Operators/Program.mist), [Newtypes](old-tests/Newtypes/Program.mist).

```csharp
public static global::Operators.Amount op_Addition__1(global::Operators.Amount left, global::Operators.Amount right)
public static int op_Explicit_Int32__2(global::Operators.Amount value)
public static int op_Implicit_Int32__1(global::Newtypes.Meters value)
```

### P28 Parameter collection metadata — not held

A variadic value collection retains params metadata for C# calls with separate elements.

Old guards and cases — `Backend.ParamsCollectionEmissionTests` (6).

The array signature lacks params.

Proof scope — 5 parameter signatures, Tier 1. [Callable](old-tests/Callable/Program.mist).

```csharp
public static int Sum(int[] values)
```

### P31 Windows executable initialization — not held

A Windows executable carries the locale module initializer used before user code runs.

Old guards and cases — `Backend.LocaleStartupTests` (5).

With --platform windows, staged emits Main and its project file but no ModuleInitializer or PosixLocale.Apply. Standard emits both in __Locale.g.cs. This is source evidence on macOS.

Proof scope — extra source at project writing, after 9, Tier 1. [WindowsLocale](old-tests/WindowsLocale/Program.mist).

```csharp
public static void Main()
```

### P34 CLR extension discoverability — not held

An exposed by-value extension is usable through C# extension syntax under its source member name.

Old guards and cases — `Backend.ExtensionCarrierEmissionTests` (11), `Backend.ToStringDeclarationEmissionTests` (1).

The generated static method lacks a this receiver, and both its containing type and name differ from the standard public extension surface.

Proof scope — 5 extension signature, Tier 2. [NativeExtension](old-tests/NativeExtension/Program.mist).

```csharp
internal static class Int32Extensions_Program_0
public static int Twice__1(int self)
```

### P37 Member shape under separate and composed builds — not held

A C# member reference to a Mist declaration binds consistently when compiling the library by itself and through a project that composes it.

Old guards and cases — `Backend.PropertyBackingStorageEmissionTests` (1).

The first line is from the library alone. The second is from the app. The trial switch's C# bridge observes the analogous mismatch as MissingFieldException.

Proof scope — 5 storage and the project-composition seam, Tier 4. [Storage](old-tests/Storage/Program.mist), [ReferencedStorage](old-tests/ReferencedStorage/Program.mist).

```csharp
public int Number;
public int Number { get; set; }
```

### P38 Newtype's copied callable members — not held

A nominal copy exposes the copied constructors and members under its own public type, including its properties.

Old guards and cases — `Backend.NewtypeEmissionShapeTests` (2).

Constructor and ordinary method controls are present. Receipt loses the copied Cost property surface.

Proof scope — 5 clone layout and signatures, Tier 2. [Newtypes](old-tests/Newtypes/Program.mist), [NewtypeClass](old-tests/NewtypeClass/Program.mist).

```csharp
public Coordinate(int x)
public int Shift(int delta)
public Receipt(int cost)
public int Cost;
```

### P39 Nullability flow attributes — not held

A nullable cloning conversion publishes its return-input null relationship to CLR callers.

Old guards and cases — `Backend.NullableEmissionTests` (7).

The line has neither nullable annotations nor NotNullIfNotNull. Standard emits the flow annotation for a nullable clone conversion.

Proof scope — 5 signature and 7 attribute tree, Tier 2. [NewtypeClass](old-tests/NewtypeClass/Program.mist).

```csharp
public static global::NewtypeClass.Bill op_Implicit_Bill__2(global::NewtypeClass.Receipt value)
```

### P41 Generic attribute identity — not held

A constructed attribute retains its CLR generic definition and type argument on the decorated declaration.

Old guards and cases — `Backend.AttributeEmissionTests` (1).

Staged applies a specialized nongeneric attribute type. Standard applies MarkerAttribute<int>.

Proof scope — 5 type layout and 7 attribute tree, Tier 2. [GenericAttribute](old-tests/GenericAttribute/Program.mist).

```csharp
[global::GenericAttribute.MarkerAttribute__1()]
public class MarkerAttribute__1 : global::System.Attribute
```

### P45 Callable clone surface — not held

A demanded typed clone of an eligible public class exposes Clone, including a covariant override for a reached derived class.

Old guards and cases — `Backend.DerivedCloneEmissionTests` (5).

Standard emits public virtual Point Clone() and public override Mark Clone(). The staged call uses the internal copy member and Mark has no declared Clone.

Proof scope — 5 clone signatures, Tier 2. [CloneSurface](old-tests/CloneSurface/Program.mist).

```csharp
internal global::CloneSurface.Point Copy__1()
public class Mark : global::CloneSurface.Point
```

### P29 CLR generic constraints — not reached (refused)

A CLR-visible generic signature retains constraints, including the unmanaged guarantee where a stampable generic is emitted.

Old guards and cases — `Backend.ExtensionCarrierEmissionTests` (4), `Backend.StampableConstraintEmissionTests` (6), `Backend.TypeEmitterMemberShapeTests` (2).

OpenGeneric stops with MIST0002 and no C#. The reached Stampable instance has a closed declaration, so it does not expose a C# generic constraint. Standard emits Host<T> with where T : class and Cell<T> with where T : unmanaged.

Proof scope — 2 declaration reach and 5 signature constraints, Tier 2. [OpenGeneric](old-tests/OpenGeneric/Program.mist), [Stampable](old-tests/Stampable/Program.mist).

```csharp
public struct Cell__1
```

### P40 Nested CLR generic signature — not reached (refused)

A nested generic type keeps both its enclosing and its own generic identity at the CLR boundary.

Old guards and cases — `Backend.NestedGenericTypeEmissionTests` (1).

OpenGeneric stops with MIST0002 and no C#. The extra reached control retains an ordinary CLR Box definition but flattens the nested closing.

Proof scope — 2 declaration reach and 5 generic layout, Tier 2. [OpenGeneric](old-tests/OpenGeneric/Program.mist), [Generics](old-tests/Generics/Program.mist).

```csharp
public class Box<T0>
public class Item__2
```

### P01 Top-level type access — held

Explicit and default accessibility survive on top-level classes.

Old guards and cases — `Backend.NewtypeEmissionShapeTests` (3), `Backend.TypeModifierEmissionTests` (3).

Proof scope — 5 layout, Tier 1. [Modifiers](old-tests/Modifiers/Program.mist).

```csharp
internal class Hidden
internal class Bare
public sealed class Closed
```

### P03 Type sealing — held

A sealed class prevents derivation and a sealed Mist struct remains a legal CLR value type.

Old guards and cases — `Backend.TypeModifierEmissionTests` (4).

Proof scope — 7 tree modifiers, Tier 1. [Modifiers](old-tests/Modifiers/Program.mist).

```csharp
public sealed class Closed
public struct Frozen
```

### P06 Readonly field metadata — held

Fields of readonly types are init-only and writable fields remain writable.

Old guards and cases — `Backend.NewtypeEmissionShapeTests` (1), `Backend.ReadonlyTypeEmissionTests` (2).

Proof scope — 5 storage mutability, Tier 1. [Storage](old-tests/Storage/Program.mist), [StackOnly](old-tests/StackOnly/Program.mist).

```csharp
public readonly int Amount;
public int Amount;
public readonly int Position;
```

### P08 Byref-like type — held

Ref structs stay byref-like while regular structs stay ordinary CLR value types.

Old guards and cases — `Backend.RefStructEmissionTests` (4).

Proof scope — 5 storage classification, Tier 1. [StackOnly](old-tests/StackOnly/Program.mist), [Modifiers](old-tests/Modifiers/Program.mist).

```csharp
public ref struct Cursor
public struct Frozen
```

### P13 Attribute argument values — held

Attribute positional and named values survive, including Type arguments, flag constants and literal arrays.

Old guards and cases — `Backend.AttributeEmissionTests` (4).

Proof scope — 7 attribute argument tree, Tier 2. [AttributeConstants](old-tests/AttributeConstants/Program.mist), [Attributes](old-tests/Attributes/Program.mist).

```csharp
[global::AttributeConstants.MarkAttribute(typeof(string), new int[] { 2, 3 })]
[global::System.AttributeUsageAttribute((global::System.AttributeTargets.Class | global::System.AttributeTargets.Struct), Inherited = false)]
[global::System.ComponentModel.DataAnnotations.RangeAttribute(0, 100, ErrorMessage = "out of range")]
```

### P14 CLR slot override — held

A CLR virtual method or property fill has an override signature. An ordinary Mist member keeps its own declaration.

Old guards and cases — `Backend.MethodEmitterOverrideTests` (8), `Backend.ToStringDeclarationEmissionTests` (8).

Proof scope — 5 slot signature, Tier 2. [Override](old-tests/Override/Program.mist), [NativeSlotGetter](old-tests/NativeSlotGetter/Program.mist), [Slots](old-tests/Slots/Program.mist).

```csharp
protected override void InsertItem(int index, int item)
public override string Message
public int ToString(int repeat)
```

### P18 Reference passing and returns — held

CLR-visible ref and readonly-reference parameters and results keep their direction and location contract.

Old guards and cases — `Backend.AsyncSlotReceiverTests` (2), `Backend.CapturedReceiverDecisionTests` (3), `Backend.LentLocationEmissionTests` (14), `Backend.ReadonlyRefReturnDecisionTests` (1).

This holds for a primitive class member and property. Generic loan wrappers and address reconstruction belong to the lowering unless their signature is exposed as a CLR slot.

Proof scope — 5 signatures, Tier 1. [References](old-tests/References/Program.mist).

```csharp
public ref int Place()
public ref readonly int Read()
public int ReadInput(in int input)
public void Change(ref int input)
public ref int Value
```

### P21 Native enum metadata — held

A native numeric enum exposes genuine CLR enum members with their number and declared backing width.

Old guards and cases — `Backend.EnumStorageDecisionTests` (1), `Backend.NativeEnumTests` (8).

Proof scope — 5 enum layout, Tier 1. [Enums](old-tests/Enums/Program.mist).

```csharp
public enum Code : global::System.Int64
Ok = 200L,
Missing = 404L,
```

### P25 Nominal newtype shape — held

A newtype has its own CLR nominal identity and keeps the source's value-versus-reference kind.

Old guards and cases — `Backend.NewtypeEmissionShapeTests` (7), `Backend.TupleNewtypeEmissionTests` (4).

Readonly and conversion metadata have separate rows.

Proof scope — 5 type layout, Tier 1. [Newtypes](old-tests/Newtypes/Program.mist), [NewtypeClass](old-tests/NewtypeClass/Program.mist).

```csharp
public struct Meters
public struct Coordinate
public class Receipt
```

### P26 Generated project startup metadata — held

An executable selects the configured Main and a library has no StartupObject even with Main declarations.

Old guards and cases — `Backend.EntryPointEmissionTests` (2), `Backend.StartupTests` (2).

The library project file has no StartupObject element. Entry-point admission belongs to shared analysis.

Proof scope — project writing after 9, Tier 1. [Startup](old-tests/Startup/Program.mist), [StartupLibrary](old-tests/StartupLibrary/Program.mist).

```xml
<StartupObject>Startup.Second</StartupObject>
<OutputType>Library</OutputType>
<GenerateProgramFile>false</GenerateProgramFile>
```

### P27 Namespace and CLR source names — held

An ordinary top-level declaration is bindable by its written namespace and source name.

Old guards and cases — `Backend.CompilationUnitLayoutTests` (1), `Backend.EnumMemberEmissionTests` (4), `Backend.KeywordIdentifierEmissionTests` (2), `Backend.MonomorphNamespaceEmissionTests` (1).

Scopes, qualification syntax and C# escape characters are printer details. P02 covers nested names.

Proof scope — 5 declaration naming, Tier 1. [Modifiers](old-tests/Modifiers/Program.mist), [Storage](old-tests/Storage/Program.mist).

```csharp
namespace Modifiers;
public class Outer
namespace Storage;
public class Meter
```

### P30 Task and synchronous signatures — held

An explicitly async public callable exposes a task result and the synchronous callable retains its synchronous result.

Old guards and cases — `Backend.AsyncAccessorMethodGroupTests` (1), `Backend.AsyncSlotBridgeEmissionTests` (2), `Backend.ExtensionAsyncPromotionTests` (5).

Extension discoverability and slot matching are separate properties. The plain-method probe does not exercise every implicit-wait bridge.

Proof scope — 4 wait convention and 5 signature, Tier 2. [Callable](old-tests/Callable/Program.mist).

```csharp
public static async global::System.Threading.Tasks.Task<int> Later(int value)
public int Named(int factor)
```

### P32 CLR-facing parameter names — held

Written names stay available to C# named argument calls on exposed signatures.

Old guards and cases — `Backend.ClosingWitnessConstructionTests` (3), `Backend.ExtensionCarrierEmissionTests` (1).

Generated parameters used solely inside wrapper calls are outside this property.

Proof scope — 5 signature names, Tier 1. [Callable](old-tests/Callable/Program.mist), [Newtypes](old-tests/Newtypes/Program.mist).

```csharp
public int Named(int factor)
public Coordinate(int x)
```

### P33 Supplied generic storage identity — held

A CLR-facing List<int> result stays the supplied CLR List<int> rather than a nominal Mist substitute.

Old guards and cases — `Backend.StoredListEmissionTests` (1).

Proof scope — 5 supplied storage, Tier 1. [StoredList](old-tests/StoredList/Program.mist).

```csharp
public static global::System.Collections.Generic.List<int> Make()
```

### P35 CLR interface identity and slots — held

A Mist abstract has an interface with callable slots, and its conformers implement that interface.

Old guards and cases — `Backend.ConformanceForwarderEmissionTests` (7), `Backend.ToStringDeclarationEmissionTests` (1).

This is the ordinary conformance case. Forwarder names and routing in explicit closed mappings need their own inputs at that stage.

Proof scope — 5 layout and slot signatures, Tier 2. [Slots](old-tests/Slots/Program.mist).

```csharp
public interface IMeasure
public int Measure();
public int Value { get; }
public class Parent : global::Slots.IMeasure
```

### P36 Callable constructor surface — held

Synthesized defaults preserve the written CLR constructor and do not add a public parameterless constructor where none is provided.

Old guards and cases — `Backend.ClosingWitnessConstructionTests` (3), `Backend.ConstructedDefaultEmissionTests` (1), `Backend.DefaultSynthesisTests` (1), `Backend.DerivedDefaultEmissionTests` (1).

The staged Settings file has one constructor. The simulated default is constructed in the caller's body.

Proof scope — 5 constructor signature, Tier 1. [DefaultConstructor](old-tests/DefaultConstructor/Program.mist).

```csharp
public Settings(int input)
t1.Value = 4;
```

### P42 Ancestor conversion metadata — held

A struct that absorbs an ancestor exposes the implicit CLR conversion to that ancestor.

Old guards and cases — `Backend.StructAncestorConversionSignatureTests` (1).

The independent generic-open variant is subject to the declaration reach shown under P29 and P40.

Proof scope — 5 layout and conversion signature, Tier 2. [StructAncestor](old-tests/StructAncestor/Program.mist).

```csharp
public static implicit operator global::StructAncestor.Root(global::StructAncestor.Leaf value)
```

### P43 JSON construction metadata — held

A payload-backed enum exposes the constructor selected for JSON deserialization.

Old guards and cases — `Backend.EnumStorageDecisionTests` (1).

The attribute is immediately followed by the public string constructor.

Proof scope — 7 declaration tree, Tier 1. [Enums](old-tests/Enums/Program.mist).

```csharp
[global::System.Text.Json.Serialization.JsonConstructor]
public Quality(string value)
```

### P44 CLR enumeration slots — held

An iterator conforming through a Mist abstract exposes the generic and nongeneric CLR iterator surfaces, including reset and disposal.

Old guards and cases — `Backend.IteratorBoilerplateEmissionTests` (27).

The staged C# compiled. The control exercises transitive conformance for both the enumerator and enumerable.

Proof scope — 5 supplied slots and signatures, Tier 2. [IteratorSurface](old-tests/IteratorSurface/Program.mist).

```csharp
global::System.Collections.Generic.IEnumerator<int> global::System.Collections.Generic.IEnumerable<int>.GetEnumerator()
global::System.Collections.IEnumerator global::System.Collections.IEnumerable.GetEnumerator()
global::System.Object global::System.Collections.IEnumerator.Current
void global::System.Collections.IEnumerator.Reset()
void global::System.IDisposable.Dispose()
```

### P46 Native flags enum metadata — held

A native-width packed flags enum exposes its integral backing, FlagsAttribute and written composite member values.

Old guards and cases — `Backend.PackedEnumEmissionTests` (5).

Proof scope — 5 enum layout, Tier 1. [FlagsLayout](old-tests/FlagsLayout/Program.mist).

```csharp
[global::System.Flags]
public enum Access : global::System.Byte
Both = 5,
```

### P47 Non-native packed enum width — held

A packed enum declared at exactly three bytes remains a three-byte value with its flag operation contracts.

Old guards and cases — `Backend.PackedEnumEmissionTests` (4).

This is the three-byte case. P22 covers packed structs.

Proof scope — 5 packed enum layout, Tier 2. [FlagsLayout](old-tests/FlagsLayout/Program.mist).

```csharp
[global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Explicit, Size = 3)]
[global::System.Runtime.InteropServices.FieldOffset(2)]
public static global::FlagsLayout.Channels operator |(global::FlagsLayout.Channels left, global::FlagsLayout.Channels right)
```

## Behavior coverage

AF means a sample referenced by the [AllFeaturesV2 manifest](../../../../samples/AllFeaturesV2/mist.toml) and invoked by its orchestrator. Spike names refer to the [staged programs](../programs/). “Partial” identifies related output without an exact equivalent of the old assertion. The TSV repeats the evidence for each B row.

| ID | Observable behavior | Existing output |
| --- | --- | --- |
| B01 | Pattern composition, branch bindings and erased length discrimination | Partial. AF PatternMatching, TuplePatternMatching and SizedSequencePatterns print matching results. Spike PatternsTuples, PatternsReads and PatternsSlots print selected cases. No one of those reproduces the full wide-tuple and erased-container matrix. |
| B02 | Declared defaults and initialization reach the constructed value | Yes for ordinary and dependent defaults. AF DefaultKeyword, OptionalDefaultability and StampableTypes. Spike ArrayStamp, ConstructionStates and ClosingsDefaults. The StampRepresentationRuntimeBoundary test's exact combined 1561 result is additional. |
| B03 | Structured context is isolated and restored on return, failure and overlap | Yes. AF StructuredContext includes gated concurrent scopes and parent restoration. Spike ContextsNested and ContextsOrder exercise restoration and read order. |
| B04 | Waiting adapters complete and yield results in evaluation order | Partial. AF StructuredConcurrency and DelegateFuncConversion. Spike FunctionsWait and WaitingFunctionToSuppliedCode. The old gated adapter schedule is additional. |
| B05 | Owned operands and storage release on the owed paths, once and in order | Partial. AF DropSemantics, ResourceTransfer and AsyncDropChaining. Spike DropSemanticsSections, UnionsEndings and ConstructorThatThrows. Per-loop, yielded-arm and exceptional-argument combinations are more specific than this sample coverage. |
| B06 | Effectful reads and call arguments execute once in source order | Partial. AF CompoundAssignment, PropertyInitializers and RuntimeDependentValues. Spike IndexerOrder, CarrierThenWrite, FoldControlEagerParts and StoreInArgument. These print selected order traces, while the old cases vary the operand and the point at which it leaves. |
| B07 | A reference or loan reaches the selected storage across reads and writes | Partial. AF RefParameters, ClrRefReadonly, LendableComposites and RuntimeDependentValues. Spike ChosenPlaceAcrossWait, PropertyReference and ReadLentOptional. These cover distinct alias shapes and do not replay every old nested case. |
| B08 | Numeric and bitwise results preserve promotion, wrapping and masks | Yes for representative results. AF BitwiseOperators, ProofArithmetic and OperatorOverloads. Spike CallsBits and CallsOperators. |
| B09 | Entry selection executes only the intended startup body and preserves exit behavior | Partial. AF TopLevelStatements shows the statements. Spike FunctionsEntry exercises staged top-level entry. AF's stdout has no nonzero exit-code comparison and no test-specific pair of competing entries. |
| B10 | Invariant formatting preserves displayed numbers and type names | Partial. AF Primitives and GenericTypes print representative numbers and names. No AF or spike output identified for the old culture-switch and erased-type formatting matrix. |
| B11 | A clone copies its source state and arithmetic yields the correct wrapper value | Partial. AF NewtypeClones. Spike ConversionsClone. The private inherited readonly state control is additional. |
| B12 | The bound overload is called after rebinding or closing a member | Partial. AF CallableInference, InheritedGenericMembers and OpenUnions. Spike CallsFunctions and GenericsContracts. The Roslyn ambiguity control is additional. |
| B13 | A caught CLR call yields the intended result or error | Yes for representative catches. AF ClrCatch. Spike FunctionsCatch. |
| B14 | Retroactive conformance completes the selected async call once | Partial. AF AbstractTypes and StructuredConcurrency show their respective halves. Spike DeclaredQualified and WaitInGetter do likewise. No identified print of the exact retroactive async bridge with a counted call. |
| B15 | Packed equality chooses the intended comparison or reports the bad comparison | Partial. AF PackedTypes prints identity and packed equality cases. No identified sample for the nonboolean codec comparison failure. |
| B16 | Regex full-match uses whole-input semantics | Yes. AF RegexLiterals. Spike PatternsRegex. |
| B17 | A property initializer supplies the initial value | Yes. AF PropertyInitializers. Spike PropertyInitializer. |
| B18 | A computed or nonconstant enum retains the intended variant identity | Partial. AF Enums and EnumObjects. Spike EnumPayloads and EnumComparisons. The representation-only eligibility branches remain implementation decisions. |
| B19 | A default binding constructs the closed type with nested overrides | Yes for representative defaults. AF DefaultKeyword and RuntimeDependentValues. Spike ClosingsDefaults. |
| B20 | An optional cast performs its conversion on the present payload | Partial. AF CastOperators and RegexLiterals. Spike ConversionsRoutes and PatternsOptional. No identified print isolating the regex-conversion-then-optional-entry combination. |
| B21 | A writing async member reaches the original struct storage or box | Partial. AF RuntimeDependentValues. Spike StructMemberThatWaits and ClosingRoutedCalls. The constrained and boxed alternatives differ from the basic case. |
| B22 | Local functions return their awaited result in scope | Yes. AF LocalFunctions. Spike FunctionsLocal. |
| B23 | Flag checks and iteration use the intended mask and order | Yes for representative cases. AF ClrFlags and PackedTypes. Spike EnumClr and EnumFlags. |
| B24 | Task composition preserves completion and the returned result | Partial. AF StructuredConcurrency. Spike FunctionsAsync and CleanupThatWaits. The old combinator overload cases are additional. |
| B25 | Replacing a property value releases the previous owner correctly | Partial. AF SubstructuralFieldDiscipline and ResourceTransfer. Spike ConstructionStates. The old optional and bodied-accessor write paths add cases. |
| B26 | Exchange returns the old value while installing the new one | Yes for representative storage. AF CompoundAssignment and ResourceTransfer. Spike StoreInArgument and PropertyStorage. |
| B27 | Interpolation uses the intended present or absent optional value | Partial. AF OptionalTypes and Primitives print their respective cases. No identified output equivalent to both optional interpolation controls. |
| B28 | Sized list patterns read the selected elements and slices | Yes for representative sizes and slices. AF SizedSequencePatterns and SliceableTypes. Spike ClosingsSlices and PatternsReads. |
| B29 | Static initialization resolves storage dependencies in order | Partial. AF DefaultKeyword and RuntimeDependentValues. Spike ContextsStatics. No identified print of every dependency-removal case. |
| B30 | Conversion copies the selected private or constructed source state | Partial. AF NewtypeClones. Spike ConversionsClone and ConversionsStorage. |
| B31 | An inherited body works where its ref-struct receiver can be used without boxing | Partial. AF RefStructs and StructInheritance. Spike DeclaredStack and DeclaredInheritance. No identified output using the exact inherited copy control. |
| B32 | A moved linear local is released by its new owner | Yes for representative moves. AF Ownership and ResourceTransfer. Spike OwnedTypes and UnionsEndings. |
| B33 | A ref struct reaches the intended inherited default where the call needs no boxing | Partial. AF RefStructs and AbstractTypes show each feature. Spike DeclaredStack and InheritedDefault. No identified output of the exact ref-struct default conformance matrix. |

## Rules without a direct owning-stage test

The fully uncovered rules in this audit are R01 (System.FlagsAttribute admission), R05 (foreign conformance), R08 (ambiguous readonly and ref declaration), and R14 (runtime dependent attribute arguments). R04, R07, R11, R13, R15–R18 and R22 have related coverage with the gaps below. “No direct test found” is a source-audit result for this revision.

| ID | Rule | Owner and proof scope | Existing owning-stage test or gap |
| --- | --- | --- | --- |
| R01 | Only native CLR enum declarations may use System.FlagsAttribute in this way. Applying it in Mist cannot declare a packed flags enum. | Declaration analysis, Tier 1 | No direct owning-stage coverage found. Semantics.FlagsOperatorDecisionTests covers consumption of supplied flags, not attribute admission. |
| R02 | An executable must have an unambiguous entry point selected for that project. | EntryPointAnalyzer and EntryPointSelection, Tiers 2 and 1 | Yes. ProgramAnalysis.EntryPointAnalyzerTests.TheCompiledExecutableRequiresItsOwnEntryPointRegardlessOfAReferencedMain and EntryPointSelectionTests.SeveralMains_WithNoSetting_AreRefusedSuggestingOne. |
| R03 | A default must exist for the type and its required storage, without a cyclic demand. | DefaultabilityAnalyzer and storage-default decisions, Tiers 1–2 | Yes. ProgramAnalysis.DefaultabilityRefusalTests covers constructors without a default block, missing field defaults and default-demand cycles. |
| R04 | A derived struct may not redeclare an inherited field, and an intrinsic CLR value type cannot be absorbed as a Mist struct base. | Declaration shape analysis, Tier 1 | Partial. ProgramAnalysis.DeclarationShapeRefusalTests.RefusesNamedCase includes field-redeclared-from-a-base. No matching direct test found for the intrinsic struct base admission and its attribution to the declaring type. |
| R05 | A retroactive with conformance cannot alter an ambient CLR declaration. | Conformance declaration analysis, Tier 1 | No direct owning-stage test found for rejecting a CLR with target. ConformanceRefusalTests covers other member and mapping failures. Abstract-type-unification Requirement 20.9 states the restriction. |
| R07 | An unbounded recursive specialization must be identified at the growing use instead of expanding indefinitely. | Growth decision at closed-program discovery, staged Stage 2, Tier 2 | No direct test found of staged reach refusing this genuinely unbounded growth. Semantics.ExpandingClosingTests tests recognition of expanding shapes, which is partial coverage of the prerequisite decision. |
| R08 | An ambiguous combination of readonly receiver and mutable ref result is rejected on the declaration that introduces it. | Declaration signature analysis, Tier 1 | No direct owner test found for the MIST0009 ambiguous signature. ReadonlyReferenceSiteTests covers readonly storage and use-site binding, a different decision. |
| R09 | A ref struct cannot run an inherited body or default that would box its receiver. | RefStructPositionAnalyzer, Tier 2 | Yes. Surviving methods in ProgramAnalysis.RefStructMembersTests include AnInheritedBodyCallingADefaultThatBoxes_IsRefusedUnlessTheRefStructAnswersTheDefault and AUseOfAnInheritedProperty_IsRefusedWhereItRunsTheAccessorThatBoxes. |
| R11 | A write cannot address an unnameable slot through an unknown closing. | UnknownClosureAnalyzer and place analysis, Tier 2 | Partial. ProgramAnalysis.UnknownViewPlaceTests covers refusing a writing receiver and taking a reference into an unknown-held value. No matching test found for the exact unreachable substituted write reported in UnknownPlaceRelayTests. |
| R12 | A default block cannot initialize the same member twice. | Initializer binding and block analysis, Tier 2 | Yes for the owning decision. ProgramAnalysis.InitializerBlockTests asserts the repeated Value diagnostic. The pack-specific reporter and position are old emitter machinery. |
| R13 | A dependent value parameter is not a CLR type name, and a runtime closing that cannot be represented as a CLR Type cannot be materialized as a type object. | Body and type-site binding, Tier 2 | Partial. RuntimeDependentValues.BodySiteClosingBindingTests.ASignatureWrittenInABodyAndATypeValueStillRefuseAValuesName covers the dependent value name. No direct owner test found for refusing a type object of a whole runtime closing. |
| R14 | A CLR attribute cannot use a runtime-dependent value as a compile-time constant. | Attribute argument binding, Tier 1 | No direct test found for the captured dependent slot form. Constant flags and ordinary literal attribute binding are distinct cases. |
| R15 | A conforming slot and its answer must agree on the location access the public signature offers. | SlotSignatures in shared analysis, Tier 1 | Partial. ProgramAnalysis.SlotSignatureDecisionTests.ALeaseParameterAllowsOnlyTheArgumentAccessOfferedByTheSlot checks the general rule. No direct matching test found for the old async location-convention matrix. |
| R16 | A Drop that cannot share its base's cleanup obligation is refused. | Drop hierarchy analysis, Tier 1 | Partial. ProgramAnalysis.BaseDropObligationTests.AClassWhoseDropObligationDiffersFromItsBasesIsRefusedOnce checks obligation compatibility. No direct owner test found for the exact returned-value Drop hierarchy and attribution asserted with MIST0572. |
| R17 | Initialization or an accessor position requiring synchronous completion refuses an unsupported wait at that site. | Wait facts and Stage 6 safety, Tier 2 | Partial. Backend.Staged.Safety.WaitSafetyTests.AWaitIsRefusedWhereNoMemberCanHostItAndAPlaceIsNotLentToAMemberThatWaits covers a constructor and restricted positions. No direct matching owner test found for the promoted slice or these initializer variants. |
| R18 | A runtime narrowing that erases the slot cannot assert a nested length that it cannot observe. | Pattern and closing analysis, Tier 2 | Partial. RuntimeDependentValues.BodySiteClosingBindingTests.AUnionTestAdmitsAClosingThatDiffersOnlyInARuntimeSlotAndRefusesAnotherLiteral tests the binder distinction. No direct owner refusal found for the old nested sized-element cases with MIST0013. Positive sized-sequence guards are B01. |
| R20 | A live stack-only value or place that cannot survive suspension is refused. | Staged Stage 6 wait safety, Tier 2 | Yes for the core liveness decision. Backend.Staged.Safety.WaitSafetyTests.AStackOnlyValueAliveAcrossAWaitIsRefusedByName and AStructReceiverIsRefusedOnlyInAMemberThatWaitsAndUsesIt cover it. The old property/iterator and async signature matrices have additional positions. |
| R22 | The logical result at a CLR boundary lifts a runtime closing when the value is not statically proved to hold the required closing. | Program Model closing contracts, Tier 1 | Partial. Other methods of RuntimeDependentValues.RunTimeClosingBoundaryTests test RunTimeClosings.Qualifies and Lift directly. The single old-dependent method that toggles old emitter routing is listed here. Its route-dependent test cannot serve as independent coverage. |

## Verification

The pinned Storm submodule and .NET SDK 10.0.113 were used on macOS with `taskpolicy -a` and `DOTNET_USE_POLLING_FILE_WATCHER=1`. The standard build reported zero warnings and errors. The full ledger `TestResults/ledger/20261227-160107-2-hSFYws` passed 39,796 cases across four assemblies. The preceding attempt `TestResults/ledger/20261227-155606-1-OnUczl` reached the same case population. Its three sample failures came from the SDK launcher passing application DLL invocations to the SDK entry point. Pinning the SDK through a transient `global.json` restored normal application startup. `dotnet format Mist.slnx --verify-no-changes --no-restore` exited zero.

All 38 probe projects built with standard. Staged exited zero for 36. OpenGeneric exited 1 with `MIST0002: No C# source files found to compile.` StructAccess exited 1 with MIST0003 after emitting `protected int Read()`. The report distinguishes a reachable declaration with an incorrect signature from missing C# output. WindowsLocale was built with `--platform windows`. [Probe projects](old-tests/).

Both selectors also ran the seven host-executable probes successfully. Startup printed `second`, References `2`, Newtypes `12`, Operators `5`, Slots `1`, and ReferencedStorage `4` on both. Generics printed `` Box`1 `` on both and `Item` under standard / `Item__2` under staged on the second line. The property comparison used emitted source and project files, so equal stdout still permits ABI differences.

Replay from the repository root with SDK 10.0.113. Replace `Storage` with a linked probe. Use `run` for a host-executable probe and append `--platform windows` for WindowsLocale.

```sh
probe=Storage
target="$(mktemp -d)"
taskpolicy -a dotnet run --project Source/Mist.CLI --no-build -- build "spikes/backend/staged/notes/old-tests/$probe" --pipeline staged --output "$target/out" --bin "$target/bin" --quiet
```
