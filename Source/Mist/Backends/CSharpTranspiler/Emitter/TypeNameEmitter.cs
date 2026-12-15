using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class TypeNameEmitter
{
    [ThreadStatic]
    private static Frame? substituting;

    [ThreadStatic]
    private static bool keying;

    [ThreadStatic]
    private static bool oblivious;

    [ThreadStatic]
    private static bool readingBase;

    [ThreadStatic]
    private static bool spellingCase;

    [ThreadStatic]
    private static bool erasing;

    /// <summary>
    /// Spells every type parameter bound by <paramref name="substitution"/> as its argument for the
    /// scope's duration: how a member inherited from a generic base is written inside the struct that
    /// absorbed it, where the base's parameters are not in scope and its arguments are.
    /// </summary>
    public static IDisposable Substituting(TypeSubstitution substitution)
    {
        var enclosing = substituting;
        substituting = new Frame(substitution, enclosing);
        return new SubstitutionScope(enclosing);
    }

    /// <summary>
    /// Spells types as the nominal base <see cref="SlotBases"/> gives a declaration reads them: a closing the base
    /// answers is the base, and any other closing holding an unknown dependent argument is <c>dynamic</c>.
    /// </summary>
    public static IDisposable ReadingBase()
    {
        var outer = readingBase;
        readingBase = true;
        return new ReadingBaseScope(outer);
    }

    public static IDisposable Oblivious()
    {
        var outer = oblivious;
        oblivious = true;
        return new ObliviousScope(outer);
    }

    internal static bool IsOblivious()
    {
        return oblivious;
    }

    /// <summary>
    /// A type as the enclosing scopes close it, innermost first: a generic method emitted inside a
    /// specialized type binds its own parameters and leaves the type's to the scope around it.
    /// </summary>
    public static IMistType Closed(IMistType type)
    {
        for(var frame = substituting; frame is not null; frame = frame.Outer)
        {
            type = frame.Substitution.Apply(type, interner: null);
        }

        return type;
    }

    internal static string? SpecializedCallName(
        IReadOnlyList<IMistType> typeArguments, IReadOnlyList<TypeParameter>? parameters)
    {
        if(UnionSpecialization.MethodDeclaring(parameters) is not { } method)
        {
            return null;
        }

        var closed = typeArguments.Select(Closed).ToList();

        return UnionSpecialization.IsClosed(closed) ? UnionSpecialization.Name(method, closed) : null;
    }

    public static string Emit(IMistType type, DiagnosticBag diagnostics)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics);
        return Emit(type);
    }

    /// <summary>
    /// A dependent type argument emits its DOMAIN, whether or not its value is known: a
    /// <see cref="LiftedType"/> is named for the value it holds and an <see cref="UnknownValueType"/>
    /// is named <c>unknown</c>, and C# has neither singleton types nor a spelling for "some int I
    /// cannot name". Reached when a dependent argument becomes an expression's type, such as an array
    /// length read through <c>arr.Length</c>. <see cref="UnknownType"/>, the top type, has no domain
    /// and stays <c>object</c>.
    /// <para>
    /// A <see cref="RefinedType"/> is spelled as the type it refines, its predicate constraining which
    /// values reach the slot rather than their runtime representation. Where the predicate is TESTED --
    /// an `is` against a refinement -- the test carries it; see <c>BodyEmitter.EmitPattern</c>.
    /// </para>
    /// </summary>
    public static string Emit(IMistType type)
    {
        type = Closed(type);

        return type switch
        {
            ConstructedType constructed when erasing => EmitErasedConstructed(constructed),
            ConstructedType constructed => EmitConstructed(constructed),
            LiftedType lifted => Emit(lifted.Type),
            UnknownValueType unknownValue => Emit(unknownValue.Domain),
            CapturedValue captured => Emit(captured.Domain),
            UnionType union when erasing => Unerased(() => EmitUnion(union)),
            UnionType union => EmitUnion(union),
            NamedTupleType named => EmitTuple(named.ElementTypes, keying ? null : named.ElementNames),
            TupleType tuple => EmitTuple(tuple.ElementTypes, elementNames: null),
            FunctionType function => EmitFunction(function),
            MemberType memberType => MapMemberType(memberType),
            EnumType enumType => ShouldQualify(enumType) ? Qualified(enumType) : IdentifierSpelling.Of(enumType.Name),
            PackElementType element => Emit(Specialized(element)),
            TypeParameter typeParameter => EmitParameter(typeParameter),
            RefinedType refined => Emit(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => Emit(aliased),
            ErrorType => EmissionDiagnostics.Fallback("type", nameof(ErrorType), "/* error */"),
            AnonymousType => EmissionDiagnostics.Fallback("type", nameof(AnonymousType), "/* anonymous */"),
            UnknownType => "object",
            _ => type.Name,
        };
    }

    /// <summary>
    /// A value-routed parameter is refused here, the one place every type position passes through, rather
    /// than at each pattern, argument and declaration that can name it: the value route erases it from the
    /// C# parameter list, so no C# type stands for it anywhere. Spelled as its domain so the file stays
    /// readable; the build stops before Roslyn reads it.
    /// </summary>
    private static string EmitParameter(TypeParameter parameter)
    {
        if(!SlotRoutes.IsValueRouted(parameter))
        {
            return DependentCarrierNames.Parameter(parameter);
        }

        EmissionDiagnostics.Refuse(
            BackendDiagnostics.ValueRoutedParameterAsType, new NameValue(parameter.Name), new NameValue(SlotReach.Owner(parameter)));
        return SlotRoutes.Keyword(parameter);
    }

    /// <summary>
    /// An index past the width the specialization fixes is reachable only in code that width rules out --
    /// a tuple pattern or a narrowing guard spelling another width -- and that code must still compile, so
    /// it reads as <c>object</c>, which can hold anything it is never handed.
    /// </summary>
    private static IMistType Specialized(PackElementType element)
    {
        var monomorph = Monomorph.InScope();

        return monomorph?.Element(element.Pack, element.Index)
            ?? (monomorph?.Binds(element.Pack) == true ? UnknownType.Instance : element.Pack);
    }

    /// <summary>
    /// The runtime key an ambient value is filed under. A context is found by EXACT type, and erasing
    /// a pure function type's promise would file a plain function under the key a <c>with</c> clause
    /// requiring a pure one reads -- so a pure function type, at any depth, keys as its own marker.
    /// Optional reference keys also carry a marker because the CLR spelling of an optional reference
    /// is identical to its required form.
    /// </summary>
    public static string EmitContextKey(IMistType type)
    {
        var outer = keying;
        keying = true;

        try
        {
            return Emit(type);
        }
        finally
        {
            keying = outer;
        }
    }

    /// <summary>
    /// <c>var</c> wherever the type mentions an anonymous type, which C# cannot name, and the ordinary
    /// spelling elsewhere so the declaration states what the MODEL resolved rather than what C# infers.
    /// One hook for locals, foreach variables and deconstruction targets, so none misses the check and
    /// emits a file that does not parse.
    /// </summary>
    internal static string EmitInferable(IMistType type)
    {
        return AnonymousReach.Mentions(type) ? "var" : Emit(type);
    }

    /// <summary>
    /// The C# spelling of a tuple where a PATTERN is expected, which is NOT the spelling
    /// <see cref="Emit"/> gives it. C# reads <c>(int, string)</c> in pattern position as a positional
    /// pattern rather than as a type, so a type test emitted through <see cref="Emit"/> silently becomes
    /// a deconstruction OF the scrutinee -- and fails outright on an <c>unknown</c>, which has no
    /// Deconstruct. Naming the ValueTuple is the only spelling C# reads as a type here.
    /// </summary>
    internal static string EmitAsPatternType(IMistType type)
    {
        type = Closed(type);

        if(SlotBases.Answered(type) is { } based)
        {
            return SlotBases.Spelled(based);
        }

        if(type is TypeAlias { AliasedType: { } aliased })
        {
            return EmitAsPatternType(aliased);
        }

        if(type is RefinedType refined)
        {
            return EmitAsPatternType(refined.BaseType);
        }

        var elementTypes = type switch
        {
            NamedTupleType named => named.Underlying.ElementTypes,
            TupleType tuple => tuple.ElementTypes,
            _ => null,
        };

        return elementTypes is null
            ? EmitUnannotated(type)
            : ValueTupleNesting.Spelled([.. Expand(elementTypes).Select(Emit)])
            ;
    }

    /// <summary>
    /// The C# spelling of "a T, or absent": Nullable of T for a value kind, and for a reference kind the
    /// type annotated nullable, null standing for absence. The annotation is the generated project's
    /// nullable context reading the slot as the optional it is; bare, an absent field is CS8618. A kind
    /// that is neither -- an unconstrained type parameter -- stays bare, C# having no spelling of "a T, or
    /// absent" for it at all.
    /// </summary>
    internal static string EmitOptional(IMistType type)
    {
        var name = Emit(type);
        var valueKind = keying ? IsContextValueKind(type) : IsValueKind(type);

        if(keying && !valueKind)
        {
            return $"{TypeNames.Of("MistContext")}.Optional<{name}>";
        }

        return valueKind || (!oblivious && IsReferenceKind(type)) ? $"{name}?" : name;
    }

    /// <summary>
    /// The spelling where C# refuses a nullable reference type outright -- <c>typeof</c>, <c>as</c> and a
    /// pattern's type -- which differs from <see cref="Emit"/> only for an optional reference, spelled bare.
    /// </summary>
    internal static string EmitUnannotated(IMistType type)
    {
        return Unaliased(Closed(type)) is UnionType union && OptionalUnion.InnerType(union) is { } inner && !IsValueKind(inner)
            ? Emit(inner)
            : Emit(type)
            ;
    }

    private static string EmitUnion(UnionType union)
    {
        if(OptionalUnion.InnerType(union) is { } inner)
        {
            return EmitOptional(inner);
        }

        return UnionCarriers.Reference(union);
    }

    private static IMistType Unaliased(IMistType type)
    {
        return type is TypeAlias { AliasedType: { } aliased } ? Unaliased(aliased) : type;
    }

    private static bool IsContextValueKind(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => IsContextValueKind(aliased),
            RefinedType refined => IsContextValueKind(refined.BaseType),
            _ => IsValueKind(type),
        };
    }

    internal static bool IsValueKind(IMistType type)
    {
        return type switch
        {
            StructType => true,
            EnumType => true,
            TupleType => true,
            NamedTupleType => true,
            RefinedType refined => IsValueKind(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => IsValueKind(aliased),
            ConstructedType constructed => IsValueKind(constructed.Definition),
            TypeParameter parameter => HasStructConstraint(parameter),
            _ => false,
        };
    }

    internal static bool IsReferenceKind(IMistType type)
    {
        return type switch
        {
            ClassType or AbstractType or FunctionType or UnknownType => true,
            RefinedType refined => IsReferenceKind(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => IsReferenceKind(aliased),
            ConstructedType constructed => IsReferenceKind(constructed.Definition),
            TypeParameter parameter => parameter.ConstraintsList.Exists(
                constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Class }),
            _ => false,
        };
    }

    // A value-type KEYWORD, never a type constraint that happens to name a struct: C# reads
    // `K?` as Nullable of K only under that guarantee, and spells the same `?` as a reference
    // annotation otherwise -- so a parameter constrained to a struct BY TYPE would take this
    // spelling and not the meaning.
    private static bool HasStructConstraint(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(
            constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable });
    }

    private static string EmitFunction(FunctionType function)
    {
        var spelled = EmitDelegate(function);

        return keying && function.IsPure ? $"{TypeNames.Of("MistContext")}.Pure<{spelled}>" : spelled;
    }

    private static string EmitDelegate(FunctionType function)
    {
        var parameters = Expand(function.ParameterTypes).Select(Emit).ToList();
        DelegateCeiling.Spelled(function, parameters.Count);

        if(OptionalUnion.IsVoid(function.ReturnType))
        {
            return parameters.Count == 0
                ? TypeNames.Of("System.Action")
                : $"{TypeNames.Of("System.Action")}<{string.Join(", ", parameters)}>"
                ;
        }

        parameters.Add(Emit(function.ReturnType));
        return $"{TypeNames.Of("System.Func")}<{string.Join(", ", parameters)}>";
    }

    /// <summary>
    /// C#'s tuple SYNTAX needs at least two elements, so the one and zero cases name ValueTuple
    /// outright. They are reachable: a value pack over a single-element or empty pack is a real type,
    /// and `()` and `(T)` are not.
    /// </summary>
    private static string EmitTuple(IReadOnlyList<IMistType> elementTypes, IReadOnlyList<string?>? elementNames)
    {
        var expanded = Expand(elementTypes);
        var named = ReferenceEquals(expanded, elementTypes) ? elementNames : null;
        var parts = new string[expanded.Count];

        for(var i = 0; i < expanded.Count; i++)
        {
            var spelled = Emit(expanded[i]);

            parts[i] = named is not null && i < named.Count && named[i] is { } name
                ? $"{spelled} {IdentifierSpelling.Of(name)}"
                : spelled
                ;
        }

        return parts.Length switch
        {
            0 => TypeNames.Of("System.ValueTuple"),
            1 => $"{TypeNames.Of("System.ValueTuple")}<{parts[0]}>",
            _ => $"({string.Join(", ", parts)})",
        };
    }

    internal static IReadOnlyList<IMistType>? TupleSlots(IMistType? type)
    {
        return type is not null && Unaliased(Closed(type)) is ITupleType tuple ? Expand(tuple.ElementTypes) : null;
    }

    internal static IReadOnlyList<IMistType> Expand(IReadOnlyList<IMistType> elementTypes)
    {
        if(Monomorph.InScope() is not { } monomorph || !elementTypes.Any(e => e is SpreadType))
        {
            return elementTypes;
        }

        var expanded = new List<IMistType>(elementTypes.Count);

        foreach(var element in elementTypes)
        {
            if(element is SpreadType spread
                && spread.Operand is TypeParameter operand
                && monomorph.Binds(operand))
            {
                expanded.AddRange(monomorph.Expansion(operand));
                continue;
            }

            expanded.Add(element);
        }

        return expanded;
    }

    private static string EmitConstructed(ConstructedType constructed)
    {
        if(SlotLift.Erased(constructed) is { } erased)
        {
            return Emit(erased);
        }

        if(constructed.Enclosing is { } enclosing)
        {
            return EmitNested(constructed, enclosing);
        }

        if(ClrProjection.Name(constructed.Definition) is { } projected)
        {
            return $"{projected}<{string.Join(", ", constructed.TypeArguments.Select(Emit))}>";
        }

        if(LengthErasure.Emit(constructed, Emit) is { } lengthIndexed)
        {
            return lengthIndexed;
        }

        if(TaskProjection.Emit(constructed, Emit) is { } task)
        {
            return task;
        }

        // A construction reaching `unknown` anywhere in its arguments is spelled `dynamic`, NOT
        // `Definition<object, ...>`. Mist admits `MyList<int>` where `MyList<unknown>` is expected
        // because unknown is the top type, and C# class generics are invariant, so the `object`
        // spelling is a type Roslyn refuses to convert into. `dynamic` erases to object with the
        // conversion allowed and dispatches members against the runtime type instead -- which is why
        // the member filtering that makes this sound is a COMPILE-TIME guarantee with nothing
        // enforcing it downstream. A BARE unknown is unaffected and stays `object`.
        // A closing whose dependent slot holds unknown is spelled as the nominal base when it has one, written so
        // or as a member's type reached through such a closing carries it, whose slot has no carrier type to name.
        if(SlotBases.Answered(constructed) is { } based)
        {
            return SlotBases.Spelled(based);
        }

        if(ContainsUnknown(constructed) || ReachesUnknownValue(constructed))
        {
            return "dynamic";
        }

        if(constructed.Definition is ConcreteType { IsIntrinsic: true } intrinsic && ClrSpelling.Spelling(intrinsic) is { } substituted)
        {
            return $"{substituted}<{string.Join(", ", constructed.TypeArguments.Select(Emit))}>";
        }

        if(UnionSpecialization.NameOf(constructed) is { } specializedName)
        {
            return SpellSpecialization(constructed, specializedName, Spelled(constructed, anchorsOnly: true));
        }

        // A variadic construction names the SPECIALIZATION its arity asks for, with the pack
        // spliced into the argument list: C# has no pack, so `Box<[int, string]>` is
        // `Box_2<int, string>` and the declaration it names was emitted for that width alone --
        // unless the family is emitted per instantiation, asked first, which has no per-arity one.
        if(MonomorphReference.Emit(constructed, Emit,
            constructed.Definition is DeclaredType { DeclaringType: DeclaredType owner } ? Qualified(owner) : null) is { } specialized)
        {
            return specialized;
        }

        var baseName = MistType.StripArity(constructed.Definition.Name);
        var args = Spelled(constructed);

        return Qualify(constructed.Definition, baseName, args.Count == 0 ? "" : $"<{string.Join(", ", args)}>");
    }

    /// <summary>
    /// The C# type arguments of a construction: every argument but those of value-routed slots, which
    /// the instance or the call carries instead (<see cref="SlotRoutes"/>).
    /// </summary>
    private static List<string> Spelled(ConstructedType constructed, bool anchorsOnly = false)
    {
        var spelled = new List<string>();
        var whole = spellingCase || SlotAnchors.Whole(constructed);
        spellingCase = false;

        for(var ordinal = 0; ordinal < constructed.TypeArguments.Count; ordinal++)
        {
            if(SlotRoutes.ValueRoutedSlot(constructed.Definition, ordinal) is { } slot)
            {
                if(SlotRoutes.IsAnchored(slot))
                {
                    spelled.Add(whole ? SlotAnchors.Canonical(slot) : SlotAnchors.Carrier(slot, constructed.TypeArguments[ordinal]));
                }
            }
            else if(!anchorsOnly)
            {
                spelled.Add(EmitArgument(constructed.Definition, ordinal, constructed.TypeArguments[ordinal]));
            }
        }

        return spelled;
    }

    /// <summary>
    /// A struct whose slots are anchored is a C# type per refinement, and so is a tuple or function type holding one, while
    /// a box or a union carrier holds every refinement of the type as one. Where a value is erased so, each such closing
    /// it holds through tuples and function types is spelled with its slots' whole-domain carriers: a value is re-encoded
    /// to that spelling where it is erased, and a test names it and re-encodes what it binds.
    /// </summary>
    public static bool IsWholeCase(IMistType constituent)
    {
        return Unaliased(Closed(constituent)) is ConstructedType { Definition: MemberType definition } closing
            && SlotAnchors.Viewed(definition)
            && (!UnionSpecialization.Specializes(definition) || UnionSpecialization.NameOf(closing) is not null);
    }

    public static bool ErasesDifferently(IMistType type)
    {
        if(!HoldsWholeCase(type))
        {
            return false;
        }

        using var quiet = EmissionDiagnostics.Enter(new DiagnosticBag());
        return Emit(type) != EmitErased(type);
    }

    private static bool HoldsWholeCase(IMistType type)
    {
        return Unaliased(Closed(type)) switch
        {
            RefinedType refined => HoldsWholeCase(refined.BaseType),
            ConstructedType => IsWholeCase(type),
            ITupleType tuple => Expand(tuple.ElementTypes).Any(HoldsWholeCase),
            FunctionType function => Expand(function.ParameterTypes).Append(function.ReturnType).Any(HoldsWholeCase),
            _ => false,
        };
    }

    public static string EmitErased(IMistType type)
    {
        using var scope = Erasing();
        return Emit(type);
    }

    public static string EmitOptionalErased(IMistType type)
    {
        using var scope = Erasing();
        return EmitOptional(type);
    }

    public static IDisposable Erasing()
    {
        var outer = erasing;
        erasing = true;
        return new ErasingScope(outer);
    }

    private static string EmitErasedConstructed(ConstructedType constructed)
    {
        spellingCase = IsWholeCase(constructed);
        erasing = false;

        try
        {
            return EmitConstructed(constructed);
        }
        finally
        {
            spellingCase = false;
            erasing = true;
        }
    }

    private static string Unerased(Func<string> spell)
    {
        erasing = false;

        try
        {
            return spell();
        }
        finally
        {
            erasing = true;
        }
    }

    public static string EmitView(ConstructedType closing)
    {
        if(UnionSpecialization.NameOf(closing) is { } specializedName)
        {
            return SpellSpecialization(closing, specializedName, [], suffix: SlotAnchors.Stored);
        }

        var args = new List<string>();

        for(var ordinal = 0; ordinal < closing.TypeArguments.Count; ordinal++)
        {
            if(!IsValueRouted(closing.Definition, ordinal))
            {
                args.Add(EmitArgument(closing.Definition, ordinal, closing.TypeArguments[ordinal]));
            }
        }

        var name = SlotAnchors.ViewName((MemberType)closing.Definition);
        return Qualify(closing.Definition, name, args.Count == 0 ? "" : $"<{string.Join(", ", args)}>");
    }

    private static bool IsValueRouted(IMistType definition, int ordinal)
    {
        return definition is IHasTypeParameters generic
            && ordinal < generic.TypeParametersList.Count
            && SlotRoutes.IsValueRouted(generic.TypeParametersList[ordinal]);
    }

    private static string Qualify(IMistType definition, string name, string arguments)
    {
        if(definition is MemberType { DeclaringType: MemberType declaring })
        {
            return $"{Qualified(declaring)}.{IdentifierSpelling.Of(name)}{arguments}";
        }

        return definition is DeclaredType declared
            ? TypeNames.Of(declared.NamespaceName, name) + arguments
            : IdentifierSpelling.Of(name) + arguments
            ;
    }

    /// <summary>
    /// An enclosing that spells <c>dynamic</c> has no members to name, so the nested type is
    /// <c>dynamic</c> with it.
    /// </summary>
    private static string EmitNested(ConstructedType nested, ConstructedType enclosing)
    {
        if(ArrayEnumeration.Emit(nested, Emit) is { } enumerator)
        {
            return enumerator;
        }

        var outer = Emit(enclosing);

        if(outer == "dynamic")
        {
            return outer;
        }

        if(UnionSpecialization.NameOf(nested) is { } specialized)
        {
            return SpellSpecialization(nested, specialized, Spelled(nested, anchorsOnly: true), outer);
        }

        if(MonomorphReference.Emit(nested, Emit, outer) is { } monomorph)
        {
            return monomorph;
        }

        var segment = IdentifierSpelling.Of(MistType.StripArity(nested.Definition.Name));
        var args = Spelled(nested);

        return args.Count == 0 ? $"{outer}.{segment}" : $"{outer}.{segment}<{string.Join(", ", args)}>";
    }

    private static string SpellSpecialization(
        ConstructedType instance, string name, IReadOnlyList<string> arguments, string? outer = null, string suffix = "")
    {
        var args = arguments.Count == 0 ? "" : $"<{string.Join(", ", arguments)}>";
        if(NestedUnionPlacement.For(instance) is { } placement)
        {
            var container = placement.Construction is { } closing ? Emit(closing) : Qualified(placement.Owner);
            return $"{container}.{placement.Name}{suffix}{args}";
        }

        return outer is null ? Qualify(instance.Definition, name + suffix, args) : $"{outer}.{IdentifierSpelling.Of(name + suffix)}{args}";
    }

    /// <summary>
    /// The one position where a lifted value is spelled as its CARRIER rather than its domain: the
    /// value is what the construction is identified BY, so erasing it would make two fixed buffers of
    /// different lengths one C# type. Array is handled before this and never reaches it.
    /// </summary>
    internal static string EmitArgument(IMistType definition, int ordinal, IMistType argument)
    {
        return definition is IHasTypeParameters generic
            && ordinal < generic.TypeParametersList.Count
            && DependentCarrierNames.SlotCarrier(generic.TypeParametersList[ordinal], argument) is { } carrier
                ? TypeNames.Of("", carrier)
                : Emit(argument);
    }

    internal static bool ContainsUnknown(IMistType type)
    {
        return type switch
        {
            UnknownType => true,
            UnknownValueType => readingBase,
            ConstructedType constructed => constructed.TypeArguments.Where((_, ordinal) => !IsValueRouted(constructed.Definition, ordinal)).Any(ContainsUnknown),
            UnionType union => union.Constituents.Any(ContainsUnknown),
            ITupleType tuple => tuple.ElementTypes.Any(ContainsUnknown),
            FunctionType function =>
                function.ParameterTypes.Any(ContainsUnknown) || ContainsUnknown(function.ReturnType),
            _ => false,
        };
    }

    private static bool HoldsUnknownValue(ConstructedType constructed)
    {
        return constructed.Definition is MemberType definition
            && constructed.TypeArguments.Where((_, ordinal) => ordinal < definition.TypeParametersList.Count
                && definition.TypeParametersList[ordinal].IsDependent
                && !SlotRoutes.IsValueRouted(definition.TypeParametersList[ordinal])).Any(argument => argument is UnknownValueType)
            && SlotBases.Eligible(definition);
    }

    private static bool ReachesUnknownValue(IMistType type)
    {
        return Closed(type) switch
        {
            ConstructedType constructed => HoldsUnknownValue(constructed)
                || constructed.TypeArguments.Where((_, ordinal) => !IsValueRouted(constructed.Definition, ordinal)).Any(ReachesUnknownValue),
            UnionType union => union.Constituents.Any(ReachesUnknownValue),
            ITupleType tuple => tuple.ElementTypes.Any(ReachesUnknownValue),
            FunctionType function => function.ParameterTypes.Any(ReachesUnknownValue) || ReachesUnknownValue(function.ReturnType),
            _ => false,
        };
    }

    private static string MapMemberType(MemberType memberType)
    {
        if(ClrSpelling.Spelling(memberType) is { } substituted)
        {
            return substituted;
        }

        return ShouldQualify(memberType) ? Qualified(memberType) : IdentifierSpelling.Of(memberType.Name);
    }

    /// <summary>
    /// Built segment by segment because <see cref="IMistType.FullyQualifiedName"/> keeps the arity
    /// marker a generic segment is registered under, leaving a nesting path that is not a C# name.
    /// </summary>
    private static string Qualified(DeclaredType type)
    {
        var carried = type is MemberType generic ? generic.TypeParametersList.Where(parameter => !SlotRoutes.IsValueRouted(parameter) || SlotRoutes.IsAnchored(parameter)).ToList() : [];
        var name = MistType.StripArity(type.Name);
        var parameters = carried.Count > 0 ? $"<{string.Join(", ", carried.Select(DependentCarrierNames.Parameter))}>" : "";

        if(type.DeclaringType is DeclaredType declaring)
        {
            return $"{Qualified(declaring)}.{IdentifierSpelling.Of(name)}{parameters}";
        }

        return TypeNames.Of(type.NamespaceName, name) + parameters;
    }

    private static bool ShouldQualify(DeclaredType type)
    {
        // Synthetic types have no declaration to qualify against. An AMBIENT type is named through
        // TypeNames like any other, since EmitUsings writes only what the source imported.
        if(!type.Assembly.HasMistSource && type.Assembly.Kind != MistAssemblyKind.Ambient)
        {
            return false;
        }

        // A generic definition is named through its construction, in EmitConstructed; a bare one
        // keeps its arity marker, having no C# name.
        return !type.Name.Contains('<');
    }

    private sealed record Frame(TypeSubstitution Substitution, Frame? Outer);

    private sealed class SubstitutionScope(Frame? enclosing) : IDisposable
    {
        public void Dispose()
        {
            substituting = enclosing;
        }
    }

    private sealed class ReadingBaseScope(bool outer) : IDisposable
    {
        public void Dispose()
        {
            readingBase = outer;
        }
    }

    private sealed class ObliviousScope(bool outer) : IDisposable
    {
        public void Dispose()
        {
            oblivious = outer;
        }
    }

    private sealed class ErasingScope(bool outer) : IDisposable
    {
        public void Dispose()
        {
            erasing = outer;
        }
    }
}