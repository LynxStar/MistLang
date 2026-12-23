# Design Document: Explicit Closing Implementations

## Overview

A class or struct may write a method or property whose name is qualified by one closing of an abstract
it conforms to:

```mist
public class Both : IA<1>, IA<2>
{
    int IA<1>.Size() { return 17; }
    int IA<2>.Size() { return 5000; }
}
```

Such a Qualified_Member fills that closing's slot and no other. It is the in-body counterpart of a
top-level `with` block (abstract-type-unification Requirements 19 to 21), and C# explicit interface
implementation is its model wherever no Mist spec says otherwise.

The feature changes four stages:

1. **Grammar and pretty printer.** A `ClosingQualifier` (`IA<1>.`) may precede the name of a method or
   property declaration. The printer writes it back.
2. **Program model.** `Method` and `Property` gain `ImplementedClosing`. The builders resolve the
   qualifier, refuse the modifiers a qualified member cannot carry (`MIST0636`), and keep the member in
   the type's member lists. Name lookup on the type skips it.
3. **Program analysis (Stage 5).** Slot answering prefers a Qualified_Member at its closing. A new rule,
   `QualifiedMemberAnalyzer`, judges the qualifier, the slot, double fills and ambiguous calls
   (`MIST0634`, `MIST0635`, `MIST0637`, `MIST0638`).
4. **Backend.** The body is emitted as a public member under a hidden name, with a C# explicit
   implementation of the closing that forwards to it. A call on the type that only the Qualified_Member
   answers is written to the hidden name.

## Choices taken from C#

Each of these is a behaviour C# explicit interface implementation settles and no Mist spec contradicts.
The C# behaviour was confirmed on .NET 10 with a scratch project, one program per choice.

| # | Mist behaviour | C# behaviour followed | Requirement |
|---|----------------|-----------------------|-------------|
| C1 | The qualifier goes between the return type and the name: `int IA<1>.Size()`. | `int IA<Const_1>.Size()` explicit implementation syntax. | 1.1, 1.2 |
| C2 | Methods and properties may be qualified; constructors, fields, indexers and operators have no qualified form. | Explicit implementation exists for interface methods, properties, indexers and events. Mist abstracts declare methods, properties and indexers, and the qualified indexer is left out of scope. | 1.5 |
| C3 | A qualified member names a closing the type itself lists, in its base list or a `with` block. A closing reached only through a base class is refused (`MIST0634`). | CS0540: "containing type does not implement interface" when the interface is only the base class's. | 2.1, 2.2 |
| C4 | The named abstract must declare the slot itself; a slot it inherits from a parent abstract is refused (`MIST0635`). | CS0539: "member in explicit interface declaration is not a member of interface" when the member belongs to a base interface. | 2.4 |
| C5 | No access modifier is written; one is refused (`MIST0636`). | CS0106: "The modifier 'public' is not valid for this item". | 4.1, 4.2 |
| C6 | A qualified property must implement each accessor its slot declares and may not add one (`MIST0635` for an extra accessor). | CS0535 for a missing accessor, CS0550 for an extra one. An explicit auto-property is allowed. | 3.3, 3.4 |
| C7 | Two qualified members filling one closing's slot are refused (`MIST0637`). | CS0111 / CS8646: the member is explicitly implemented more than once. | 6.5 |
| C8 | A qualified member is not found by name on the type, inside or outside its body. | CS0103 / CS1061: an explicit implementation is not callable by its simple name. | 5.2 |
| C9 | A plain member beside a qualified member of the same signature: the qualified member answers its closing, the plain member answers every other closing and every call by name. | The explicit implementation wins for its interface; the public member is the implicit implementation of the rest. | 6.1, 7.2 |
| C10 | A plain member inherited from a base class and a qualified member in the derived type: the qualified member answers its closing, the inherited member answers the others. | With `Base.Name` and `IG<int>.Name` in the derived class, a call through `IG<string>` reaches `Base.Name`. | 6.2 |
| C11 | A qualified member on a base class still answers its closing for a derived type that does not restate it. | Interface mapping finds the base class's explicit implementation. | 5.4 |
| C12 | Two qualified members of the same name for different closings, or a qualified member and a plain member of the same signature, are not duplicate declarations. | Explicit implementations live in the interface's declaration space, not the class's. | 5.3 |

## The principle: no lens

C# explicit implementation gives "lens" behaviour: an explicitly implemented member is reachable only
through the interface, so what a call does depends on the static type the value is held as. Mist's
abstract-type-unification Requirement 15 is the Rust-style no-lens rule: a member that answers a value's
type answers a call on that type directly, and a call means the same through any reference that reaches
the same answer. Where the two disagree, **the no-lens rule wins**. (Coordinator, 2026-12-09, on the
owner's rulings below: "Where C# explicit implementation gives lens behaviour, reachable only through the
interface, Mist's Rust-style no-lens rule (abstract-type-unification Requirement 15) wins.")

This principle is the source of every choice about a call on the type, as opposed to a call through a
closing, and it is applied to each case below in the same way: a call on the type is allowed exactly
when one thing answers the name there, and refused as ambiguous otherwise.

| Case | Behaviour | Requirement |
|------|-----------|-------------|
| One closing answered by a Qualified_Member | The call on the type runs it, where C# would refuse it (CS1061). Owner ruling 1. | 7.4 |
| Two closings, a Qualified_Member and a default | Refused, `MIST0638`. Owner ruling 2. | 7.5 |
| Two closings, a Qualified_Member and a `with` mapping | Refused, `MIST0638`: the mapping answers its closing as a Qualified_Member does. Applied from ruling 2 and the coordinator's reading ("qualified members, defaults, or a mix"). | 7.3, 7.9 |
| A default reached through two closings of an abstract the type qualifies a slot of | Refused on the type, `MIST0638`; through each closing the default calls that closing's own Answer to the other slots. This is abstract-type-unification 15.7, and the emission keeps each closing's default reachable through that closing (16.8). | 7.10, 8.4 |
| A plain member answering the name | Ordinary lookup runs it; it is the one thing that answers the name on the type. | 7.2 |

## Choices ruled by the owner

Two behaviours that show in a program's output have no C# counterpart, because C# has no call on the
class that an explicit implementation answers. Both were asked on 2026-12-09.

1. **A call on the type that only a qualified member answers runs it.** Asked with
   `class C : IA<1> { int IA<1>.Size() { return 17; } }` and `new C().Size()`. The answer: "Yes, if
   unambiguous". The call prints `17` (Requirement 7.4). C# would refuse the call (CS1061).
2. **A call on the type that two closings answer is refused.** Asked with e3,
   `class C : IA<1>, IA<2>` with only `int IA<1>.Size()` and the default `N * 10`. The answer:
   "Refused. Through `IA<1>` the program prints 17 and through `IA<2>` it prints 20, as e3 requires.
   `new C().Size()` on the class itself is refused as ambiguous, because two closings answer `Size()`:
   IA<1> through the qualified member and IA<2> through the default. A call on the type is allowed only
   when exactly one thing answers the name. Use the same diagnostic as the ambiguous-default call of
   abstract-type-unification 15.7; if main has none yet, see the numbering rule in the brief." Main had
   no such diagnostic, so `MIST0638` was minted for it (Requirements 7.3, 7.5, 7.6).

## Architecture

### Grammar

```
rule ClosingQualifier = abstractName:IDENTIFIER abstractTypeArgs:TypeArgumentList? DOT;
```

`closing:ClosingQualifier?` precedes `name:IDENTIFIER` in `MethodDeclaration` and in both
`PropertyDeclaration` forms. The qualifier is a name with optional type arguments rather than a
`TypeReference`, because a `TypeReference` reads `IA<1>.Size` as a nested type `Size` of `IA<1>`.
Type arguments go through `TypeArgumentList`, so literal dependent values (`IA<1>`) are accepted where
closings already accept them.

### Program model

- `Method.ImplementedClosing` and `Property.ImplementedClosing` hold the resolved closing, or `null` for
  every other member.
- `QualifiedMembers.Closing` resolves the qualifier in the declaring type's scope: the bare name for a
  non-generic abstract, or the arity name with resolved type arguments, interned as a constructed type.
  An unresolved name reports the ordinary unresolved-type diagnostic and yields an error type.
- `QualifiedMembers.Admit` reports `MIST0636` for each access, `static`, `sealed` or `intrinsic`
  modifier and returns the modifiers with those cleared and the accessibility private. Private keeps
  the member out of every visibility rule that would otherwise apply to it.
- `TypeMemberLookup` adds no qualified member to the type's name scope (Requirement 5.2).
- `DeclarationShapeAnalyzer` leaves qualified members out of its duplicate-signature grouping
  (Requirement 5.3).

### Slot answering

`QualifiedAnswers` is the one place that decides what a Qualified_Member answers.

- `Method` and `Property` take the receiver, one closing and one slot. They walk the receiver's class
  chain, nearest first, and return the first qualified member whose qualifier, substituted along the
  chain, is that closing, and whose signature answers the slot (`SlotSignatures.Answers`, or for a
  property the type and accessors).
- `ConformanceAnswers.Method` and `ConformanceAnswers.Property` ask `QualifiedAnswers` first when the
  caller passes the closing and the conforming type. A qualified answer wins over a plain member, an
  inherited member and the default (Requirements 6.1 to 6.3).
- Every rule that judges conformance per closing passes the closing: `ConformanceAnalyzer`,
  `SlotFillers`, `PurityInference`, `ContextCalls` and `RefinementContracts`. They walk
  `ConformanceAnalyzer.ReachedTypes`, which yields each reached closing with its abstract and
  substitution.
- `QualifiedAnswers.Claims` tells `ConformanceAnalyzer` that a slot is already claimed by a qualified
  member that was refused with `MIST0635` or whose qualifier did not resolve, so the slot is not also
  reported unfilled (Requirement 9.7).

### Calls on the type

`QualifiedAnswers.Call(receiver, member)` applies when lookup on a concrete type resolves to a slot of an
abstract: a method or property the abstract declares, which is what lookup finds when no plain member
answers. It applies only where the receiver or a base class of it qualifies some slot of that abstract,
so programs without qualified members are judged exactly as before. It lists, for each Conformed_Closing
of that abstract the receiver's class chain reaches through base lists and `with` blocks, that closing's
Answer: the Qualified_Member, else the member the closing's `with` mapping names, else, for a method, the
slot's default. `QualifiedAnswers.At` gives the same Answer for one closing.

- One Answer: the backend writes the call to the qualified member (Requirement 7.4).
  A receiver typed by a type parameter is answered by the class that bounds it (generic-constraints
  Requirement 6.3), unless another bound reaches the abstract itself, through which C# then dispatches.
- More than one: `QualifiedMemberAnalyzer` reports `MIST0638` at the call, method group, property access
  or property reference (Requirements 7.3, 7.5, 7.7 to 7.10).

### Refusals

`QualifiedMemberAnalyzer` (`qualified-member-checking`) runs after `NativeSlotAnalyzer` and, for each
qualified member of each type:

1. `MIST0634` if the declaring type is not a class or struct, or the closing is none of the closings the
   type lists in its base list or its `with` blocks (and their parents).
2. `MIST0635` if the named abstract declares no instance slot of that name the member answers.
3. `MIST0637` if another qualified member, or a `with` mapping of the same conformance, fills the same
   slot of the same closing.

A `with` mapping of a different slot of the same closing is left alone (Requirement 6.6).

### Emission

A C# explicit implementation is reachable only through the interface. Calling it from a call on the type
would need a cast, and a cast of a struct receiver boxes it, so a mutation the member makes would be
lost. The backend therefore writes each Qualified_Member twice:

```csharp
public int __Size_Both0() { return 17; }

int W.IA<Const_1>.Size() => this.__Size_Both0();
```

- The hidden name is `__{name}_{declaring type}{index}`, where index counts that type's qualified
  members of the same kind. It follows the backend's other generated `__` names (`__default_`,
  `__OwnedBacking_`).
- A qualified property's forwarder declares the accessors its slot declares, each forwarding to the
  hidden property.
- A call or property access on the type that `QualifiedAnswers.Call` resolves to one Qualified_Member is
  written to the hidden name, keeping the receiver as it is. A struct's mutation is seen afterwards.
- `DefaultMemberDuplication` does not restate a default whose slot a Qualified_Member fills, whether
  the type declares it or a base class does (found along `ConformanceAnalyzer.ReceiverChain`). Each other
  closing reaches the default through the C# default interface method (Requirement 8.3). For a derived
  type re-listing the closing, C# interface re-implementation then maps the slot to the base class's
  explicit implementation.
- Where `QualifiedAnswers.Splits` holds, because the type reaches an abstract at more than one closing
  (base list or `with` block) and qualifies a slot of it, `DefaultMemberDuplication` restates none of
  that abstract's defaults (Requirement 8.4). A restated `Twice` calling `Name()` could call only one
  closing's `Name`, and as a public member it would be the implicit implementation of every closing.
  The C# default interface method calls `Name()` through the closing it runs for, which reaches the
  forwarder, the `with` mapping's explicit implementation or the default. `Call` refuses every call on
  the type of such a default, so no emitted call needs a restated member.
- A default of another abstract can still be restated and reach one closing of a split abstract, as
  `IChild : IG<int>` does in `class C : IChild, IG<string>`. While `TypeEmitter` restates it,
  `QualifiedCall.Restating` records the type and the closing the default was reached through. A call on
  `this`, explicit or implicit, of a slot of the split abstract is then answered at the closing that
  default reaches (`QualifiedAnswers.At`): a Qualified_Member by its hidden name, a `with` mapping by
  the member it names (below), and anything else through a cast of `this` to that closing, which C# dispatches
  (Requirement 8.5). The closing may be reached through a parent abstract in the base list; the type's
  `with` blocks still answer it. A class reaches a mapped method through the cast, which boxes nothing and
  leaves the closing to a subclass that answers it again. A struct reaches it through a private relay with
  the slot's own signature and a generated name (`InheritedDefaultBridges.Relays`), because the mapped
  member's name could bind to one of its overloads, or to a local or parameter of the default. A mapped
  property has no overloads, so a class and a struct both read it by its name on `this`. The cast rides
  the same call-site path as a projected interface's native default (abstract-type-unification 16.7).
- `with` blocks go through `ConformanceEmitter` unchanged (Requirement 8.6).

## Testing

| Test | Tier | Covers |
|------|------|--------|
| `ClosingQualifierParseTests` | 1 | The parse of qualified methods and both property forms, with type arguments and literal values, and the printer round-trip. |
| `QualifiedMemberModifierTests` | 1 | `MIST0636` for each refused modifier, and the modifiers that stay. |
| `QualifiedSlotFillingTests` | 2 | The slot-filling decision: a qualified member fills only its closing, wins over a plain member, leaves other closings to the default, and claims a slot it was refused for. |
| `QualifiedMemberRefusalTests` | 2 | `MIST0634`, `MIST0635`, `MIST0637` through `QualifiedMemberAnalyzer`. |
| `QualifiedCallAmbiguityTests` | 2 | `QualifiedAnswers.Call` and `MIST0638`: one Answer, two Answers, a plain member answering, a `with` mapping counted as an Answer, a default of a qualified abstract reached at two closings. |
| `QualifiedDefaultRestatementTests` | 2 | The backend's decisions for a split abstract: `DefaultMemberDuplication` restates none of its defaults at two closings, restates the unqualified ones at one, and does not restate a slot a base class qualifies for a derived type that re-lists the closing, and `QualifiedCall` answers a restated default's call of a split slot at the closing that default reaches. |

The programs e1 to e7 and the sample are run through the built `mist` binary, outside the test tiers.

## Limits

- A closing written with a value known only at run time or with a refinement (`IA<n>`, `IA<Range>`) is
  out of scope. It belongs to the runtime-dependent-values branch.
- The ambiguity of abstract-type-unification 15.7 for an abstract the type qualifies no slot of is left
  to MIST-2350. `MIST0638` is ready for it.
- An async member that writes its struct runs on a copy where it is called through the abstract, since the
  boxed struct has no storage cell to hand it, so that write is lost. A call of a restated default on the
  struct itself keeps the write where the call has storage to lend: a local, a class's field, a static
  field, an array element, or a field of one of these (MIST-3764). On a field or an element that includes a
  member that stores a value it awaits in the struct or in one of its fields, properties, indexers or flags,
  that uses an indexer or a slice at an index it awaits, that exchanges a field with an element at such an
  index, or that calls a method of the struct or a default it inherits with an argument it awaits, even one
  that also takes a `ref` to storage outside the struct: the index and the awaited value are taken first.
  Where the member does one of the following, the call on a field or an element is refused with `MIST0626`:
  - it passes `this` or a part of the struct by `ref` or `readonly ref` to a call or a constructor one of
    whose arguments awaits, or passes `this` by `ref` to a member that awaits;
  - it stores a value it awaits in a property or an indexer whose accessor awaits, or uses such an indexer
    at an index it awaits;
  - it calls, with an argument it awaits, a method of the struct that returns by `ref` or that reads a value
    parameter from its arguments (`int[N] data`), or that takes by `ref` what another `ref`-returning member
    returns.

  Awaiting into a local first compiles, except where `this` is passed by `ref` to a member that awaits. A
  call has no storage to lend on a parameter, on a pattern variable, on `this` or a field of `this` in a
  synchronous member of a struct, or through a generic bound. There the member runs on a copy and its write
  is lost, except that a call on the struct itself is refused with `MIST0626` where the member is qualified,
  or where a synchronous default uses the result of a member Mist made async for the tasks it awaits.
- In a restated default on a struct (Requirement 8.5), a slot whose Answer is neither qualified nor mapped
  is called through a cast of `this` to the closing, which boxes the struct. A mutation that call makes
  is lost, as it is for a projected interface's native default (abstract-type-unification 16.7). A
  Qualified_Member or a `with` mapping's member is called without boxing.
- On main, a restated default that reads a dependent value (`N * 10`) emits an unbound `TN` and fails
  in Roslyn. This bug predates this feature (MIST-2350's area). A Qualified_Member avoids it, because
  the slot it fills is not restated (Requirement 8.3).
- Qualified indexers are not supported (C2).
