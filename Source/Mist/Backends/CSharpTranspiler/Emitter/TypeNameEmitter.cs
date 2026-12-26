using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeNameEmitter
{
    public const string Dynamic = "dynamic";

    [ThreadStatic]
    private static Frame? substituting;

    [ThreadStatic]
    private static Dictionary<string, string>? opened;

    [ThreadStatic]
    private static bool keying;

    [ThreadStatic]
    private static bool filing;

    [ThreadStatic]
    private static bool oblivious;

    [ThreadStatic]
    private static bool readingBase;

    [ThreadStatic]
    private static bool readingErased;

    [ThreadStatic]
    private static bool unnamed;

    [ThreadStatic]
    private static bool signing;

    [ThreadStatic]
    private static bool spellingCase;

    [ThreadStatic]
    private static bool erasing;

    [ThreadStatic]
    private static bool nominalArguments;

    [ThreadStatic]
    private static bool asking;

    /// <summary>
    /// Spells every type parameter bound by <paramref name="substitution"/> as its argument for the
    /// scope's duration: how a member inherited from a generic base is written inside the struct that
    /// absorbed it, where the base's parameters are not in scope and its arguments are.
    /// </summary>
    public static IDisposable Substituting(TypeSubstitution substitution, bool abstractSignature = false)
    {
        var enclosing = substituting;
        substituting = new Frame(UnionSpecialization.Shared(substitution).Settled(), enclosing, abstractSignature);
        return new SubstitutionScope(enclosing);
    }

    /// <summary>
    /// Spells each of <paramref name="parts"/> as the type parameter the declaration being written has in its place.
    /// </summary>
    public static IDisposable Opening(IReadOnlyList<IMistType> parts)
    {
        var outer = opened;
        opened = parts.Count == 0 ? outer : parts.Index().ToDictionary(part => part.Item.FullyQualifiedName, part => $"ǀConfined{part.Index}", StringComparer.Ordinal);
        return new OpeningScope(outer);
    }

    public static bool IsOpened(IMistType part)
    {
        return opened?.ContainsKey(part.FullyQualifiedName) == true;
    }

    public static IDisposable Unsubstituted()
    {
        var enclosing = substituting;
        substituting = null;
        return new SubstitutionScope(enclosing);
    }

    /// <summary>
    /// Spells types as the nominal base <see cref="SlotBases"/> gives a declaration reads them: a closing the base
    /// answers is the base, and any other closing holding an unknown dependent argument is <c>dynamic</c>.
    /// </summary>
    public static IDisposable ReadingBase(bool erased = false)
    {
        var outer = (readingBase, readingErased);
        (readingBase, readingErased) = (true, erased);
        return new ReadingBaseScope(outer.readingBase, outer.readingErased);
    }

    /// <summary>
    /// A function, an array or a union that holds <c>unknown</c>, or a tuple with one inside: C# converts none of them from the
    /// one over a type parameter, so a member reached through an erased base answers it whole as <c>dynamic</c>, the object
    /// itself, as a view no base answers does.
    /// </summary>
    internal static bool IsReshaped(IMistType type)
    {
        return Closed(type) switch
        {
            FunctionType or UnionType => ContainsUnknown(Closed(type)),
            ITupleType tuple => tuple.ElementTypes.Any(IsReshaped),
            var closed => Indexability.ArrayElement(closed) is { } element && ContainsUnknown(element),
        };
    }

    public static IDisposable Oblivious()
    {
        var outer = oblivious;
        oblivious = true;
        return new ObliviousScope(outer);
    }

    /// <summary>
    /// Spells every type C# reads as one in a signature the same way, whichever of its names Mist wrote: no nullable
    /// annotation, no tuple element name, <c>object</c> for <c>dynamic</c>, and the CLR struct a <c>?</c> or a tuple stands for.
    /// </summary>
    public static IDisposable Signing()
    {
        var outer = (oblivious, unnamed, signing);
        (oblivious, unnamed, signing) = (true, true, true);
        return new SigningScope(outer);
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
        IReadOnlyList<IMistType> typeArguments, IReadOnlyList<TypeParameter>? parameters, out int specializedCount, string? declaredName = null)
    {
        specializedCount = 0;
        if(UnionSpecialization.MethodDeclaring(parameters) is not { } method)
        {
            return null;
        }

        var copied = UnionSpecialization.ParametersOf(method).Count;
        var closed = typeArguments.TakeLast(copied).Select(Closed).ToList();
        if(closed.Count != copied || !UnionSpecialization.IsClosed(closed))
        {
            return null;
        }

        specializedCount = closed.Count;
        return declaredName is not null && QualifiedCall.IsHidden(declaredName, method)
            ? UnionSpecialization.Name(declaredName, closed)
            : UnionSpecialization.Name(method, closed);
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
        var abstractSignature = substituting?.AbstractSignature == true;
        if(abstractSignature && type is AssociatedType applied && !UnionSpecialization.Closes(applied) && AppliedSlotLifts.Erased(applied) is { } declared)
        {
            // The interface declares the bound however the receiver is closed.
            return Emit(declared);
        }

        if(abstractSignature && OptionalUnion.InnerType(type) is AssociatedType inner && !UnionSpecialization.Closes(inner)
            && AppliedSlotLifts.Erased(inner, optional: true) is { } bound)
        {
            return EmitOptional(bound);
        }

        using var nominal = new NominalArgumentsScope(abstractSignature && !ContainsUnknown(type) && !UnionSpecialization.IsOverCopied(type));
        var closed = Closed(type);
        if(abstractSignature && !nominalArguments && !ReferenceEquals(type, closed) && EmitOpenStructure(type, closed) is { } spelling)
        {
            return spelling;
        }

        if(UnionSpecialization.SpecializeAll && type is FunctionType written && closed is FunctionType filled
            && !OptionalUnion.IsVoid(written.ReturnType) && OptionalUnion.IsVoid(filled.ReturnType))
        {
            // A result parameter filled with void is the value Standard.Void in the copy's body, so its delegate still returns one.
            return SpellDelegate([.. Expand(filled.ParameterTypes).Select(Emit)], Emit(filled.ReturnType));
        }

        type = closed;
        if(opened?.GetValueOrDefault(type.FullyQualifiedName) is { } parameter)
        {
            return parameter;
        }

        if(readingErased && IsReshaped(type))
        {
            return Dynamic;
        }

        return type switch
        {
            IQualifiedType qualified => Emit(qualified.ReferentType),
            ConstructedType constructed when erasing => EmitErasedConstructed(constructed),
            ConstructedType constructed => EmitConstructed(constructed),
            LiftedType lifted => Emit(lifted.Type),
            UnknownValueType unknownValue => Emit(unknownValue.Domain),
            CapturedValue captured => Emit(captured.Domain),
            UnionType union when erasing => Unerased(() => EmitUnion(union)),
            UnionType union => EmitUnion(union),
            NamedTupleType named => EmitTuple(named.ElementTypes, keying || unnamed ? null : named.ElementNames),
            TupleType tuple => EmitTuple(tuple.ElementTypes, elementNames: null),
            FunctionType function => EmitFunction(function),
            MemberType memberType => MapMemberType(memberType),
            EnumType enumType => ShouldQualify(enumType) ? Qualified(enumType) : IdentifierSpelling.Of(enumType.Name),
            PackElementType element => Emit(Specialized(element)),
            AssociatedType associated when AppliedSlotLifts.Erased(associated) is { } erased => Emit(erased),
            TypeParameter typeParameter => EmitParameter(typeParameter),
            RefinedType refined => Emit(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => Emit(aliased),
            ErrorType => EmissionDiagnostics.Fallback("type", nameof(ErrorType), "/* error */"),
            AnonymousType anonymous => anonymousParameter?.Invoke(anonymous)
                ?? EmissionDiagnostics.Fallback("type", nameof(AnonymousType), "/* anonymous */"),
            UnknownType => "object",
            _ => type.Name,
        };
    }

    public static string EmitNominal(IMistType type)
    {
        using var nominal = new NominalArgumentsScope(required: true);
        return Emit(type);
    }

    public static string EmitBase(IMistType type)
    {
        using var nominal = new NominalArgumentsScope(required: true);
        return EmitNamed(type);
    }

    public static string EmitAsked(IMistType closing)
    {
        asking = true;

        try
        {
            return EmitNominal(closing);
        }
        finally
        {
            asking = false;
        }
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
        if(UnionSpecialization.SpecializeAll && Closed(element.Pack) is LiftedType { Value: TypePackValue })
        {
            // A copy closes the pack itself, so an element still open here lies past that closing's width.
            return UnknownType.Instance;
        }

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
        var outer = filing;
        filing = true;

        try
        {
            using var nominal = new NominalArgumentsScope(required: true);
            return EmitKeyed(type);
        }
        finally
        {
            filing = outer;
        }
    }

    internal static string EmitKeyed(IMistType type)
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
    /// A type without its tuple element names. C# lets one member implement interface members whose tuples are named
    /// differently only when its own signature names no element (CS8141).
    /// </summary>
    public static string EmitUnnamed(IMistType type)
    {
        var outer = unnamed;
        unnamed = true;

        try
        {
            return Emit(type);
        }
        finally
        {
            unnamed = outer;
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
    /// C# reads <c>(int, string)</c> in pattern position as a positional pattern, so a type test spelled by
    /// <see cref="Emit"/> silently becomes a deconstruction of the scrutinee, and fails outright on an
    /// <c>unknown</c>, which has no Deconstruct. Only naming the ValueTuple reads as a type here.
    /// </summary>
    internal static string EmitAsPatternType(IMistType type)
    {
        type = PresentOnly(type) ?? Closed(type);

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

        if(type is IQualifiedType qualified)
        {
            return EmitAsPatternType(qualified.ReferentType);
        }

        var elementTypes = type switch
        {
            NamedTupleType named => named.Underlying.ElementTypes,
            TupleType tuple => tuple.ElementTypes,
            _ => null,
        };

        if(elementTypes is not null)
        {
            return ValueTupleNesting.Spelled([.. Expand(elementTypes).Select(Emit)]);
        }

        return UnknownClosings.Of(type) is null ? EmitUnannotated(type) : Emit(UnknownType.Instance);
    }

    internal static bool ContainsUnknown(IMistType type, bool includeUnknownType = true)
    {
        bool contains(IMistType nested)
        {
            return ContainsUnknown(nested, includeUnknownType);
        }

        return type switch
        {
            UnknownType => includeUnknownType,
            UnknownValueType => readingBase,
            ConstructedType constructed => constructed.TypeArguments.Where((_, ordinal) => !IsValueRouted(constructed.Definition, ordinal)).Any(contains),
            UnionType union => union.Constituents.Any(contains),
            ITupleType tuple => tuple.ElementTypes.Any(contains),
            FunctionType function => function.ParameterTypes.Any(contains) || contains(function.ReturnType),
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

    /// <summary>Whether C# has a name for the type, which it has not for a closing holding <c>unknown</c>.</summary>
    internal static bool IsNamed(IMistType type)
    {
        return !ContainsUnknown(Closed(type)) && !ReachesUnknownValue(type);
    }

    internal static bool ReachesUnknownValue(IMistType type)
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
        if(signing && memberType.FullyQualifiedName == "System.Object")
        {
            return Emit(UnknownType.Instance);
        }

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
    internal static string Qualified(DeclaredType type)
    {
        var carried = type is IHasTypeParameters generic ? generic.TypeParametersList.Where(parameter => !SlotRoutes.IsValueRouted(parameter) || SlotRoutes.IsAnchored(parameter)).ToList() : [];
        var expansions = MonomorphReference.Expansions(carried);
        var name = expansions.Count == 0 ? MistType.StripArity(type.Name) : MonomorphSet.SpecializedName(type.Name, [.. expansions.Values.Select(expansion => expansion.Count)]);
        var spelled = carried.SelectMany(parameter => expansions.GetValueOrDefault(parameter) ?? [parameter]).Concat(SlotLift.Synthesized(carried)).ToList();
        var parameters = spelled.Count > 0 ? $"<{string.Join(", ", spelled.Select(DependentCarrierNames.Parameter))}>" : "";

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

    private readonly struct NominalArgumentsScope : IDisposable
    {
        private readonly bool outer;

        public NominalArgumentsScope(bool required)
        {
            outer = nominalArguments;
            nominalArguments |= required;
        }

        public void Dispose()
        {
            nominalArguments = outer;
        }
    }

    private sealed record Frame(TypeSubstitution Substitution, Frame? Outer, bool AbstractSignature);

    private sealed class SubstitutionScope(Frame? enclosing) : IDisposable
    {
        public void Dispose()
        {
            substituting = enclosing;
        }
    }

    private sealed class OpeningScope(Dictionary<string, string>? outer) : IDisposable
    {
        public void Dispose()
        {
            opened = outer;
        }
    }

    private sealed class ReadingBaseScope(bool outer, bool erased) : IDisposable
    {
        public void Dispose()
        {
            (readingBase, readingErased) = (outer, erased);
        }
    }

    private sealed class ObliviousScope(bool outer) : IDisposable
    {
        public void Dispose()
        {
            oblivious = outer;
        }
    }

    private sealed class SigningScope((bool Oblivious, bool Unnamed, bool Signing) outer) : IDisposable
    {
        public void Dispose()
        {
            (oblivious, unnamed, signing) = outer;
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