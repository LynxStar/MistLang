# Requirements Document

## Introduction

A concrete type can conform to one abstract at more than one closing: by different type arguments
(`IG<int>`, `IG<string>`) or by different literal values of a dependent slot (`IA<1>`, `IA<2>`).
Until this feature, the only way to give each closing its own member was a top-level `with` block per
closing (abstract-type-unification Requirements 19 to 21), mapping a differently named member of the
type to the slot. The backend already emits those mappings as C# explicit interface implementations.

The owner, 2026-12-09: "So the limitation is you can't define IA<1> mapping directly in the concrete
like in C#. This feels like a gap worth lifting separate from RDV". Their example:

```mist
public class Both : IA<1>, IA<2>
{
  int IA<1>.Size() { return 17; }
  int IA<2>.Size() { return 5000; }
}
```

Measured on 2026-12-09 at `529908767` (main), with the CLI built from that revision and run as
`mist run <dir> --quiet`: the program above is refused by the parser, `MIST0123: Unexpected '1'`. The
same two members written with `with Both : IA<1> { SizeOne as Size; }` and
`with Both : IA<2> { SizeTwo as Size; }` print `17` and `5000`.

This feature lets a member written in a concrete type's body, its name qualified by one closing of an
abstract the type conforms to, fill that closing's slot and no other. C# explicit interface
implementation is the model wherever a Mist spec does not say otherwise. `design.md` lists each choice
taken from C#, and the two rulings the owner gave for this feature are recorded where they apply
(Requirement 7).

A closing written with a value known only at run time, or with a refinement (`IA<n>`, `IA<Range>`),
belongs to the runtime-dependent-values specification and is out of scope here.

## Glossary

- **Closing**: one construction of an abstract type, by type arguments or literal dependent values:
  `IG<int>`, `IA<1>`. A non-generic abstract has one closing, itself.
- **Conformed_Closing**: a closing a concrete type conforms to in its own right. These are the closings
  in its base list, the closings those reach through abstract inheritance, and the closings its `with`
  blocks establish together with those they reach.
- **Qualified_Member**: a method or property declared in a class or struct body whose name is preceded
  by a closing and a dot: `int IA<1>.Size() { ... }`, `string IG<int>.Label { get { ... } }`.
- **Plain_Member**: any other member of the type, declared on it or inherited from a base class.
- **Slot**: an instance method or property an abstract type declares, with or without a default body
  (abstract-type-unification glossary).
- **Answer**: what fills a slot at one closing. It is a Qualified_Member, a `with` mapping, a
  Plain_Member, or the slot's default, taken in the order Requirement 6 gives.

## Requirements

### Requirement 1: Syntax

**User Story:** As a Mist developer, I want to write a closing's member in the type's body, so that I
do not need a differently named member and a `with` block for each closing.

#### Acceptance Criteria

1. A method declaration in a class or struct body MAY write a qualifier between its return type and its
   name: the abstract's name, its type argument list if it has one, and a dot. Example:
   `int IA<1>.Size() { return 17; }`. The qualifier is written the way a `with` block writes its
   abstract (abstract-type-unification 19.2), as a simple name with an optional type argument list.
2. A property declaration MAY write the same qualifier between its type and its name, in both of its
   forms: `int IA<1>.Count { get { return 1; } }` and `int IA<1>.Count => 1;`.
3. A type argument in the qualifier is a type (`IG<int>`, `IG<T>` with `T` a type parameter of the
   declaring type) or a literal dependent value (`IA<1>`), as anywhere else a closing is written.
4. A qualified method MAY declare its own type parameters after its name, as the slot does:
   `T IPick<int>.Pick<T>(T value) { ... }`.
5. Constructors, fields, indexers, operators and cast operators have no qualified form. A qualifier
   written before one of them is a parse error.

### Requirement 2: Which closings may be named

**User Story:** As a Mist developer, I want a qualified member refused when it names something the type
does not implement, so that a misspelt closing is not silently ignored.

#### Acceptance Criteria

1. THE closing a Qualified_Member names SHALL be a Conformed_Closing of the declaring type. A closing in
   a `with` block of the type counts. A closing the type reaches only through its base class does not:
   C# requires the implementing class to list the interface itself.
2. IF the qualifier names a closing that is not a Conformed_Closing, or a type that is not an abstract,
   THE Compiler SHALL refuse the member with `MIST0634`. A Qualified_Member declared in an abstract
   type or an extension block is refused the same way, since only a class or struct implements a
   closing.
3. IF the qualifier names nothing that resolves, THE Compiler SHALL report the ordinary unresolved-type
   diagnostic and nothing more.
4. THE abstract the qualifier names SHALL itself declare the slot. A slot an abstract inherits is
   implemented by naming the abstract that declares it, as in C#: with `abstract IChild : IParent`,
   `int IParent.Size()` implements `IParent`'s `Size`, and `int IChild.Size()` is refused with `MIST0635`.

### Requirement 3: Methods and properties

**User Story:** As a Mist developer, I want a qualified member to implement exactly the slot it names,
so that its signature is checked where I wrote it.

#### Acceptance Criteria

1. A qualified method implements the instance method slot of the named closing that has its name, its
   parameter types and passing modes, its type parameters, and its return type, each read through the
   closing's type arguments and slot values, compared exactly as abstract-type-unification 14.5 compares
   a Plain_Member.
2. A qualified property implements the instance property slot of the named closing that has its name
   and its type, read through the closing.
3. A qualified property SHALL implement each accessor its slot declares. A missing accessor is refused
   as for a Plain_Member, with `MIST0188`.
4. A qualified property SHALL NOT declare an accessor its slot does not declare, as C# refuses one
   (CS0550). It is refused with `MIST0635`.
5. IF the named closing declares no slot the member implements by criteria 1 and 2, because no member
   has that name or kind, the signature differs, or the slot is static, THE Compiler SHALL refuse the
   member with `MIST0635`.
6. The slot's promises bind a Qualified_Member as they bind any member that fills a slot:
   `readonly` (`MIST0187`), `pure` and `local` (`MIST0144`), an owed owned return (`MIST0186`), and a
   type parameter constraint the slot does not promise (`MIST0185`).

### Requirement 4: Access and modifiers

**User Story:** As a Mist developer, I want qualified members to take no access modifier, as in C#.

#### Acceptance Criteria

1. A Qualified_Member is written without an access modifier. It is reachable only as Requirement 7
   says, so it has no accessibility of its own to declare.
2. IF a Qualified_Member writes `public`, `private`, `protected` or `internal`, THE Compiler SHALL refuse
   it with `MIST0636`, as C# refuses a modifier on an explicit implementation (CS0106).
3. IF a Qualified_Member writes `static`, `sealed` or `intrinsic`, THE Compiler SHALL refuse it with
   `MIST0636`. A qualified member implements an instance slot (Requirement 3.5), so it cannot be static.
   It is not reached by name, so `sealed` closes nothing. It has a Mist body, so it is not intrinsic.
4. Every other modifier a method or property may carry, such as `async`, `pure`, `readonly` or `local`,
   keeps its ordinary meaning on a Qualified_Member.

### Requirement 5: A qualified member fills only its closing

**User Story:** As a Mist developer, I want a qualified member to answer for one closing only, so that
each closing can behave differently.

#### Acceptance Criteria

1. A Qualified_Member fills the slot it implements at the closing it names, and at no other closing.
2. A Qualified_Member is not a member of the type's name scope. Name lookup on the type, inside or
   outside its body, does not find it. A call on the type reaches it only as Requirement 7.3 says.
3. A Qualified_Member is not a Plain_Member for any other rule. It does not fill a slot of any other
   closing. Two Qualified_Members of the same name for different closings are not duplicate
   declarations. A Qualified_Member does not redeclare a base class's member of the same name and
   signature, so `MIST0177` does not apply.
4. A Qualified_Member declared on a base class is part of the derived type's answer at that closing,
   as a C# explicit implementation is part of the interface mapping of a class deriving from it.

### Requirement 6: How it combines with the other answers

**User Story:** As a Mist developer, I want to know which member answers a closing when several could.

#### Acceptance Criteria

1. At one closing, a Qualified_Member that implements the slot fills it, and a Plain_Member of the same
   name and signature does not. A Plain_Member still fills the same slot at every other closing, as
   abstract-type-unification 14.9 says. C# explicit implementation does the same: an explicit
   implementation takes the interface's slot ahead of a public member that would otherwise implement
   it implicitly.
2. This holds whether the Plain_Member is declared on the type or inherited from a base class
   (abstract-type-unification 14.9).
3. A slot's default fills the slot at a closing only where neither a Qualified_Member, a `with`
   mapping nor a Plain_Member fills it there (abstract-type-unification 14.9). A Qualified_Member at one
   closing therefore leaves the default filling the other closings where nothing else does.
4. IF a Qualified_Member and a `with` mapping both fill one closing's slot, THE Compiler SHALL refuse
   the program with `MIST0637`, reported at the Qualified_Member.
5. IF two Qualified_Members fill the same closing's slot, THE Compiler SHALL refuse the second with
   `MIST0637`, as C# refuses a second explicit implementation of one member (CS8646).
6. A `with` mapping of a different slot of the same closing is unaffected: each fills its own slot.

### Requirement 7: Calls

**User Story:** As a Mist developer, I want a call to reach the member that answers for the closing I
call through.

#### Acceptance Criteria

1. A call of a slot through a value held as a closing (`IA<1> one = new Both(); one.Size()`) SHALL run
   that closing's Answer. Where that Answer is a Qualified_Member, the call runs it.
2. A call by name on the type itself, whether the receiver is typed as the type, as a class deriving
   from it, or is `this`, explicit or implicit, SHALL run the Plain_Member where one answers the name.
   This is ordinary lookup (Requirement 5.2), and C# behaves the same way.
3. Otherwise, where the call reaches a slot of an abstract and the type, or a base class of it, fills
   any slot of that abstract with a Qualified_Member at some closing, THE Compiler SHALL count the
   Answers to the called slot over every Conformed_Closing of that abstract the type reaches, through
   its base list or its `with` blocks, and those of its base classes. Each closing's Answer is its
   Qualified_Member, or else the member its `with` mapping names, or else the slot's default. IF
   exactly one Answer exists, the call SHALL run it. IF more than one exists, THE Compiler SHALL refuse
   the call as ambiguous with `MIST0638`, because it names no closing. A `with` mapping and a default
   count as Answers as a Qualified_Member does. (Ruled by the owner, 2026-12-09: "A call on the type is
   allowed only when exactly one thing answers the name." The coordinator's reading of that ruling,
   2026-12-09: when two or more closings answer the name, "qualified members, defaults, or a mix", the
   call on the type is refused.)
4. With `class C : IA<1> { int IA<1>.Size() { return 17; } }`, `new C().Size()` prints `17`, whether or
   not `IA` has a default `Size()`. The default fills no slot here (criterion 6.3), so the
   Qualified_Member is the only Answer. (Ruled by the owner, 2026-12-09: "Yes, if unambiguous".)
5. With `class C : IA<1>, IA<2> { int IA<1>.Size() { return 17; } }`, where `IA<N:int>` has the default
   `int Size() { return N * 10; }`, a call through `IA<1>` prints `17` and through `IA<2>` prints `20`,
   and `new C().Size()` is refused with `MIST0638`. Two closings answer `Size()`: `IA<1>` through the
   Qualified_Member and `IA<2>` through the default. (Ruled by the owner, 2026-12-09: "Refused. ...
   `new C().Size()` on the class itself is refused as ambiguous, because two closings answer `Size()`:
   IA<1> through the qualified member and IA<2> through the default.")
6. `MIST0638` is the diagnostic abstract-type-unification 15.7 calls for when a type reaches one
   default through more than one closing. This feature reports it only where criterion 3 applies,
   that is where the type qualifies some slot of the abstract. The 15.7 case for an abstract the type
   qualifies nothing of is left to the task that implements 15.7 (MIST-2350), which reuses the same
   diagnostic.
7. A method group taken from the type (`var f = c.Size;`) follows criteria 2 and 3 as a call does.
8. A property read or written by name on the type (`c.Count`, `c.Count = 3`) follows criteria 2 and 3
   as a call does, with a Qualified_Member property as the Answer at its closing. A property slot has
   no default, so its Answers are the Qualified_Members and the `with` mappings.
9. With `class C : IA<1> { int IA<1>.Size() { return 17; } public int Two() { return 5000; } }` and
   `with C : IA<2> { Two as Size; }`, a call through `IA<1>` prints `17` and through `IA<2>` prints
   `5000`, and `new C().Size()` is refused with `MIST0638`: `IA<1>` answers through the
   Qualified_Member and `IA<2>` through the `with` mapping.
10. With `abstract IG<T> { string Name() { return "default"; } string Twice() { return Name() + Name(); } }`
    and `class C : IG<int>, IG<string> { string IG<int>.Name() { return "int"; } }`, a call of
    `Twice()` through `IG<int>` prints `intint` and through `IG<string>` prints `defaultdefault`: a
    default's call of another slot of its abstract runs that closing's Answer. `new C().Twice()` is
    refused with `MIST0638`, because each closing's default answers it.

### Requirement 8: Emission

**User Story:** As a compiler maintainer, I want qualified members to emit as C# explicit interface
implementations, so that C# dispatch per closing is what runs.

#### Acceptance Criteria

1. THE Emitter SHALL emit a Qualified_Member's body as a public member of the type under a generated
   name, `__Size_Both0` (the member's name, the declaring type's name and the member's index among that
   type's Qualified_Members of its kind), and SHALL emit a C# explicit interface
   implementation of the closing, spelled as the emitter spells that closing elsewhere, that forwards
   to it: `int W.IA<Const_1>.Size() => this.__Size_Both0();`. A qualified property's forwarder has
   the accessors its slot declares.
2. THE Emitter SHALL write a call or property access that Requirement 7.3 or 7.8 runs on the type
   under that hidden name: `c.__Size_Both0()`. A cast to the closing would box a struct receiver, so a
   mutation the member makes would be lost; the hidden name keeps the receiver as it is.
3. WHERE a Qualified_Member fills a slot at any closing, THE Emitter SHALL NOT restate that slot's
   default as a public member of the type (abstract-type-unification 16.2). A restated public member
   would be the C# implicit implementation of every closing the type lists, so it would hide each
   closing's own default. Each closing the default fills reaches it through the C# default interface
   method. This keeps abstract-type-unification 16.8's requirement that every closing's default stays
   reachable through that closing. A Qualified_Member a base class declares counts as well: a derived type
   that lists the closing again (`class D : B, IG<int>`) does not restate the slot's default, since the
   restatement would be the implicit implementation of the re-listed closing and hide the base's
   Qualified_Member through it (Requirement 5.4).
4. WHERE the type reaches an abstract at more than one Conformed_Closing and fills a slot of it with a
   Qualified_Member at one of them, THE Emitter SHALL NOT restate any of that abstract's defaults. One
   restated public member would be the C# implicit implementation of every closing, and its body could
   call only one closing's Answer to another slot, where each closing must call its own (criterion 7.10).
   Each closing reaches each default through the C# default interface method, whose calls of the
   abstract's slots dispatch through that closing. Criterion 7.3 refuses every call of such a default on
   the type, so no call needs the restated member.
5. WHERE the Emitter restates a default of another abstract that reaches one closing of an abstract
   criterion 4 applies to (`abstract IChild : IG<int>`, with `class C : IChild, IG<string>`), a call on
   `this` in the restated body of a slot of that abstract SHALL run the Answer at the closing the default
   reaches: the Qualified_Member under its hidden name, the member a `with` mapping names, or otherwise
   the slot through a cast of `this` to that closing, so that C# dispatches it there.
6. `with` blocks emit as before (abstract-type-unification Requirement 21). A program that uses only
   `with` blocks emits and runs unchanged.

### Requirement 9: Diagnostics

**User Story:** As a Mist developer, I want each refusal to name what is wrong.

#### Acceptance Criteria

1. `MIST0634` (Qualified member's closing not conformed): the qualifier names a closing the declaring
   type does not conform to, or the declaring type is not a class or struct (Requirement 2.1, 2.2).
2. `MIST0635` (Qualified member implements no slot): the named abstract declares no slot that the member
   implements (Requirements 2.4, 3.4, 3.5).
3. `MIST0636` (Modifier on a qualified member): an access, `static`, `sealed` or `intrinsic` modifier
   on a Qualified_Member (Requirement 4.2, 4.3).
4. `MIST0637` (Slot filled twice at one closing): two Qualified_Members, or a Qualified_Member and a
   `with` mapping, fill one closing's slot (Requirements 6.4, 6.5).
5. `MIST0638` (Call ambiguous across closings): a call on the type that more than one closing answers
   (Requirement 7.3).
6. Each number is allocated by diagnostics Requirement 1.4, "the lowest unused value above every Number
   ever issued, including Tombstones", counted over `main` and `runtime-dependent-values` so the two lines
   never collide when they merge. On 2026-12-09 main had issued up to `MIST0628` and had no tombstones,
   `runtime-dependent-values` had issued up to `MIST0630`, and MIST-2279, in flight on that branch, holds
   `MIST0631` to `MIST0633` (coordinator correction, 2026-12-09). This feature therefore takes `MIST0634`
   to `MIST0638`.
7. Each refusal is one diagnostic. A member refused by `MIST0635`, or whose qualifier does not
   resolve (Requirement 2.3), fills no slot, and the slot of that name at the closing it names is not
   also reported unfilled. A member refused by `MIST0634` names no Conformed_Closing, so it claims no
   slot: a Conformed_Closing that nothing else fills is still reported unfilled, because it is.

### Requirement 10: Sample and book

#### Acceptance Criteria

1. `samples/ExplicitClosingImplementations` demonstrates criteria 7.1 to 7.5 (all but the refusals), and
   6.1 and 6.3. It is banked in `samples/AllFeaturesV2` as `samples/AGENTS.md` describes, with V2-ONLY
   provenance and zero diagnostics.
2. The Abstract Types chapter of the book gains a section, "Implementing one closing", with compiled
   snippets.
