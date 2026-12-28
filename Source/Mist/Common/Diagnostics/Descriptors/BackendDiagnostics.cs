#pragma warning disable IDE0130 // Namespace intentionally flat so emission sites need no extra using
namespace Mist.Common.Diagnostics;
#pragma warning restore IDE0130

public static class BackendDiagnostics
{
    public static readonly MistDiagnostic UnsupportedStagedConstruct = new(
        DiagnosticNumber.Mint("MIST0736"),
        Title: "Unsupported staged construct",
        Template: "The staged pipeline cannot emit {construct}.",
        Description: "The C# emitter stops at the first unsupported construct. Rewrite the named construct and compile again.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("construct", SlotKind.Text)]);

    public static readonly MistDiagnostic MissingIntrinsicEmissionTemplate = new(
        DiagnosticNumber.Mint("MIST0001"),
        Title: "Missing intrinsic emission template",
        Template: "No emission template found for intrinsic '{intrinsic}' in backend 'CSharp'.",
        Description: "An intrinsic member was invoked but the C# backend has no emission template registered for it, so the compilation stops with no output artifact. Register a template for the intrinsic in the backend, or avoid the member until one exists; the gap is in the backend, not in the program.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("intrinsic", SlotKind.Symbol)]);

    public static readonly MistDiagnostic BuildError = new(
        DiagnosticNumber.Mint("MIST0002"),
        Title: "No C# sources to compile",
        Template: "No C# source files found to compile.",
        Description: "The downstream Roslyn build found an empty output directory, so there was nothing to compile into an assembly. Check that the Mist compilation emitted its C# files and that the output path handed to the build is the one they were written to.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic CSharpError = new(
        DiagnosticNumber.Mint("MIST0003"),
        Title: "C# compilation error",
        Template: "{message}",
        Description: "Roslyn rejected the emitted C# while building it into an assembly, and the message is Roslyn's own, reported against a generated file. Such an error usually means the backend emitted a shape it does not fully support; rewrite the Mist construct another way, or report it, since a well-formed Mist program should never surface a Roslyn error.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("message", SlotKind.Text)]);

    public static readonly MistDiagnostic ReferenceAssemblyConflict = new(
        DiagnosticNumber.Mint("MIST0004"),
        Title: "Conflicting reference assembly versions",
        Template: "Assembly '{assembly}' is supplied twice with different versions: '{first}' ({firstVersion}) and '{second}' ({secondVersion}).",
        Description: "Two references bring the same assembly into the build at different versions, and the backend cannot pass both to the compiler. Align the referenced projects or packages on one version of that assembly, or drop the reference that pulls in the second copy.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("assembly", SlotKind.Name), new Slot("first", SlotKind.Path), new Slot("firstVersion", SlotKind.Name), new Slot("second", SlotKind.Path), new Slot("secondVersion", SlotKind.Name)]);

    public static readonly MistDiagnostic ReferenceFrameworkMissing = new(
        DiagnosticNumber.Mint("MIST0005"),
        Title: "Undeclared shared framework reference",
        Template: "Referenced C# project '{project}' needs shared framework '{framework}', which '[framework_references]' does not declare.",
        Description: "A referenced C# project depends on a shared framework that the Mist project does not list, so its types cannot be resolved for the build. Add the framework to the '[framework_references]' section of the project file.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("project", SlotKind.Name), new Slot("framework", SlotKind.Name)]);

    public static readonly MistDiagnostic AssemblyLoadFailed = new(
        DiagnosticNumber.Mint("MIST0006"),
        Title: "Assembly load failed",
        Template: "Failed to load assembly '{assembly}': {message}",
        Description: "A referenced assembly could not be opened through the metadata load context while the ambient type provider was initializing, so none of its types are available to the program. Check that the file exists at the resolved path, is a managed assembly, and matches the target framework of the build.",
        Category: DiagnosticCategory.Dep,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("assembly", SlotKind.Path), new Slot("message", SlotKind.Text)]);

    public static readonly MistDiagnostic UnsupportedStatement = new(
        DiagnosticNumber.Mint("MIST0007"),
        Title: "Unsupported statement",
        Template: "This statement is not supported by the compiler yet, so no C# can be emitted for it.",
        Description: "The emitter reached a statement the binder never resolved, which means the compiler does not implement the construct yet, not that the program is wrong. It is reported even though the placeholder comment it would leave is legal C#, because a silently omitted statement yields a program that compiles and runs with a piece of itself missing. Express the statement with constructs the backend already handles.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic UnsupportedExpression = new(
        DiagnosticNumber.Mint("MIST0008"),
        Title: "Unsupported expression",
        Template: "This expression is not supported by the compiler yet, so no C# can be emitted for it.",
        Description: "The emitter reached an expression the binder never resolved, which means the compiler does not implement the construct yet, not that the program is wrong. The error is reported at emission rather than at binding because most unresolved sentinels are never reached, and reporting here keeps it on the Mist source rather than on generated C# that would not parse. Express the expression with constructs the backend already handles.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic ReadonlyRefReturn = new(
        DiagnosticNumber.Mint("MIST0009"),
        Title: "Ambiguous readonly ref return",
        Template: "Method '{method}' is declared both readonly and ref. On a struct 'readonly' already means the method does not mutate the receiver, so it is unclear whether the returned reference is itself readonly. Drop one of the two.",
        Description: "On a struct instance method, 'readonly' can describe the receiver or the returned reference. Mist refuses the ambiguous combination there. Remove one of the two modifiers. On class methods, static struct methods and extension methods, the combination declares a read-only return reference.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("method", SlotKind.Symbol)]);

    public static readonly MistDiagnostic UnsupportedUnionPattern = new(
        DiagnosticNumber.Mint("MIST0010"),
        Title: "Unsupported union pattern",
        Template: "Only a type test can narrow the union type '{type}' yet. Combining patterns or comparing against a constant is not supported by the experimental emitter.",
        Description: "A pattern combinator or a constant comparison was applied to a union-typed value. A type test narrows through one carrier accessor and emits as one C# pattern, but each operand here would need a different accessor, and a C# pattern has a single scrutinee, so the test would have to become several comparisons joined by '||', an emission shape the backend has not built. Narrow with a type test first and then compare the narrowed value; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic UnsupportedEnumPattern = new(
        DiagnosticNumber.Mint("MIST0011"),
        Title: "Unsupported enum pattern combinator",
        Template: "The enum variant '{variant}' cannot be combined with 'and', 'or' or 'not' yet, because matching one is an equality comparison rather than a C# pattern.",
        Description: "An enum variant appeared under a pattern combinator. A Mist enum lowers to a struct whose variants are static fields, so matching one is an equality comparison rather than a C# constant pattern, and the backend has no shape for combining comparisons inside a pattern. Test the bare variant in an 'is' or a switch arm and join several tests with ordinary boolean operators; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("variant", SlotKind.Symbol)]);

    public static readonly MistDiagnostic UnsupportedUnknownPropertyPattern = new(
        DiagnosticNumber.Mint("MIST0012"),
        Title: "Unsupported unknown property pattern",
        Template: "A property pattern on an 'unknown' value cannot be combined with 'or' or 'not' yet, because its members are read through a binding of the value that neither establishes.",
        Description: "A property pattern on an 'unknown' scrutinee sat under a combinator. C# resolves the pattern's member names against a static type that an object lacks, so the backend reads them through a binding of the scrutinee, and the combinator provides no such binding. Bind the value first with a type test or a plain property pattern and apply the combinator to the result; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error);

    public static readonly MistDiagnostic UnsupportedSizedElementTest = new(
        DiagnosticNumber.Mint("MIST0013"),
        Title: "Unsupported sized element test",
        Template: "A value cannot be tested against '{type}' at run time yet, because its elements carry a length that only a check of every element could establish.",
        Description: "A sequence whose element type carries its own length was tested at run time. The backend's erased representation could check only the outer length while promising the inner one, so it refuses rather than emit a test that passes values it did not inspect. Check the element lengths explicitly in a loop, or test against a type whose elements carry no length; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type)]);

    public static readonly MistDiagnostic UnsupportedImplicitSlice = new(
        DiagnosticNumber.Mint("MIST0014"),
        Title: "Unsupported implicit slice",
        Template: "'{receiver}' cannot be sliced here yet: C# calls its '{member}' itself, and {reason}.",
        Description: "A user type was sliced with the 'receiver[range]' form, which C# lowers by calling the type's count and slice members itself, and at this spot that call needs something C# cannot supply there, such as an await inside a list pattern or an unsafe accessor in a clone conversion. Because the backend never writes the call, there is nothing it can adjust; invoke the slice member explicitly instead. The limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("receiver", SlotKind.Type), new Slot("member", SlotKind.Symbol), new Slot("reason", SlotKind.Enum)]);

    public static readonly MistDiagnostic StructInheritanceFieldCollision = new(
        DiagnosticNumber.Mint("MIST0015"),
        Title: "Inherited struct field collision",
        Template: "Field '{field}' is declared on both '{ancestor}' and '{declaring}'. Inherited struct fields are flattened into the derived struct, so a name cannot be reused across the inheritance chain.",
        Description: "A struct and one of its ancestors declare a field with the same name. Mist allows this, since a private field is invisible to other levels, but the C# backend merges the ancestors' fields into a single struct where the name can resolve to only one of them. Rename one of the fields; a backend with native struct inheritance would have no such conflict, so the limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("field", SlotKind.Name), new Slot("declaring", SlotKind.Type), new Slot("ancestor", SlotKind.Type)]);

    public static readonly MistDiagnostic ConfinedMemberUse = new(
        DiagnosticNumber.Mint("MIST0729"),
        Title: "Member needs inaccessible type",
        Template: "Cannot use '{member}' of '{receiver}' here. The C# code for it must name '{hidden}', which cannot be named from this place.",
        Description: "A member that answers an abstract closed by a type nothing can widen, such as a protected type nested in a .NET class, was used where that type cannot be named. Mist allows this, since only a written name is checked, but the C# backend keeps such a member private and passes the type to a generated method at each use, and C# refuses the name there. Use the member inside a class that derives from the .NET class, or give the type a member whose signature does not need the hidden type; the limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("receiver", SlotKind.Type), new Slot("hidden", SlotKind.Type)]);

    public static readonly MistDiagnostic ConfinedStructBase = new(
        DiagnosticNumber.Mint("MIST0721"),
        Title: "Inherited struct names inaccessible type",
        Template: "Struct '{type}' cannot inherit struct '{ancestor}' here. '{ancestor}' uses '{hidden}', which cannot be named from '{type}', and the members of '{ancestor}' are copied into '{type}'.",
        Description: "A struct inherits another whose fields or member bodies use a type that cannot be named where the derived struct is declared, such as a protected type nested in a .NET class that only the types derived from that class may name. Mist allows this, since the base's private members stay its own, but the C# backend copies them into the derived struct, and C# refuses the name there. Declare the derived struct inside a type that may name the hidden type, or let the base hold its value in a private field of a nested class; the limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("ancestor", SlotKind.Type), new Slot("hidden", SlotKind.Type)]);

    public static readonly MistDiagnostic ForeignConstructorConstraintClosure = new(
        DiagnosticNumber.Mint("MIST0016"),
        Title: "Foreign constructor constraint closure",
        Template: "Type '{type}' is not declared in Mist, so it cannot close the constructor constraint 'new({parameters})'. The C# backend satisfies that constraint by adding an interface to the closing type, which a precompiled type cannot receive.",
        Description: "A type from another assembly was used as the argument for a parameterized constructor constraint. C# has no such constraint, so the backend lowers it to a synthesized interface with a static abstract factory and attaches that interface to the closing type's declaration, and a type compiled elsewhere has no declaration to attach it to. Close the constraint with a Mist-declared type, or wrap the foreign type in one; the parameterless 'new()' form is unaffected, and the limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("parameters", SlotKind.Sequence, SlotKind.Type)]);

    public static readonly MistDiagnostic MethodGroupReachedEmission = new(
        DiagnosticNumber.Mint("MIST0017"),
        Title: "Method group reached emission",
        Template: "Internal compiler error: the method group '{name}' reached emission without having been resolved to a single overload. This is a bug in the compiler, not an error in your source.",
        Description: "A method group arrived at the emitter unresolved, which cannot happen in a correct compiler: a group's only consumers are an invocation and a conversion to a function type, and a site that can do neither must report an error and bind an error expression in its place. Nothing in the source causes this; report it as a compiler bug together with the program that triggered it.",
        Category: DiagnosticCategory.Ice,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("name", SlotKind.Name)]);

    public static readonly MistDiagnostic IntrinsicStructBase = new(
        DiagnosticNumber.Mint("MIST0018"),
        Title: "Intrinsic struct base",
        Template: "Struct '{derived}' cannot inherit intrinsic struct '{base}'. An intrinsic type's representation belongs to the backend, so its state cannot be flattened into a derived struct.",
        Description: "A struct inherits an intrinsic struct. The backend copies an ancestor's fields into the derived struct, and an intrinsic type declares no fields of its own in the model, so the derived struct would silently drop whatever the ancestor holds and widen to a zeroed value. Hold the intrinsic value in a field instead of inheriting it; reaching its private state by guessing at undocumented runtime field names is not an option.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("derived", SlotKind.Type), new Slot("base", SlotKind.Type)]);

    public static readonly MistDiagnostic ForeignConformance = new(
        DiagnosticNumber.Mint("MIST0019"),
        Title: "Foreign type conformance",
        Template: "Type '{type}' is not declared in Mist, so it cannot be declared to conform to '{conformance}'. The C# backend satisfies a retroactive conformance by adding the interface to the conforming type's declaration, which a precompiled type cannot receive.",
        Description: "A type from another assembly was declared to conform to an abstract type. The model records the conformance and assignability honours it, but the C# backend expresses conformance by attaching an interface to the conforming type's declaration, which a type compiled elsewhere has no declaration to receive, and dropping it would leave every abstract-typed use failing in generated C# with no Mist-level cause. Wrap the foreign type in a Mist-declared type that conforms; the limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("conformance", SlotKind.Type)]);

    public static readonly MistDiagnostic UnboundedParameterizedTypeSlot = new(
        DiagnosticNumber.Mint("MIST0020"),
        Title: "Unbounded parameterized type slot",
        Template: "The associated type slot '{owner}.{slot}' declares its own type parameters but no abstract type bound. C# has no higher-kinded types, so such a slot is emitted as its bound; give it one, or remove its type parameters.",
        Description: "An associated type slot takes type parameters of its own without naming an abstract type it must satisfy. The backend cannot lift such a slot the way it lifts a plain one and instead erases it to its bound, so an unbounded slot leaves nothing to erase to; erasing to 'object' would compile and then reject every member the slot's users call. Give the slot an abstract bound, or drop its type parameters; a plain unbounded slot such as 'type Element;' is fine.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("owner", SlotKind.Type), new Slot("slot", SlotKind.Name)]);

    public static readonly MistDiagnostic ParameterizedTypeSlotInParameter = new(
        DiagnosticNumber.Mint("MIST0021"),
        Title: "Parameterized type slot in parameter",
        Template: "Parameter '{parameter}' of '{owner}.{method}' is typed by the parameterized associated type slot '{slot}'. The experimental emitter erases such a slot to its bound, which it can bridge for a return type but not for a parameter.",
        Description: "A parameter takes its type from an associated type slot that has type parameters of its own. The backend erases such a slot to its bound and connects the interface to the implementor through a forwarding explicit implementation, which covariance permits for a return type but not for a parameter, where the forwarder would need a downcast the compiler cannot prove safe. Use the slot in return position only, or declare the parameter with the bound type directly; a backend with higher-kinded types would need no erasure, so the limit is this backend's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("owner", SlotKind.Type), new Slot("method", SlotKind.Name), new Slot("slot", SlotKind.Type)]);

    public static readonly MistDiagnostic UnboundRefinementPredicate = new(
        DiagnosticNumber.Mint("MIST0022"),
        Title: "Unbound refinement predicate",
        Template: "The refinement '{refinement}' cannot be tested here: its predicate over '{base}' did not bind, and testing the base type alone would succeed for every value.",
        Description: "A value was tested against a refinement type whose predicate failed to bind, so there is nothing to test with. The backend refuses rather than fall back to the base type, because a check of an int against int holds for every value and would silently pass the test it was meant to perform. Fix the predicate expression on the refinement declaration, which usually carries its own error.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("refinement", SlotKind.Type), new Slot("base", SlotKind.Type)]);

    public static readonly MistDiagnostic DependentTypeParameter = new(
        DiagnosticNumber.Mint("MIST0023"),
        Title: "Dependent type parameter",
        Template: "Type parameter '{parameter}' of '{owner}' is dependent: it ranges over values, not types. C# has no dependent type parameter, and the experimental emitter does not yet encode one.",
        Description: "A type parameter has a value domain rather than 'Standard.Type', as in 'FixedArray<Size:int>'. Emitting it as an ordinary type parameter would compile the declaration and then fail at every use of the value inside the bodies, so the backend refuses at the parameter instead. Pass the value as a constructor argument or a field until the backend gains a value-witness encoding; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("owner", SlotKind.Type)]);

    public static readonly MistDiagnostic UnhoistedUnitCall = new(
        DiagnosticNumber.Mint("MIST0024"),
        Title: "Unhoisted unit call",
        Template: "'{member}' yields nothing and its value is taken {context}. The experimental emitter supplies that value by running the call as a statement, and has nowhere to put one there.",
        Description: "A call whose result is unit is used as a value in a position where the backend cannot hoist the call into a preceding statement. Move the call into its own statement ahead of the expression that uses it; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Symbol), new Slot("context", SlotKind.Enum)]);

    public static readonly MistDiagnostic UnspecializedPack = new(
        DiagnosticNumber.Mint("MIST0025"),
        Title: "Unspecialized pack in signature",
        Template: "'{declaration}' mentions the pack '{pack}' where no arity is fixed, so no C# signature can be written for it.",
        Description: "A pack survived into a signature that no specialization binds, so there is no width to write it at. The backend refuses rather than emit C# naming a type parameter that does not exist there, which would be valid-looking output that fails to compile in a file the user never wrote. Instantiate or call the declaration with concrete arguments so every pack width is fixed.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("declaration", SlotKind.Symbol), new Slot("pack", SlotKind.Name)]);

    public static readonly MistDiagnostic UnionOverPackElement = new(
        DiagnosticNumber.Mint("MIST0026"),
        Title: "Union over pack element",
        Template: "'{written}' is spelled differently in C# for each type argument, and it names '{element}', an element of a pack declared where the C# backend cannot yet emit a declaration once per instantiation, as it does a type and a type's methods. An optional becomes spellable when '{pack}' is constrained with 'class' or 'struct'.",
        Description: "A union, or a construction holding one, ranges over an element of a pack that belongs to an extension block's method, and the backend can only write such a union per arity for a type and a type's methods; written per arity for an extension method, the union loses its optional for a value type. Constrain the pack's type parameter with 'class' or 'struct' so the optional has one spelling, or move the declaration onto a type; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("written", SlotKind.Type), new Slot("element", SlotKind.Name), new Slot("pack", SlotKind.Name)]);

    public static readonly MistDiagnostic UnboundedSpecialization = new(
        DiagnosticNumber.Mint("MIST0027"),
        Title: "Specialized name too long",
        Template: "The use '{use}' needs a copy of '{declaration}' whose name is longer than the 1,023 bytes .NET allows. The C# backend writes one copy for each set of type arguments and spells them in its name, so types that keep growing always reach this limit.",
        Description: "A declaration that holds a union over its type parameters is written once for each set of type arguments, and the name of each copy spells those arguments. The use needs a copy whose name is longer than the 1,023 bytes .NET allows for a type with its namespace or for a member. A family of types in which each instantiation needs a larger one always comes to this. End the family, for example with a constraint that stops holding, or shorten the type arguments; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("declaration", SlotKind.Symbol), new Slot("use", SlotKind.Name)]);

    public static readonly MistDiagnostic DelegateCeilingExceeded = new(
        DiagnosticNumber.Mint("MIST0028"),
        Title: "Delegate parameter ceiling exceeded",
        Template: "{subject} takes {inputs} inputs, and System.Func and System.Action hold at most {limit}. The limit is the C# backend's, which has no delegate to emit this function as, and not the language's.",
        Description: "A function has more parameters than the largest System.Func or System.Action arity, so the C# backend has no delegate type to represent it as a value. Group some of the parameters into a tuple or a struct, or split the function; a backend with its own function representation would have no such ceiling.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("subject", SlotKind.Symbol), new Slot("inputs", SlotKind.Quantity), new Slot("limit", SlotKind.Quantity)]);

    public static readonly MistDiagnostic UnboundedPackSpecialization = new(
        DiagnosticNumber.Mint("MIST0678"),
        Title: "Unbounded pack specialization",
        Template: "The use '{use}' reaches an endlessly growing width for the pack '{pack}' of '{declaration}'. The C# backend needs a separate declaration for each width.",
        Description: "A specialization cycle increases the number of elements in a type pack each time around the cycle. The C# backend emits a separate declaration for each pack width and cannot emit this endless family. Break the cycle of growing pack widths.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("declaration", SlotKind.Symbol), new Slot("use", SlotKind.Name), new Slot("pack", SlotKind.Name)]);

    public static readonly MistDiagnostic StorageTooLarge = new(
        DiagnosticNumber.Mint("MIST0733"),
        Title: "Value too large for .NET",
        Template: "'{type}' takes {bytes} bytes, and .NET allows at most {limit} for {use}. The limit is the C# backend's, not the language's.",
        Description: "Mist sets no limit on how large a value is, but .NET refuses to load an array whose elements take more than 65,535 bytes, or a class whose fields take more than about 128 MB. A packed enum counts as an array element, because the C# backend keeps the values its names stand for in an array. Make the type smaller, or hold each large value in a class and store that instead.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("bytes", SlotKind.Quantity), new Slot("limit", SlotKind.Quantity), new Slot("use", SlotKind.Enum)]);

    public static readonly MistDiagnostic UnsharedDrop = new(
        DiagnosticNumber.Mint("MIST0572"),
        Title: "Drop shape differs from its base's",
        Template: "'{type}' has a Drop of its own while it derives from '{base}', which drops too, and one of the two returns a value. A value held as '{base}' must run the Drop of its runtime type, and the C# backend dispatches a Drop on the receiver only when every Drop of a class hierarchy has one shape.",
        Description: "Dropping a class value releases every droppable field of its runtime type, whatever the static type of the slot holding it, so the C# backend emits the Drops of a class hierarchy as one virtual member that each subclass overrides and ends with its base's. A Drop that returns a value (one that hands back what it held) cannot share a signature with a Drop that returns nothing, so a hierarchy mixing the two cannot be dispatched. Make every Drop of the hierarchy return nothing, or keep the value-returning Drop in a class no other dropping class derives from or is derived from. The limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("base", SlotKind.Type)]);

    public static readonly MistDiagnostic LentLocationInAsync = new(
        DiagnosticNumber.Mint("MIST0581"),
        Title: "Location lent in async code",
        Template: "Cannot lend '{subject}' by location here: {reason}. The C# backend cannot hold a storage location across an await.",
        Description: "A ref local or struct lease local read across an await can directly name a non-stack-only value local with its own storage without holding a C# reference. Indirect lenders such as fields, elements, parameters, aliases and computed selections can require a reference across an await. So can reads in a suspending expression, a loop that awaits, a nested callable or an async lift. A loan of a selected owned struct must preserve the selected lender. If a later argument awaits and the location cannot be reacquired, evaluate each selector and operand in its original order and borrow the lender inside the selected branch. A ref local must preserve its reference and any readonly restrictions. End the local's scope before the await or declare the alias or lease after the await. The limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("subject", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);

    public static readonly MistDiagnostic AsyncLenderUnavailable = new(
        DiagnosticNumber.Mint("MIST0626"),
        Title: "Location unavailable to an async member",
        Template: "The C# backend cannot lend this location to '{member}' because {reason}.",
        Description: "The C# backend needs a storage cell to carry a struct receiver that the call can modify or alias through a ref parameter, a ref or readonly ref parameter, or a borrowed owned struct into an async member. An owning local, an incoming loan, or a location that can be reacquired after suspension can supply the original storage. A temporary with no lender can use a fresh cell. If a class field cannot supply a location, move its value into a standalone owning local, lend that local, and restore the field when the loan ends. Use a named method for an indexer whose borrowed struct parameter requires this transport. Stack-only values cannot be stored in a cell. An implicit receiver call can lack a way to pass that cell. A borrowed lender must keep its original storage so aliases can see writes during the call and after an exception. Abstract members and their implementations must agree on which parameters are passed by location. The limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("member", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);

    public static readonly MistDiagnostic AsyncMemberPosition = new(
        DiagnosticNumber.Mint("MIST0627"),
        Title: "Await unavailable in this position",
        Template: "The C# backend cannot carry this asynchronous operation through {position}.",
        Description: "The C# backend emits a suspending constructor, accessor, operator or conversion as an awaitable method, and a method that awaits returns a task, which cannot carry a reference. It cannot preserve the required call shape, storage or evaluation order in this position. The limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("position", SlotKind.Enum)]);

    public static readonly MistDiagnostic StackValueAcrossAwait = new(
        DiagnosticNumber.Mint("MIST0697"),
        Title: "Stack-only value across an await",
        Template: "The C# backend cannot keep {value} across an await: {reason}.",
        Description: "A Span, a ReadOnlySpan or any other ref struct must stay on the stack, and C# moves the state of a method that awaits off the stack. A call to a method that awaits is an await of its own, whether or not the source writes one. Finish with the value before the await, or assign it again after the await. To hand the values it views to code that awaits, copy them into an array. The limit is this backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("value", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);

    public static readonly MistDiagnostic FlagsOnMistDeclaration = new(
        DiagnosticNumber.Mint("MIST0702"),
        Title: "Flags attribute on Mist declaration",
        Template: "{declaration} cannot be a flags enum. '[Flags]' applies to .NET enums only.",
        Description: "The .NET attribute System.FlagsAttribute marks a .NET enum whose values combine as bits. A Mist enum is a closed set of named variants, not a .NET enum, and no other Mist declaration is a .NET enum either, so the attribute cannot be written on any of them. Remove the attribute. Flags enums declared in .NET libraries can still be used.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("declaration", SlotKind.Enum)]);

    public static readonly MistDiagnostic AccessorLocalReceiverUnavailable = new(
        DiagnosticNumber.Mint("MIST0628"),
        Title: "Struct accessor local receiver unavailable",
        Template: "Cannot carry the struct receiver into a local function here: {reason}. The limit is this backend's, not the language's.",
        Description: "A struct accessor local function needs the receiver's own storage location, but C# cannot retain a reference to that location in a delegate or across a suspension. Call a synchronous local function directly from the accessor instead.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("reason", SlotKind.Text)]);

    public static readonly MistDiagnostic EmissionFallback = new(
        DiagnosticNumber.Mint("MIST0424"),
        Title: "Unhandled emission",
        Template: "Internal compiler error: no emission for {kind} '{detail}'. This is a compiler bug; please report it with the program that caused it.",
        Description: "The backend reached a model shape it cannot emit and stopped artifact production. Report the compiler bug with the source program.",
        Category: DiagnosticCategory.Ice,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("kind", SlotKind.Enum), new Slot("detail", SlotKind.Name)]);

    public static readonly MistDiagnostic TypeValueOfValueRoutedClosing = new(
        DiagnosticNumber.Mint("MIST0492"),
        Title: "Type value of a value-routed closing",
        Template: "'{type}' cannot be taken as a type value: its dependent parameter '{parameter}' is carried in each instance rather than in the C# type, so a CLR Type cannot hold the value.",
        Description: "A closing of a type whose dependent parameter is closed somewhere with a runtime value was used as a value of type Type. The backend carries such a parameter in the instance and the C# type no longer names it, so the CLR Type of the closing would stand for every value of the slot at once. Take the type value of a closing whose parameters are all carried in the C# type, or compare instances through their slot reads instead; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("type", SlotKind.Type), new Slot("parameter", SlotKind.Name)]);

    public static readonly MistDiagnostic ValueRoutedSlotOutOfReach = new(
        DiagnosticNumber.Mint("MIST0499"),
        Title: "Value-routed slot read out of reach",
        Template: "'{parameter}' of '{owner}' cannot be read in {site}: it is closed somewhere with a value known only when the program runs, which the C# backend carries in each instance and in a hidden parameter of the owner's own members, and neither reaches here.",
        Description: "A dependent parameter closed somewhere with a runtime value leaves the C# type. Instances carry the value in a hidden field, and constructors, static members and generic methods receive their required values as hidden parameters. An attribute argument must be constant. A union-specialized copy can read the slots its own body names. A read introduced by substituting a type argument needs the value from the site that supplied the argument. One C# copy can serve many such values, so the read is refused if the value was not passed to that copy.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("owner", SlotKind.Name), new Slot("site", SlotKind.Enum)]);

    public static readonly MistDiagnostic ValueRoutedParameterAsType = new(
        DiagnosticNumber.Mint("MIST0500"),
        Title: "Value-routed parameter spelled as a type",
        Template: "'{parameter}' of '{owner}' cannot stand where a C# type is needed: it is closed somewhere with a value known only when the program runs, which the C# backend carries in each instance rather than in a C# type parameter, so no C# type names it.",
        Description: "A dependent parameter closed somewhere with a runtime value leaves the C# type parameter list, and its value lives in a hidden field of each instance and in a hidden parameter of the owner's members. Its name written as a type, in a declared type, a type argument, a type test or switch pattern, a construction or a type value, names a C# type parameter the backend no longer declares. Write the parameter where its value is wanted and compare against that value, or close the type only with literals everywhere; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("parameter", SlotKind.Name), new Slot("owner", SlotKind.Name)]);

    public static readonly MistDiagnostic SlotSensitiveClosingArgument = new(
        DiagnosticNumber.Mint("MIST0502"),
        Title: "Value-routed closing fills slot-sensitive parameter",
        Template: "'{argument}' cannot fill '{parameter}' of '{declaration}': it mentions '{type}', whose dependent parameter '{slot}' is closed somewhere with a value known only when the program runs, so every closing of '{type}' is one C# type, and '{declaration}' {reason}.",
        Description: "A generic declaration's C# body is shared by every closing of its type parameters. A dependent parameter closed somewhere with a runtime value leaves the C# type, so every closing of its type is one C# type, and a body that tells closings apart is passed a description of its argument that carries the slot values. Three uses no description answers: the parameter read as a type value, since a CLR type cannot carry the slot's value; a test against a type that nests the parameter, or an argument that nests a closing, in a CLR container, which has nowhere to keep the value; and a CLR generic reached by a struct closing, whose body no description reaches and which may hand back a zeroed value. Fill the parameter with a type whose parameters are all carried in the C# type, or close the dependent type only with literals everywhere; the limit is the backend's, not the language's.",
        Category: DiagnosticCategory.Bck,
        Policy: PolicyClass.Fixed,
        DefaultSeverity: DiagnosticSeverity.Error,
        Slots: [new Slot("argument", SlotKind.Type), new Slot("parameter", SlotKind.Name), new Slot("declaration", SlotKind.Name), new Slot("type", SlotKind.Type), new Slot("slot", SlotKind.Name), new Slot("reason", SlotKind.Enum)]);
}