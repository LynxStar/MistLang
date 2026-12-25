# Requirements Document

> **Amended** by [`purity`](../purity/requirements.md) Requirement 11 (2026-09-26): a readonly context may change what it owns -- write a field or index of, or call a setter of, what it created -- and may call a `local` member on an instance it owns, which base rules 6, 7 and 9 below do not yet say. That spec also defines `local` and `pure`, and makes every pure member readonly.

## Introduction

This document specifies the requirements for adding readonly contexts to the Mist programming language. The readonly feature prevents mutation after object creation by restricting what operations are permitted within a readonly context. Within a readonly context, code may only interact with other readonly-qualified sites. Members, types, constructors, parameters, and arbitrary blocks can be marked or inferred as readonly, creating a transitive safety guarantee that prevents post-construction mutation.

This differs from C# `readonly` (which only prevents field reassignment) by extending the concept into a full contextual restriction: readonly code cannot call non-readonly code, cannot assign to non-readonly fields, and cannot invoke non-readonly setters. The system also includes readonly parameters (allowing non-readonly methods to safely accept readonly types) and generic constraints (`where T : readonly`, `where T : mutable`) for expressing mutability requirements on type parameters. The design is inspired by Haskell's purity concept but is less strict — local allocation of readonly types is permitted.

## Glossary

- **Readonly_Context**: A lexical region in which only readonly-qualified operations are permitted. Assigning to any field, calling non-readonly methods, calling non-readonly property getters, and calling any property setter is prohibited within a readonly context. Reading fields is always permitted (fields are just data). Specific contexts (constructors, property setters) may layer exceptions on top of these base rules.
- **Readonly_Member**: A field, property, method, or constructor explicitly annotated with the `readonly` modifier. The member's body executes within a readonly context.
- **Readonly_Type**: A type (class, struct, interface, or trait) annotated with the `readonly` modifier. All members of a readonly type are implicitly readonly.
- **Readonly_Block**: An explicit `readonly { ... }` statement that introduces a readonly context within any block, including constructors.
- **Readonly_Inference_Engine**: The compiler component that performs local analysis to determine which members implicitly satisfy readonly constraints.
- **Readonly_Site**: Any location (field, property, method, constructor, block) that is either explicitly marked readonly or inferred to be readonly.
- **Constructor_Privilege**: The special permission granted to constructors allowing assignment to readonly fields and invocation of readonly property setters on `this`, which is not available in other readonly contexts.
- **Backing_Field_Exemption**: The special rule allowing the `field` keyword inside a readonly property setter body to be assigned, enabling constructors to write through the setter.
- **Parser**: The Storm-generated parser that reads Mist source and produces a concrete syntax tree.
- **Semantic_Model**: The internal representation of resolved types, symbols, and their relationships after semantic analysis.
- **CSharp_Emitter**: The backend that translates the Mist semantic model into C# source code.
- **Type_Checker**: The component that validates type correctness and enforces semantic rules.
- **Readonly_Analyzer**: The analysis pass that enforces readonly context restrictions and reports violations.
- **Readonly_Variable**: A parameter or local written `readonly`.
- **Readonly_Value**: What a Readonly_Variable holds, or anything reached from it, where something could change it (Requirement 22).
- **Readonly_Parameter**: A method parameter annotated with `readonly` that prohibits mutation of the argument within the method body.
- **Mutable_Constraint**: A generic type constraint (`where T : mutable`) requiring the type argument to be a mutable type.
- **Readonly_Constraint**: A generic type constraint (`where T : readonly`) requiring the type argument to be a readonly type.

## Requirements

### Requirement 1: Readonly Modifier Parsing

**User Story:** As a language developer, I want the parser to recognize the `readonly` modifier on members and types, so that developers can explicitly mark declarations as readonly.

#### Acceptance Criteria

1. WHEN the `readonly` keyword precedes a field declaration, THE Parser SHALL produce a FieldDeclaration node with a Readonly modifier attached.
2. WHEN the `readonly` keyword precedes a property declaration, THE Parser SHALL produce a PropertyDeclaration node with a Readonly modifier attached.
3. WHEN the `readonly` keyword precedes a method declaration, THE Parser SHALL produce a MethodDeclaration node with a Readonly modifier attached.
4. WHEN the `readonly` keyword precedes a constructor declaration, THE Parser SHALL produce a ConstructorDeclaration node with a Readonly modifier attached.
5. WHEN the `readonly` keyword precedes a class declaration, THE Parser SHALL produce a ClassDeclaration node with a Readonly modifier attached.
6. WHEN the `readonly` keyword precedes a struct declaration, THE Parser SHALL produce a StructDeclaration node with a Readonly modifier attached.
7. WHEN the `readonly` keyword precedes an interface declaration, THE Parser SHALL produce an InterfaceDeclaration node with a Readonly modifier attached.
8. WHEN the `readonly` keyword precedes a trait declaration, THE Parser SHALL produce a TraitDeclaration node with a Readonly modifier attached.
9. WHEN the `readonly` keyword precedes an indexer declaration, THE Parser SHALL produce an IndexerDeclaration node with a Readonly modifier attached.
10. WHEN the `readonly` modifier is combined with other modifiers such as `public`, `private`, or `static`, THE Parser SHALL accept the combination and attach all modifiers to the declaration node.

### Requirement 2: Readonly Block Parsing

**User Story:** As a language developer, I want the parser to recognize `readonly { ... }` blocks as statements, so that developers can introduce readonly contexts at arbitrary points in code.

#### Acceptance Criteria

1. WHEN a statement begins with `readonly` followed by a block (`{ ... }`), THE Parser SHALL produce a ReadonlyBlockStatement node containing the enclosed statements.
2. WHEN a readonly block appears inside a method body, THE Parser SHALL accept it as a valid statement.
3. WHEN a readonly block appears inside a constructor body, THE Parser SHALL accept it as a valid statement.
4. WHEN a readonly block is nested inside another readonly block, THE Parser SHALL accept it without error.

### Requirement 3: Keyword Registration

**User Story:** As a language developer, I want `readonly` and `mutable` to be reserved keywords, so that the lexer correctly tokenizes them and they cannot be used as identifiers.

#### Acceptance Criteria

1. THE Parser SHALL recognize `readonly` as a reserved keyword token.
2. THE Parser SHALL recognize `mutable` as a reserved keyword token.
3. WHEN `readonly` appears in identifier position, THE Parser SHALL report a syntax error.
4. WHEN `mutable` appears in identifier position, THE Parser SHALL report a syntax error.

### Requirement 4: Readonly Field Semantics

**User Story:** As a Mist developer, I want readonly fields to be immutable after construction, so that I can guarantee fields are not modified after the object is created.

#### Acceptance Criteria

1. WHEN a field is marked `readonly`, THE Type_Checker SHALL prohibit assignment to that field outside of a constructor of the declaring type.
2. WHEN a constructor of the declaring type assigns to a readonly field, THE Type_Checker SHALL accept the assignment without error.
3. WHEN code within a readonly block inside a constructor attempts to assign to a readonly field, THE Readonly_Analyzer SHALL report an error (readonly blocks remove constructor privilege).
4. IF code outside a constructor assigns to a readonly field, THEN THE Type_Checker SHALL report an error indicating the field is readonly.

### Requirement 5: Readonly Property Semantics

**User Story:** As a Mist developer, I want readonly properties to restrict setter access to constructors, so that property values are immutable after construction.

#### Acceptance Criteria

1. WHEN a property is marked `readonly`, THE Type_Checker SHALL prohibit calling its setter outside of a constructor of the declaring type.
2. WHEN a constructor of the declaring type calls a readonly property setter, THE Type_Checker SHALL accept the call without error.
3. WHEN a readonly property has a setter body, THE Readonly_Analyzer SHALL enforce readonly context base rules (Requirement 11) on the setter body, plus the backing field exemption (exception 12).
4. WHEN a readonly property setter body uses `field = value`, THE Readonly_Analyzer SHALL permit the assignment (backing field exemption, exception 12 in Requirement 11).
5. WHEN a readonly property has a getter body, THE Readonly_Analyzer SHALL enforce readonly context base rules (Requirement 11) on the getter body with no additional exceptions.
6. WHEN a readonly property has an auto-getter (`get;`), THE Semantic_Model SHALL treat the getter as implicitly readonly.

### Requirement 6: Readonly Indexer Semantics

**User Story:** As a Mist developer, I want readonly indexers to restrict setter access to constructors and enforce readonly context rules on their bodies, so that indexed access respects immutability guarantees.

#### Acceptance Criteria

1. WHEN an indexer is marked `readonly`, THE Type_Checker SHALL prohibit calling its setter outside of a constructor of the declaring type.
2. WHEN a constructor of the declaring type calls a readonly indexer setter, THE Type_Checker SHALL accept the call without error.
3. WHEN a readonly indexer has a getter body, THE Readonly_Analyzer SHALL enforce readonly context base rules (Requirement 11) on the getter body with no additional exceptions.
4. WHEN a readonly indexer has a setter body, THE Readonly_Analyzer SHALL enforce readonly context base rules (Requirement 11) on the setter body with no additional exceptions (indexers have no backing field, so no backing field exemption applies).
5. WHILE in a readonly context, THE Readonly_Analyzer SHALL prohibit calling a non-readonly indexer getter.
6. WHILE in a readonly context, THE Readonly_Analyzer SHALL prohibit calling any indexer setter (unless constructor privilege applies to the declaring type's own indexer setters).

### Requirement 7: Readonly Method Semantics

**User Story:** As a Mist developer, I want to mark methods as readonly, so that I can guarantee they do not mutate state.

#### Acceptance Criteria

1. WHEN a method is marked `readonly`, THE Readonly_Analyzer SHALL enforce that the method body operates within a readonly context (subject to the base readonly context rules defined in Requirement 11).
2. A readonly method body SHALL NOT receive any special exceptions beyond the base readonly context rules.

### Requirement 8: Readonly Type Semantics

**User Story:** As a Mist developer, I want to mark an entire type as readonly, so that all members are automatically readonly and the type guarantees immutability.

#### Acceptance Criteria

1. WHEN a type is marked `readonly`, THE Semantic_Model SHALL treat all members of that type as implicitly readonly.
2. WHEN a type is marked `readonly`, THE Readonly_Analyzer SHALL enforce readonly context restrictions on the constructor body (the constructor itself is readonly, subject to base rules in Requirement 11 plus constructor privilege exception 11).
3. WHEN a readonly type constructor calls a static method that is not readonly, THE Readonly_Analyzer SHALL report an error (per base rule 7).
4. WHEN a readonly type constructor accesses a non-readonly getter or method on a parameter, THE Readonly_Analyzer SHALL report an error (per base rules 7 and 8).
5. WHEN a readonly type constructor calls a readonly method on a parameter, THE Readonly_Analyzer SHALL accept the call without error (per base rule 2).

### Requirement 9: Readonly Block Semantics

**User Story:** As a Mist developer, I want to declare arbitrary readonly blocks within code, so that I can enforce immutability guarantees on specific regions.

#### Acceptance Criteria

1. WHEN code is inside a `readonly { ... }` block, THE Readonly_Analyzer SHALL enforce the base readonly context rules (Requirement 11) on all statements within the block.
2. WHEN a readonly block appears inside a constructor, THE Readonly_Analyzer SHALL apply exception 13 (Requirement 11): constructor privilege is removed and base rules apply without exception.
3. WHEN a readonly block appears outside a constructor (e.g., in a regular method), THE Readonly_Analyzer SHALL enforce the base readonly context rules with no additional exceptions.

### Requirement 10: Readonly Inference

**User Story:** As a Mist developer, I want the compiler to infer readonly status for members that naturally satisfy readonly constraints, so that I do not need to annotate everything manually.

#### Acceptance Criteria

1. THE Readonly_Inference_Engine SHALL determine readonly status by examining only the immediate operations within a member's body (local analysis). Each member proves its own readonly status independently.
2. THE Readonly_Inference_Engine SHALL classify literal expressions as implicitly readonly.
3. THE Readonly_Inference_Engine SHALL classify field access expressions (reading a field) as implicitly readonly.
4. THE Readonly_Inference_Engine SHALL classify auto-getter property access as implicitly readonly.
5. THE Readonly_Inference_Engine SHALL classify a block as implicitly readonly when all operations within the block access only readonly sites.
6. THE Readonly_Inference_Engine SHALL classify a method as implicitly readonly when its body only accesses readonly sites (explicit or inferred).
7. THE Readonly_Inference_Engine SHALL classify a constructor as implicitly readonly when it only assigns to its own fields and does not call any external non-readonly members.
8. WHEN a method calls another method, THE Readonly_Inference_Engine SHALL only verify that the called method is readonly; it SHALL NOT traverse into the called method's body.

### Requirement 11: Readonly Context Base Rules

**User Story:** As a Mist developer, I want a single unified set of rules governing what is permitted within any readonly context, so that I can reason about immutability guarantees consistently regardless of whether the context is a method, getter, setter, constructor, or explicit readonly block.

#### Acceptance Criteria

**Permitted operations (base rules):**

1. WHILE in a readonly context, THE Readonly_Analyzer SHALL permit reading any field (fields are always safe to read as they are just data).
2. WHILE in a readonly context, THE Readonly_Analyzer SHALL permit calling readonly methods (explicit or inferred).
3. WHILE in a readonly context, THE Readonly_Analyzer SHALL permit calling readonly property and indexer getters (explicit or inferred).
4. WHILE in a readonly context, THE Readonly_Analyzer SHALL permit local variable declarations and assignments to local variables.
5. WHILE in a readonly context, THE Readonly_Analyzer SHALL permit allocation via `new` only when the target constructor is readonly (explicit, inferred, or belonging to a readonly type).

**Prohibited operations (base rules):**

6. WHILE in a readonly context, THE Readonly_Analyzer SHALL prohibit assigning to any field (regardless of whether the field itself is marked readonly or not).
7. WHILE in a readonly context, THE Readonly_Analyzer SHALL prohibit calling non-readonly methods.
8. WHILE in a readonly context, THE Readonly_Analyzer SHALL prohibit calling non-readonly property or indexer getters.
9. WHILE in a readonly context, THE Readonly_Analyzer SHALL prohibit calling any property or indexer setter.
10. WHILE in a readonly context, THE Readonly_Analyzer SHALL prohibit allocation via `new` when the target constructor is not readonly.

**Exceptions layered on specific contexts:**

11. WHEN a constructor operates within a readonly context (due to belonging to a readonly type), THE Readonly_Analyzer SHALL grant constructor privilege: assignment to the declaring type's own fields and invocation of the declaring type's own readonly property/indexer setters are permitted despite base rules 6 and 9.
12. WHEN a readonly property setter body operates within a readonly context, THE Readonly_Analyzer SHALL grant the backing field exemption: `field = value` is permitted despite base rule 6.
13. WHEN an explicit `readonly { ... }` block appears inside a constructor, THE Readonly_Analyzer SHALL override constructor privilege within that block — base rules 6 and 9 apply without exception (field assignment and property/indexer setter calls are prohibited).
14. Exception 13 (readonly block) takes precedence over exception 11 (constructor privilege) when both apply.

### Requirement 12: Readonly and Generics Interaction

**User Story:** As a Mist developer, I want readonly to compose with generic type parameters using explicit constraints, so that generic code can express mutability requirements on type arguments.

#### Acceptance Criteria

1. WHEN a generic type parameter has a `where T : readonly` constraint, THE Type_Checker SHALL require that the type argument is a readonly type.
2. WHEN a generic type parameter has a `where T : mutable` constraint, THE Type_Checker SHALL require that the type argument is a mutable type (permits mutation).
3. WHEN a generic type parameter has a `where T : readonly` constraint, a generic body SHALL NOT change a value of type T: it cannot assign a field of T, run a setter of T, hand a field of T to a `ref` that writes it or whose use is not seen, write through a returned `ref` that is known to name a field of T, or run a member of T that is known to change the value it runs on. A field of T can be returned by `ref`, and only the code that writes through the result is refused. A `ref` member of T whose body lends other storage, such as a static or a field of another object, can be written through. Any other member of T can be called, whether or not it is declared readonly. A member is known when its body is the one that runs, as a member of a class bound is, and it changes its value also by writing through what another known member returns, when that may be the value itself or the argument that holds it. An abstract member is not, since T supplies it, and neither is a member of `object` or another .NET member, so which other types implement an abstract member never decides whether the body compiles. A struct stored in T is part of its value, and an object a field of T refers to is not.
4. WHEN a generic type parameter has a `where T : mutable` constraint, THE Readonly_Analyzer SHALL permit the generic body to mutate T through non-readonly members.
5. WHEN a generic type parameter has no readonly or mutable constraint, THE Readonly_Analyzer SHALL assume the type parameter is mutable (most permissive for the caller).
6. WHEN a readonly type is used as a type argument for an unconstrained or readonly-constrained parameter, THE Semantic_Model SHALL preserve the readonly status of its members through the generic instantiation.
7. WHEN a readonly type is used as a type argument for a mutable-constrained parameter, THE Type_Checker SHALL report an error indicating the type argument does not satisfy the mutable constraint.

### Requirement 13: Readonly and Interface/Trait Contracts

**User Story:** As a Mist developer, I want readonly to propagate through interface and trait implementations, so that contracts can express immutability guarantees.

#### Acceptance Criteria

1. WHEN an interface or trait is marked `readonly`, THE Semantic_Model SHALL treat all members of that interface or trait as implicitly readonly.
2. WHEN an interface or trait method is readonly (explicitly or implicitly via a readonly interface/trait), THE Type_Checker SHALL require that implementing methods are also readonly (explicit or inferred).
3. WHEN an interface or trait property is readonly (explicitly or implicitly via a readonly interface/trait), THE Type_Checker SHALL require that implementing properties are also readonly (explicit or inferred).
4. IF an implementing method is not readonly but the interface or trait method requires readonly, THEN THE Type_Checker SHALL report an error indicating the implementation violates the readonly contract.
5. IF an implementing property is not readonly but the interface or trait property requires readonly, THEN THE Type_Checker SHALL report an error indicating the implementation violates the readonly contract.
6. WHEN a type implements a readonly interface or trait, THE Type_Checker SHALL verify that every member implementation satisfies the readonly requirement independently (the implementing type itself does not need to be readonly, but each member must be).

### Requirement 14: Readonly Parameters

**User Story:** As a Mist developer, I want to mark method parameters as `readonly`, so that a method can promise not to mutate an argument and readonly types can be safely passed to non-readonly methods.

#### Acceptance Criteria

1. WHEN the `readonly` keyword precedes a parameter type in a method signature, THE Parser SHALL produce a ParameterDeclaration node with a Readonly modifier attached.
2. WHEN a method body attempts to call a non-readonly method on a readonly parameter, THE Readonly_Analyzer SHALL report an error.
3. WHEN a method body attempts to assign to a field of a readonly parameter, THE Readonly_Analyzer SHALL report an error.
4. WHEN a method body attempts to call a non-readonly property setter on a readonly parameter, THE Readonly_Analyzer SHALL report an error.
5. WHEN a Readonly_Value is passed as an argument, THE Compiler SHALL accept it only where Requirement 22 allows. The type of the argument does not decide this: a value that nothing can change, such as a readonly class holding only numbers, MAY be passed to any parameter.
6. WHEN a value that is not a Readonly_Value is passed as an argument, THE Compiler SHALL accept both readonly and non-readonly parameter positions.
7. WHEN a method has only readonly parameters and its body only accesses readonly sites on those parameters, THE Readonly_Inference_Engine SHALL consider the readonly parameters as contributing evidence toward inferring the method as readonly.
8. WHEN a method body assigns to a readonly parameter, by simple or compound assignment or by an increment or decrement, or passes it as a `ref` or `out` argument, THE Readonly_Analyzer SHALL report an error. A method cannot change its own readonly parameter: one passed by value keeps the value the caller passed for the whole body, whereas a `readonly ref` parameter's value may still change, through another alias of the caller's storage, while the method runs.
9. Every value reached along the receiver path from a readonly parameter is readonly, regardless of its type. This applies to fields, tuple elements, property and indexer results, span elements and slices, and results returned by instance methods by value or by reference. WHEN code writes to storage reached through an instance method result or a view, or binds a writable reference to it, THE Readonly_Analyzer SHALL report MIST0252. WHEN code calls a non-readonly member through an instance method result or a view, it SHALL report MIST0253, including inside a readonly block. Field reads and readonly calls are permitted, and writing through a mutable name for the same storage is permitted where that name did not get its value from the readonly parameter (Requirement 22).

The owner clarified the depth of the rule on 2026-12-12. “Something readonly can only access readonly members on it.” “So I think deep. This is diverge from C#.” “If you are in a readonly context or if the variable is readonly then you cannot call something not readonly.”

### Requirement 15: Readonly Allocation Restrictions

**User Story:** As a Mist developer, I want allocation within readonly contexts to be restricted to readonly constructors, so that newly created objects cannot introduce mutation.

#### Acceptance Criteria

1. WHILE in a readonly context, THE Readonly_Analyzer SHALL permit `new` expressions only when the target constructor is readonly.
2. THE Readonly_Analyzer SHALL consider a constructor readonly when it belongs to a readonly type.
3. THE Readonly_Analyzer SHALL consider a constructor readonly when it is explicitly marked `readonly`.
4. THE Readonly_Analyzer SHALL consider a constructor readonly when the Readonly_Inference_Engine classifies it as implicitly readonly.
5. IF a `new` expression targets a non-readonly constructor within a readonly context, THEN THE Readonly_Analyzer SHALL report an error indicating the constructor is not readonly.

### Requirement 16: Readonly Diagnostics

**User Story:** As a Mist developer, I want clear error messages when I violate readonly constraints, so that I can understand and fix the issue.

#### Acceptance Criteria

1. WHEN a readonly field is assigned outside a constructor, THE Type_Checker SHALL report a diagnostic with the field name and the location of the assignment.
2. WHEN a non-readonly method is called within a readonly context, THE Readonly_Analyzer SHALL report a diagnostic identifying the method and explaining it is not readonly.
3. WHEN a non-readonly property getter is called within a readonly context, THE Readonly_Analyzer SHALL report a diagnostic identifying the property getter and explaining it is not readonly.
4. WHEN any property setter is called within a readonly context (outside of constructor privilege), THE Readonly_Analyzer SHALL report a diagnostic identifying the property.
5. WHEN a non-readonly constructor is used in a `new` expression within a readonly context, THE Readonly_Analyzer SHALL report a diagnostic identifying the constructor.
6. WHEN a readonly block in a constructor attempts field assignment, THE Readonly_Analyzer SHALL report a diagnostic explaining that constructor privilege is suspended within readonly blocks.
7. WHEN an interface implementation violates a readonly contract, THE Type_Checker SHALL report a diagnostic identifying the implementing method and the interface requirement.
8. WHEN code attempts to assign to any field within a readonly context (outside of constructor privilege), THE Readonly_Analyzer SHALL report a diagnostic identifying the field and the readonly context.

### Requirement 17: C# Emission Strategy

**User Story:** As a language developer, I want readonly semantics to be enforced at compile time with no runtime overhead in the emitted C#, so that the feature is zero-cost.

#### Acceptance Criteria

1. THE CSharp_Emitter SHALL emit readonly fields using the C# `readonly` modifier.
2. THE CSharp_Emitter SHALL emit readonly properties with init-only setters (`init`) where the property has a setter that is only callable from constructors.
3. THE CSharp_Emitter SHALL NOT emit any runtime checks for readonly context violations (all enforcement is compile-time).
4. WHEN a readonly type is emitted, THE CSharp_Emitter SHALL apply `readonly` to the struct declaration if the type is a struct.
5. WHEN a readonly method is emitted on a struct, THE CSharp_Emitter SHALL apply the C# `readonly` modifier to the method.

### Requirement 18: TextMate Grammar Update

**User Story:** As a Mist developer using VS Code, I want `readonly` to be syntax-highlighted correctly, so that I get visual cues for readonly declarations and blocks.

#### Acceptance Criteria

1. THE TextMate grammar SHALL recognize `readonly` as a storage modifier keyword (scope `storage.modifier.mist`).
2. THE TextMate grammar SHALL recognize `mutable` as a storage modifier keyword (scope `storage.modifier.mist`).
3. THE TextMate grammar SHALL highlight `readonly` when it appears before type declarations, member declarations, parameter types, and as a block statement keyword.
4. THE TextMate grammar SHALL highlight the `readonly { ... }` block construct with appropriate scoping for the keyword and braces.
5. THE TextMate grammar SHALL highlight `mutable` when it appears in generic constraint positions (`where T : mutable`).

### Requirement 19: Sample Application

**User Story:** As a Mist developer, I want a comprehensive sample application demonstrating readonly contexts, so that I can see every supported usage pattern in one place and verify correctness.

#### Acceptance Criteria

1. A sample project SHALL exist at `samples/ReadonlyContexts/Program.mist`.
2. The sample SHALL demonstrate every syntax variant and usage pattern defined in the preceding requirements, including but not limited to: readonly fields, readonly properties with auto-getters, readonly properties with custom getter and setter bodies, readonly methods, readonly types (class and struct), readonly constructors, readonly blocks within methods, readonly blocks within constructors (demonstrating privilege removal), readonly inference on literals and field access, readonly inference on methods, readonly parameters (passing readonly types to non-readonly methods), generic constraints (`where T : readonly` and `where T : mutable`), allocation within readonly contexts using readonly constructors, readonly interaction with generics, and readonly interface contract enforcement.
3. Each demonstrated permutation SHALL print labeled output to stdout so correctness is observable.
4. `samples/AllFeatures/Program.mist` SHALL call `ReadonlyContexts.Program.RunDemo()` to include the feature in the full-suite sample run.
5. The sample SHALL compile and run without errors using the Mist compiler.

### Requirement 20: Round-Trip Parsing

**User Story:** As a language developer, I want readonly declarations and blocks to survive a parse-then-print cycle, so that tooling can reliably reconstruct source from the syntax tree.

#### Acceptance Criteria

1. FOR ALL valid readonly member declarations, parsing the source then printing the syntax tree back to source then parsing again SHALL produce an equivalent syntax tree (round-trip property).
2. FOR ALL valid readonly block statements, parsing the source then printing the syntax tree back to source then parsing again SHALL produce an equivalent syntax tree (round-trip property).

### Requirement 21: Readonly Members of .NET Types

**User Story:** As a Mist developer, I want to enumerate and count a .NET collection through a readonly view, so that `foreach` works over a `readonly Dictionary<string, int>` parameter while the compiler still refuses every method call on it that it is not certain changes nothing.

#### Acceptance Criteria

1. WHEN .NET marks a method readonly, THE Compiler SHALL treat it as readonly.
2. WHEN a member is on the compiler's list of .NET members certain to change nothing, THE Compiler SHALL treat it as readonly. The list names each member with its exact parameter types, so another overload, or a member a later .NET version adds, is not on it.
3. THE Compiler SHALL treat every other .NET method as able to write. It SHALL refuse a call to one on a readonly view, and any call to one in a readonly context, like a call to any other method that is not readonly, except as criterion 10 says for the calls a `foreach` makes. Such a method is refused even where it happens to change nothing.
4. THE list SHALL hold only members that .NET's documentation or source shows write nothing anyone can observe. A listed member cannot be overridden, runs no code the program supplies, gives no writable access to the object's storage, and writes to no argument, an `out` argument included.
5. A member that runs the program's own equality, hashing or comparer SHALL NOT be on the list, since that code may write. So `foreach` over a `readonly Dictionary<string, int>` parameter works, while a call to `ContainsKey` on it is refused: that runs the key's equality and hashing, or the comparer the dictionary was created with.
6. WHEN a listed property or indexer has a setter, only its getter SHALL be readonly.
7. Being on the list SHALL say nothing about `local` or `pure`: a local or pure scope refuses a listed member unless its Mist declaration states that promise (purity Requirement 9).
8. A member of a third-party package SHALL NOT be on the list.
9. THE Compiler SHALL know that `MoveNext`, `Current` and `Dispose` of the enumerators of the .NET `Dictionary`, `HashSet`, `List`, `Queue` and `Stack` write only the enumerator they are called on. This is weaker than `local`, because they also read the collection, which others can change. It SHALL make none of them `readonly`, `local` or `pure`, and a local or pure scope SHALL refuse a call to one as before.
10. WHEN a `foreach` in a readonly context, or in a member whose readonly promise is inferred, gets such an enumerator as a struct returned by value, THE Compiler SHALL accept the loop's calls to those members, since the loop alone holds the enumerator. `GetEnumerator` SHALL still be judged on the collection. A readonly method can therefore loop over a `Dictionary<string, int>` its object holds. A call the program writes itself, such as `walk.MoveNext()`, SHALL still be refused, whether `walk` is a parameter, a field or a local.
11. THE list SHALL also name .NET members that may write to their own object but are certain only to read what they are passed, so that a Readonly_Value may be passed to them (Requirement 22.6). Certain means that .NET's documentation or source shows that the member neither changes the argument nor runs the program's own code on it. They are the constructors of `List`, `HashSet`, `Queue`, `Stack` and `Dictionary` that copy a collection; `List.AddRange` and `InsertRange`; `HashSet.UnionWith`, `ExceptWith`, `IntersectWith`, `IsSubsetOf`, `IsSupersetOf`, `Overlaps` and `SetEquals`; `Convert.ToBase64String`; `File.WriteAllBytes` and `WriteAllLines`; and `Console.Write` and `Console.WriteLine` with an `object`.
12. WHEN a listed member reads a collection, THE Compiler SHALL accept a Readonly_Value for it only where the argument's type is an array, or a .NET collection whose `GetEnumerator` is readonly by this requirement, and its elements are something that nothing can change. `ys.AddRange(xs)` compiles for a `readonly List<int> xs` and is refused for a `readonly List<Box> xs`, because `ys` would then hold the same boxes. A set may run the elements' own equality and hashing, which receive only a value that nothing can change.
13. WHEN a listed member prints an `object`, THE Compiler SHALL accept a Readonly_Value for it only where the argument's type is a sealed .NET type whose own `ToString()` is on the list: `Version` and `StringBuilder`. `Uri` and `Type` are refused, because a program can extend them with a class whose `ToString()` changes the object. This was confirmed on 2026-12-22. A Mist class is refused, because its own `ToString(format, provider)` may write.

**Open question:** This requirement does not decide what happens when a .NET property or indexer getter that is not on the list is read through a readonly view. The compiler accepts the read when the getter belongs to a .NET class or struct, so `map[key]` on a `readonly Dictionary<string, int>` parameter compiles although it runs the key's equality and hashing. It refuses the read when the getter belongs to a .NET interface.

### Requirement 22: What a Readonly Variable Holds Stays Unchanged Under Every Name

**User Story:** As a Mist developer, I want the value my `readonly` parameter or local holds to stay unchanged whatever name reaches it, so that `readonly` is a promise about the value and not about one spelling of it.

The owner set this on 2026-12-12: “Something readonly can only access readonly members on it.” “So I think deep. This is diverge from C#.” “If you are in a readonly context or if the variable is readonly then you cannot call something not readonly.” Shown on 2026-12-22 that a readonly `Box` could be changed by passing it to a method or by giving it a second name, and that closing this would refuse some programs that compile, the owner said: “Let's fix it”.

The programs below use `public class Box { public int Items = 2; public void Clear() { Items = 0; } }` and a parameter `readonly Box box`.

#### Acceptance Criteria

1. A Readonly_Value is what a Readonly_Variable holds, or anything reached from it: a field, an element, a property or indexer result, the element a loop reads from it, or a variable that a pattern or a deconstruction takes from it.
2. A value that nothing could change SHALL NOT count as a Readonly_Value. That is a number, a string, an enum, a value whose type and everything it holds are readonly or cannot change, and a struct copy that holds no object that can change. So `Pair other = pair; other.A = 5;` compiles for a `readonly Pair pair` of two numbers. A readonly class that holds a changeable object is still followed, because that object is reached from it.
3. WHILE a local may hold a Readonly_Value on any path that reaches a use of it, THE Compiler SHALL refuse what it would refuse on the Readonly_Variable itself. `Box other = box; other.Clear();` is refused at `other.Clear()`. Assigning the local another value SHALL stay legal, and after `other = new Box();` the call `other.Clear()` compiles.
4. A Readonly_Value MAY be passed to a parameter written `readonly`, and to a parameter of a method that does nothing with it that a readonly parameter would refuse. Neither covers a parameter that a struct's member stores in its own instance, which criterion 8 governs, `readonly` or not. The compiler finds the second from the method's own body and from what is recorded about the methods it calls, never from their bodies (Requirements 10.1 and 10.8). A method that only prints `box.Items` accepts `box` with no keyword. Passing `box` to `static void Wipe(Box box) { box.Clear(); }` is refused at the argument.
5. A method MAY return a Readonly_Value. Which parameters its result may come from is recorded with its signature. A caller that passed a Readonly_Value for one of them gets a Readonly_Value back, so with `static Box Same(Box b) { return b; }` the call `Same(box).Clear()` is refused, and so it is where the parameter is written `readonly Box b`. A caller that passed only ordinary values gets an ordinary one.
6. WHERE the callee has no Mist body, THE Compiler SHALL assume nothing about it. An abstract member accepts a Readonly_Value only for a parameter it declares `readonly`, or for any parameter where the member itself is `pure`. A function value accepts none, unless it is `pure`. A .NET member accepts one only as the compiler's list of .NET members allows (Requirements 21.11 to 21.13).
7. WHEN an abstract member declares a parameter `readonly`, every type that answers the member SHALL leave that parameter's value unchanged, whether or not the answering parameter is written `readonly`. An answer that does not is refused at its own parameter. So is a struct's answer that stores the parameter in its own instance, because a caller that knows only the abstract type cannot follow it there.
8. WHEN a Readonly_Value is stored where the compiler stops following it, THE Compiler SHALL refuse the store: in a field, in a static, or in an element of an array or collection that already exists. A new array, tuple or object built around a Readonly_Value is itself a Readonly_Value, whether its constructor or its initializer puts the value there. So `var holder = new Holder(box);` compiles, `holder.Kept.Clear()` is refused, and so is `holder.Count = 5`, as writing any element of a new array around one is. A constructor MAY store its own `readonly` parameter in the object it builds, as a method may return one. A struct held in a local belongs to that local, so a store into it, by a field write or by one of its own methods or setters, is followed like assigning the local, and writing its other fields stays legal: a struct cursor over a `readonly List<Box>` may move on. The same store into any other struct is refused at the argument, even where the struct's member writes the parameter `readonly`: with `public void Put(readonly Box b) { Kept = b; }` the call `shelf.Slot.Put(box)` is refused for a struct in a class's field, and so it is for an array's element and for a struct behind a `ref` parameter. A `ref` local counts as every location it is ever bound to, so a store through it is followed only where all of them are the caller's own. Code that lets the object under construction escape, or changes what it stored there, is refused where the value was passed to it.
9. WHERE a generic body does something to a Readonly_Value that matters only if its type parameter can change, THE Compiler SHALL judge it at the type the call supplies. `static List<U> Map<T, U>(List<T> items, func<T, U> f)` accepts a `readonly List<int>`, whose elements are numbers, and refuses a `readonly List<Box>`. WHEN the variable written `readonly` is the generic member's own, the call that supplies a changeable type is refused and the member itself is not.
10. A lambda that returns a Readonly_Value it captured SHALL be a Readonly_Value, because calling it hands that value out. A lambda that only reads one is not.
11. EACH refusal SHALL be reported where the value is changed or gets away, SHALL name the Readonly_Variable, and SHALL say what to write instead.
12. This requirement SHALL NOT change what is allowed for a value of an owned type, which its tier governs; for a `readonly` field, which only prevents replacing the field; or for a `foreach` variable over an ordinary collection. A program with no Readonly_Variable compiles exactly as it did.
