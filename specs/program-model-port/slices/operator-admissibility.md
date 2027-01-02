# Slice: what the built-in operators admit

The [requirements](../requirements.md) and the [design](../design.md) govern this slice. Its task is MIST-4949. The
behavior is requirements 1 and 6 of [bitwise-operators](../../bitwise-operators/requirements.md) and requirement 6 of
the standard library.

**Path.** It starts where a binder or the operator rule has an operator and its operands' types. It covers reading a
type through its wrappers, classifying and promoting numbers, which constant may stand beside a `ulong`, when a
declared operator is sought and when its answer is used, and the built-in result otherwise. `OperatorBinder`,
`CompoundAssignmentBinder`, `PredicateBinder` and `OperatorDecision` reach it through `OperatorAdmissibility`. The
[competition between declared operators](operator-selection.md), cast selection, enum allocation, constant evaluation
and Stage 5's own judgments are not in it.

The implementation is three files in `Source/Mist.ProgramModel`: `Model/Expressions/OperatorKinds.mist`,
`Construction/Binding/NumericOperands.mist` and `Construction/Binding/OperatorAdmission.mist`.

## Mapping

"Borrowed" has the meaning the design gives it. Nothing here outlives the expression being typed, except
`OperatorAdmission`, which holds one stateless adapter for the life of the process.

| C# helper | Form | Mist contract | Ownership and lifetime | Identity and equality | Errors | Evaluation and allocation |
|---|---|---|---|---|---|---|
| `BinaryOperatorKind`, `UnaryOperatorKind` | enums | The same enums, in the same namespace and order | None | By value | None | Comparing two in Mist boxes both, see the cost |
| `DeclaredKind(op)` and the unary `switch` | nullable enum | `OperatorKind? OperatorForms.Declared(kind)`, `DeclaredUnary(kind)` | None | By value | Absent where no declaration can supply the operator | None |
| `BitwiseOperators.IsBinary`, `IsShift`, `Width` | static | `OperatorForms.IsBitwise`, `IsShift`; `int NumericOperands.Width(type)` | Pure | By qualified name | Width 0 for a type that is not a whole number | The caller unwraps the type first |
| `IsNumeric`, `IsSigned`, `Unnegatable` | LINQ over arrays | `bool NumericOperands.IsNumeric`, `IsSigned`, `IsUnsigned` | Pure | By qualified name | None | No allocation. C# made an iterator and a closure per question |
| `Promoted(left, right)` | nullable record | `string? NumericOperands.Promoted(left, right)`, a qualified name | Pure | By qualified name | Absent unless both are numbers | The caller resolves the name, so nothing is resolved for a comparison |
| `Underlying(type)` | recursive switch | `IMistType OperatorAdmission.Underlying(type)` | Type is borrowed | The wrapped entity itself | An alias with no target is its own answer | One step per wrapper, in the same order |
| `Binary(...)`, `Unary(...)` | record `OperatorChoice` | `AdmittedOperator Binary(op, left, right, constants, IBinaryOperators)`, `Unary(op, operand, IDeclaredOperators)`; a readonly struct with `Result` and `Declared` | Operands and constants are borrowed for the call | `Result` is the operand, the declared return type or a well-known type, by reference. `Declared` holds the selected operator or the tie in its order | An absent `Result` is a refusal, or a tie where `Declared` holds one | See below |
| `OperatorSelection.Select(...) is var (selected, tied)` | tuple | `OperatorOutcome IDeclaredOperators.Select(kind, operands)` | The outcome is owned by the call | The same candidates and the same list | No winner and no tie falls back to the built-in | One outcome, and one operand list in Mist where C# passed an array |
| `wellKnown(type)` | delegate | `IMistType IBinaryOperators.Known(name)` | Borrowed from the model | By reference | None | Asked once, and only for the type that is the answer |
| `joins(operand)` | local function | `bool IBinaryOperators.JoinsText(operand)` | Borrowed | None | False without an interner | Asked only of a ref struct beside text |
| `ConstantsOf(left, right)` | static with local functions | `IReadOnlyList<Int128?> Constants(IConstantOperand, IConstantOperand)` | The caller owns the list | By value, left then right | Absent where no constant is known | `Written` unless a signed operand stands beside a `ulong`; then `Evaluate`, and `AwaitsMember` only where that finds no value. A switch stops at its first arm that does not convert. `Arms` is a lazy `IEnumerable`, so no later arm is read or wrapped: one iterator for the switch and one adapter for each arm read |
| `FitsUInt64`, `PairsWithSigned`, `SameEnum`, `OrdersAsANumber`, `SameForeignOrAnonymous` | static | Private to the rules, over `IOperandTypeFacts` | Borrowed | Declared enums and foreign types by qualified name, anonymous types by identity relation | None | As before |

There is no source `out` parameter or record copy on the path, and `Arms` is its only iterator.

The order of a binary decision is kept, because each step hides the next: bitwise and shift, a packed enum, an operand
without a type, `unknown` and a union, a declared operator, an open operand, a signed operand beside a `ulong`, and
the built-in. An intrinsic declaration does not answer for an open operand, even as one of a tie. C# asked about
packed enums a second time in the built-in step. The first question already refuses everything the second did, so it
is asked once.

## Temporary C# boundary

| File | Role | Removed when |
|---|---|---|
| `OperatorKinds`, `NumericOperands` and `OperatorAdmission`, each ending in `.ProgramModelSeed.cs` | Seed twins for the default build | The default build starts from a Mist compiler |
| `OperandTypeFacts.cs` | Names the entity classes that have no contract, and asks `EnumClosings`, `TypeIdentity`, `ConversionRelation`, `PackedStorage` and `RefStructs` | Those classes and relations are Mist's |
| `DeclaredOperators.cs` | Calls `OperatorSelection`, resolves a name to its well-known type, asks the interner's emitted conversions | Operator lookup, `WellKnownTypes` and `TypeInterner` are Mist's |
| `ConstantOperand.cs` | Shows a bound expression to the constant rule and calls the two constant evaluators | Bound expressions and the evaluators are Mist's |
| `OperatorAdmissibility.cs` | The callers' signatures, and `Accepts`, which is the conversion classifier's answer for `OperatorSelection` | `OperatorChoice` and the callers are Mist's |
| `BitwiseOperators.cs` | The callers' signatures, beside the folding it still owns | Constant folding is Mist's |

## Cost

Measured through `OperatorAdmissibility` on an Apple arm64 machine with .NET 10, a Release harness over Debug
assemblies: the best of seven runs of 30,000 iterations after warm-up. Bytes are exact; the machine was shared, so the
times only show that no row changes by an order of magnitude.

| Operation | C# before | Seed twin | This contract, in Mist |
|---|---|---|---|
| `byte * short`, promoted | 1,012 ns, 1,904 B | 664 ns, 1,656 B | 933 ns, 2,920 B |
| `int + int`, declared intrinsic | 1,159 ns, 2,848 B | 1,239 ns, 2,512 B | 1,406 ns, 3,296 B |
| `string + byte` | 518 ns, 1,488 B | 650 ns, 1,656 B | 863 ns, 2,824 B |
| `byte & byte` | 144 ns, 40 B | 153 ns, 88 B | 161 ns, 328 B |
| `uint \| byte` | 868 ns, 1,912 B | 805 ns, 1,656 B | 1,055 ns, 3,112 B |
| An enum `==` itself | 530 ns, 1,472 B | 543 ns, 1,432 B | 846 ns, 2,456 B |
| `ulong * long`, refused | 482 ns, 1,448 B | 550 ns, 1,568 B | 840 ns, 2,496 B |
| `-short` | 334 ns, 1,200 B | 301 ns, 968 B | 385 ns, 1,312 B |
| Constants of two `int` | 97 ns, 136 B | 118 ns, 176 B | 126 ns, 184 B |
| Constants of a `ulong` and an `int` | 152 ns, 248 B | 211 ns, 288 B | 242 ns, 296 B |
| `IsNumeric` of `string` | 105 ns, 208 B | 51 ns, 0 B | 52 ns, 0 B |

The twin adds one adapter and one outcome per operator and saves the iterators. Most of what Mist adds to that is 48 B
for each comparison of two enum values, which the backend emits as `object.Equals`, in a `switch` as well as in `==`.

## Proof

| Claim | Where |
|---|---|
| Promotion, widths and bitwise results; wrappers; what is never asked; deferral before selection; intrinsic fallback; whole ties; packed text; enum bases; foreign types; constant order, unbound members and the first refused arm, with no later arm read from a bound switch; the selected assembly | `OperatorAdmissionTests`, Tier 1 |
| Flags, closed enums, anonymous types, negation, the `ulong` boundary through real expressions | `FlagsOperatorDecisionTests`, `ClosedEnumDecisionTests`, `AnonymousOperatorDecisionTests`, `UnaryNegationRuleTests`, `OperatorPositionRefusalTests`, `BitwiseDecisionTests` |
| Ref structs beside text | `RefStructConcatenationDecisionTests` |
| Declared operators and ties through real lookup | `ClosedOperatorSelectionTests`, `OperatorDecisionTests` |
| Everything else is unchanged | The full suite on both builds. The Mist build compiles no twin, so no C# decision remains on the path |
