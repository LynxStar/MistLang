# Requirements Document

## Introduction

This document specifies the requirements for adding enum declarations to the Mist programming language. An enum in Mist is a named, nominal collection of static values that wraps an underlying type. Unlike C# enums (restricted to integral primitives), Mist enums can wrap any valid type — primitives, classes, structs, or union types. Enums are top-level constructs alongside classes, structs, interfaces, and traits.

## Glossary

- **Enum_Declaration**: A top-level language construct that defines a named set of static members, each holding a value of the underlying type.
- **Underlying_Type**: The type that all enum member values conform to. May be explicitly annotated or inferred from member values.
- **Enum_Member**: A named constant within an enum declaration, consisting of an identifier and optionally an explicit value.
- **Name_Only_Enum**: An enum where members have no explicit values; sequential byte values starting from 0 are auto-assigned.
- **Parser**: The Storm-generated parser that reads Mist source and produces a concrete syntax tree.
- **Semantic_Model**: The internal representation of resolved types, symbols, and their relationships after semantic analysis.
- **CSharp_Emitter**: The backend that translates the Mist semantic model into C# source code.
- **Type_Inference_Engine**: The component that determines types when no explicit annotation is provided.
- **Pattern_Matcher**: The component that evaluates `is` expressions for value equality checks.
- **Cast_Expression**: An expression of the form `(Type)operand`, as the cast-operators spec defines it.

## Requirements

### Requirement 1: Enum Grammar Definition

**User Story:** As a language developer, I want the Storm grammar to recognize enum declarations, so that the parser can produce a syntax tree for enum source code.

#### Acceptance Criteria

1. WHEN a source file contains `enum Identifier : TypeReference { members }`, THE Parser SHALL produce an EnumDeclaration node with the name, explicit type annotation, and member list.
2. WHEN a source file contains `enum Identifier { members }` without a type annotation, THE Parser SHALL produce an EnumDeclaration node with no explicit type and the member list.
3. WHEN an enum member is declared as `Identifier: Expression`, THE Parser SHALL produce an EnumMember node with both the name and the value expression.
4. WHEN an enum member is declared as a bare `Identifier` without a value, THE Parser SHALL produce an EnumMember node with the name and no value expression.
5. WHEN multiple enum members are present, THE Parser SHALL accept comma-separated members with an optional trailing comma.
6. WHEN access modifiers precede the `enum` keyword, THE Parser SHALL attach those modifiers to the EnumDeclaration node.

### Requirement 2: Enum Semantic Type

**User Story:** As a language developer, I want enums to be represented as a distinct nominal type in the semantic model, so that the type system can distinguish enums from their underlying types.

#### Acceptance Criteria

1. THE Semantic_Model SHALL represent each enum declaration as an EnumType that implements IType.
2. THE EnumType SHALL store the enum name, the resolved underlying type, and the list of enum members with their resolved values.
3. THE EnumType SHALL have a TypeKind of Enum (a new value added to the TypeKind enumeration).
4. WHEN two EnumType instances have different names, THE Semantic_Model SHALL treat them as distinct types even if their underlying types are identical.

### Requirement 3: Underlying Type Inference

**User Story:** As a Mist developer, I want the compiler to infer the underlying type when I omit the type annotation, so that I can write concise enum declarations.

#### Acceptance Criteria

1. WHEN all enum member values have the same type, THE Type_Inference_Engine SHALL infer that type as the underlying type.
2. WHEN enum member values have different types, THE Type_Inference_Engine SHALL infer a union type containing all distinct member value types as the underlying type.
3. WHEN an enum has no explicit values (name-only enum), THE Type_Inference_Engine SHALL infer `byte` as the underlying type.
4. WHEN an explicit type annotation is provided, THE Type_Inference_Engine SHALL use the annotated type as the underlying type without performing inference.
5. WHEN an explicit type annotation is provided, THE Semantic_Model SHALL verify that every member value is assignable to the annotated type.
6. IF any member value is not assignable to the explicitly annotated underlying type, THEN THE Semantic_Model SHALL report a type error identifying the non-conforming member.
7. IF a member value is not assignable to an inferred underlying type, THEN THE Semantic_Model SHALL report a type error.

### Requirement 4: Name-Only Enum Value Assignment

**User Story:** As a Mist developer, I want name-only enum members to receive sequential values automatically, so that I can define simple enumerations without specifying values.

#### Acceptance Criteria

1. WHEN an enum member has no explicit value and is the first member, THE Semantic_Model SHALL assign it the value 0.
2. WHEN an enum member has no explicit value and follows another member, THE Semantic_Model SHALL assign it the value of the previous member plus 1.
3. WHEN an enum member has an explicit value and the next member has no explicit value, THE Semantic_Model SHALL assign the next member the explicit value plus 1.
4. WHEN two enum members are assigned the same value (either explicitly or through sequencing), THE Semantic_Model SHALL accept the declaration without error.

### Requirement 5: Enum Member Access

**User Story:** As a Mist developer, I want to access enum members using dot notation, so that I can reference specific enum values in my code.

#### Acceptance Criteria

1. WHEN an expression uses `EnumName.MemberName`, THE Semantic_Model SHALL resolve it to the corresponding enum member value with the EnumType as its type.
2. IF `MemberName` does not exist in the enum, THEN THE Semantic_Model SHALL report an error indicating the member is not defined.
3. THE Semantic_Model SHALL treat enum member access as a static member access on the enum type.

### Requirement 6: Enum as a Type

**User Story:** As a Mist developer, I want to use enum names as types in parameters, return types, fields, and variables, so that I can write type-safe code with enums.

#### Acceptance Criteria

1. WHEN an enum name is used as a type annotation on a variable, THE Semantic_Model SHALL accept it as a valid type reference.
2. WHEN an enum name is used as a parameter type, THE Semantic_Model SHALL accept it as a valid type reference.
3. WHEN an enum name is used as a method return type, THE Semantic_Model SHALL accept it as a valid type reference.
4. WHEN an enum name is used as a field type, THE Semantic_Model SHALL accept it as a valid type reference.

### Requirement 7: Implicit Conversion to Underlying Type

**User Story:** As a Mist developer, I want enum values to implicitly convert to their underlying type, so that I can use them where the underlying type is expected without explicit casting.

#### Acceptance Criteria

1. WHEN an enum value is assigned to a variable of the underlying type, THE Semantic_Model SHALL accept the assignment without error.
2. WHEN an enum value is passed as an argument where the underlying type is expected, THE Semantic_Model SHALL accept the call without error.
3. WHEN a value of the underlying type is assigned to a variable of the enum type, THE Semantic_Model SHALL report a type error. No implicit conversion reaches an enum type; the explicit cast of Requirement 15 is the only way from a value to an enum, and it yields an optional enum rather than the enum.

### Requirement 8: Pattern Matching with Enum Values

**User Story:** As a Mist developer, I want to use `is` expressions to check if a value matches a specific enum member, so that I can write conditional logic based on enum values.

#### Acceptance Criteria

1. WHEN an expression `x is EnumName.MemberName` is evaluated, THE Pattern_Matcher SHALL perform a value equality check between `x` and the enum member's value.
2. WHEN the value of `x` equals the enum member's value, THE Pattern_Matcher SHALL evaluate the `is` expression to true.
3. WHEN the value of `x` does not equal the enum member's value, THE Pattern_Matcher SHALL evaluate the `is` expression to false.

### Requirement 9: C# Emission as a Struct

**User Story:** As a language developer, I want enums to emit as small C# structs, so that a value is stored in place, all bits 0 is a value of the enum, and the generated code keeps value equality and static member access.

#### Acceptance Criteria

1. WHEN an enum is emitted, THE CSharp_Emitter SHALL generate a `readonly struct` that holds one whole number saying which member it is, and SHALL NOT generate a class for any enum, whatever its underlying type. The number SHALL be the smallest of `byte`, `ushort` and `uint` that numbers every member. All bits 0 SHALL be the `default` member, or the first member where none is marked. The struct SHALL have a `Value` property of the underlying type that returns the member's value.
2. WHEN an enum is emitted, THE CSharp_Emitter SHALL generate a `public static readonly` field for each enum member. A member's value SHALL be kept once, in static storage, and not in each value of the enum.
3. WHEN an enum is emitted, THE CSharp_Emitter SHALL generate an implicit conversion operator from the enum type to the underlying type that returns the `Value` property.
4. WHEN the enum has access modifiers, THE CSharp_Emitter SHALL apply the corresponding C# access modifier to the generated struct.
5. WHEN the underlying type is a union type, THE CSharp_Emitter SHALL use the existing union helper struct name as the type of `Value`.
6. TWO values of an enum SHALL be equal when they are the same member, or when their members' values are equal.
7. THE CSharp_Emitter SHALL generate a public constructor that takes a value of the underlying type and gives the member that holds it, marked so that `System.Text.Json` uses it. A value written as JSON with the default options SHALL read back as the same member. Where the underlying value alone would read back as another member or as none, because members were given equal values when the program ran, the JSON SHALL also hold the member's name, as `"Member":"B"`; every other member SHALL be written as its value alone. IF no member holds the value, THEN the constructor SHALL throw a `JsonException` and SHALL NOT give another member, and so SHALL a name that is no member or does not hold the value.
8. THE operators `==` and `!=` between two `Object` values, and the pattern `is EnumName.MemberName` on an `Object`, SHALL tell members apart as they do between values of the enum. `Interlocked.Exchange` and `Interlocked.CompareExchange` SHALL accept a location that holds an enum, an optional enum, or an `Object` with an enum in it, inside and outside generic code.

### Requirement 10: Enum Visibility

**User Story:** As a Mist developer, I want to control the visibility of my enum declarations, so that I can encapsulate implementation details.

#### Acceptance Criteria

1. WHEN an enum is declared with the `public` modifier, THE CSharp_Emitter SHALL emit the struct with `public` access.
2. WHEN an enum is declared with the `private` modifier, THE CSharp_Emitter SHALL emit the struct with `private` access.
3. WHEN an enum is declared without an access modifier, THE CSharp_Emitter SHALL emit the struct with `internal` access (matching the default for other Mist types).
4. THE Semantic_Model SHALL treat all enum members as publicly accessible regardless of the enum's own visibility modifier.

### Requirement 11: Enum Keyword Registration

**User Story:** As a language developer, I want `enum` to be a reserved keyword, so that the lexer correctly tokenizes it and it cannot be used as an identifier.

#### Acceptance Criteria

1. THE Parser SHALL recognize `enum` as a reserved keyword token.
2. WHEN `enum` appears in identifier position, THE Parser SHALL report a syntax error.

### Requirement 12: Round-Trip Parsing

**User Story:** As a language developer, I want enum declarations to survive a parse-then-print cycle, so that tooling can reliably reconstruct source from the syntax tree.

#### Acceptance Criteria

1. FOR ALL valid enum declarations, parsing the source then printing the syntax tree back to source then parsing again SHALL produce an equivalent syntax tree (round-trip property).

### Requirement 13: TextMate Grammar Update

**User Story:** As a Mist developer using VS Code, I want `enum` declarations to be syntax-highlighted correctly, so that I get the same visual cues as other type declarations.

#### Acceptance Criteria

1. THE TextMate grammar SHALL recognize `enum` as a declaration keyword (scope `keyword.declaration.mist`).
2. THE TextMate grammar SHALL highlight the identifier following `enum` as a type name (scope `entity.name.type.enum.mist`).
3. THE TextMate grammar SHALL highlight enum member names appropriately within the enum body.

### Requirement 14: Sample Application

**User Story:** As a Mist developer, I want a comprehensive sample application demonstrating enums, so that I can see every supported usage pattern in one place and verify correctness.

#### Acceptance Criteria

1. A sample project SHALL exist at `samples/Enums/Program.mist`.
2. The sample SHALL demonstrate every syntax variant and usage pattern defined in the preceding requirements, including but not limited to: enum with explicit type annotation, enum without type annotation (inferred), name-only enum with auto-assigned values, enum with mixed explicit and implicit values, enum with union underlying type, enum member access via dot notation, enum used as variable type, enum used as parameter type, enum used as return type, enum used as field type, implicit conversion to underlying type, explicit cast from a value to an enum with and without a matching member, pattern matching with `is` expressions, public/private/default visibility modifiers, and trailing comma usage.
3. Each demonstrated permutation SHALL print labeled output to stdout so correctness is observable.
4. `samples/AllFeatures/Program.mist` SHALL call `Enums.Program.RunDemo()` to include the feature in the full-suite sample run.
5. The sample SHALL compile and run without errors using the Mist compiler.

### Requirement 15: Explicit Cast from a Value to an Enum

**User Story:** As a Mist developer, I want to turn a value back into the enum member that holds it with a cast, so that a stored or received value can be recovered as an enum, and a value no member holds is something the compiler makes me handle rather than a failure at runtime.

A cast in Mist is sugar for calling a conversion function, and a cast to an enum is sugar for the enum's lookup function: `(E)value` means a static `E.ExplicitCast(value)` that takes one parameter of E's underlying type and returns `E?`. It asks which member holds a value, and is not a reinterpretation. The compiler can check that the value may be passed to that parameter, but it cannot know in general that some member holds it -- a member's value is any expression of the underlying type, not necessarily a constant -- so the only result it can guarantee is the optional enum.

#### Acceptance Criteria

1. WHEN a Cast_Expression `(E)value` names an enum type E and the value's compile-time type is not E, THE Semantic_Model SHALL give the expression the type `E?` (`E | void`), the return type of E's lookup function.
2. WHEN the value's compile-time type is already E, THE Semantic_Model SHALL give the expression the type E, as the cast-operators spec's Requirement 8.8 gives any cast of a value to a type it already has.
3. THE Semantic_Model SHALL accept `(E)value` exactly when the value could be passed as an argument to a parameter of E's underlying type: its compile-time type is the underlying type, or converts implicitly to it by any implicit conversion -- a numeric widening, a union widening, another enum's implicit conversion to its own underlying type, a declared implicit cast operator -- or it is an integer constant that fits an integral underlying type (`(Color)0` for a byte-backed enum). `(Tier)Other.One`, where Other is another `int`-backed enum, is accepted.
4. IF the value could not be passed to a parameter of E's underlying type, THEN THE Semantic_Model SHALL report an error naming the value's type, E, and the underlying type. A value that would need a narrowing conversion to reach the underlying type -- a `double` or a `long` cast to an `int`-backed enum, an `int` variable cast to a `byte`-backed one -- SHALL be refused, never truncated.
5. WHEN the cast is evaluated, THE result SHALL be the first member of E, in declaration order, whose value equals the operand as converted to the underlying type, under the value equality of Requirement 8.1.
6. WHEN no member's value equals it, THE result SHALL be void.
7. WHEN the result of `(E)value` is used where E is expected without first being narrowed -- by an `is E` pattern or a `??` fallback -- THE Semantic_Model SHALL report a type error, as for any other value of type `E?`.
8. THE Compiler SHALL produce no runtime failure path for a cast to an enum: a value no member holds yields void, never an exception and never an absent value typed as E.
9. WHERE E is a .NET enum marked `[Flags]`, criteria 5 and 6 SHALL NOT apply, nor the void of criterion 8: the result SHALL be the operand's value as a present E, whether or not a single member holds it, so `(FileAttributes)3` is `ReadOnly` and `Hidden` together. Such a value stands for several members at once; the flags-enums spec (`specs/flags-enums/requirements.md`) says how a program builds, reads, changes and loops over one.
