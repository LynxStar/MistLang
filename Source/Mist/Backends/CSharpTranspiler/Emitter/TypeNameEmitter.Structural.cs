using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeNameEmitter
{
    // Keep the open components so an explicit unknown in one position does not erase a substitution in another.
    private static string? EmitOpenStructure(IMistType open, IMistType closed)
    {
        return (open, closed) switch
        {
            (ITupleType tuple, ITupleType) => EmitOpenTuple(tuple),
            (FunctionType function, FunctionType result) => EmitFunction(function, result.ReturnType),
            (UnionType union, UnionType optional) when OptionalUnion.IsOptional(optional) && OptionalUnion.InnerType(union) is { } inner
                => erasing ? Unerased(() => EmitOptional(inner)) : EmitOptional(inner),
            (ConstructedType construction, ConstructedType result) when !erasing && construction.TypeArguments.Count > 0
                => LengthErasure.Emit(result, _ => Emit(construction.TypeArguments[0]))
                    ?? TaskProjection.Emit(result, _ => Emit(construction.TypeArguments[0])),
            _ => null,
        };
    }

    private static string EmitOpenTuple(ITupleType tuple)
    {
        var elements = SubstituteSpreads(tuple.ElementTypes);
        var names = ReferenceEquals(elements, tuple.ElementTypes) ? (tuple as NamedTupleType)?.ElementNames : null;
        return EmitTuple(elements, names);
    }

    private static IReadOnlyList<IMistType> SubstituteSpreads(IReadOnlyList<IMistType> elements)
    {
        List<IMistType>? expanded = null;
        for(var i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            if(element is SpreadType && Closed(element) is SpreadType { Operand: LiftedType { Value: TypePackValue pack } })
            {
                expanded ??= [.. elements.Take(i)];
                expanded.AddRange(pack.Elements);
            }
            else
            {
                expanded?.Add(element);
            }
        }

        return expanded ?? elements;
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
        var closed = Closed(type);
        if(SlotOptionals.Parameter(Unaliased(closed)) is { } parameter)
        {
            return DependentCarrierNames.Parameter(parameter);
        }

        var storage = OptionalStorage(closed);
        var name = Emit(storage ?? type);
        type = storage ?? closed;
        var valueKind = keying ? IsContextValueKind(type) : IsValueKind(type);

        if(keying && !valueKind)
        {
            return $"{TypeNames.Of("MistContext")}.Optional<{name}>";
        }

        if(signing && valueKind)
        {
            return $"{TypeNames.Of("System.Nullable")}<{name}>";
        }

        return valueKind || (!oblivious && IsReferenceKind(type)) ? $"{name}?" : name;
    }

    internal static string EmitOptionalSlot(IMistType declared)
    {
        using var nominal = new NominalArgumentsScope(substituting?.AbstractSignature == true && !ContainsUnknown(declared));
        return EmitOptional(Closed(declared));
    }

    /// <summary>
    /// The spelling where C# refuses a nullable reference type outright -- <c>typeof</c>, <c>as</c> and a
    /// pattern's type -- which differs from <see cref="Emit"/> only for an optional reference, spelled bare.
    /// </summary>
    internal static string EmitUnannotated(IMistType type)
    {
        if(Unaliased(Closed(type)) is UnionType union && OptionalUnion.InnerType(union) is { } inner)
        {
            var storage = OptionalStorage(inner) ?? inner;
            return IsValueKind(storage) ? Emit(type) : Emit(storage);
        }

        return Emit(type);
    }

    private static IMistType? OptionalStorage(IMistType type)
    {
        return AppliedSlotLifts.Erased(Unaliased(type), optional: true);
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

    // A type parameter's test holds for a present value alone in the C# generic, and a copy that closes it with an optional keeps that.
    internal static IMistType? PresentOnly(IMistType type)
    {
        return OptionalUnion.IsOptional(Unaliased(type)) ? null : OptionalUnion.InnerType(Unaliased(Closed(type)));
    }

    internal static bool IsValueKind(IMistType type)
    {
        return type switch
        {
            IQualifiedType qualified => IsValueKind(qualified.ReferentType),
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
            IQualifiedType qualified => IsReferenceKind(qualified.ReferentType),
            ClassType or AbstractType or FunctionType or UnknownType => true,
            RefinedType refined => IsReferenceKind(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => IsReferenceKind(aliased),
            ConstructedType constructed => IsReferenceKind(constructed.Definition),
            TypeParameter parameter => parameter.ConstraintsList.Exists(
                constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Class }),
            _ => false,
        };
    }

    /// <summary>
    /// Also sees a parameter bounded by a class, which <see cref="IsReferenceKind"/> leaves out because its answer decides
    /// how <c>T?</c> is spelled. An abstract bound proves nothing, since a struct may satisfy it.
    /// </summary>
    internal static bool IsHeldByReference(IMistType type)
    {
        return IsReferenceKind(type) || type switch
        {
            IQualifiedType qualified => IsHeldByReference(qualified.ReferentType),
            RefinedType refined => IsHeldByReference(refined.BaseType),
            TypeAlias { AliasedType: { } aliased } => IsHeldByReference(aliased),
            TypeParameter parameter => parameter.ConstraintsList.OfType<TypeConstraint>().Any(constraint => IsClassBound(constraint.ConstraintType)),
            _ => false,
        };
    }

    private static bool IsClassBound(IMistType bound)
    {
        return OwnedTypes.Unwrapped(bound) switch
        {
            TypeParameter parameter => IsHeldByReference(parameter),
            var type => PurityJudge.DefinitionOf(type) is ClassType,
        };
    }

    // Only a keyword counts, never a type constraint that names a struct: C# reads `K?` as Nullable
    // of K under the keyword alone, and as a reference annotation otherwise.
    private static bool HasStructConstraint(TypeParameter parameter)
    {
        return parameter.ConstraintsList.Exists(
            constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable });
    }

    private static string EmitFunction(FunctionType function, IMistType? closedReturn = null)
    {
        var spelled = EmitDelegate(function, closedReturn);

        return keying && function.IsPure ? $"{TypeNames.Of("MistContext")}.Pure<{spelled}>" : spelled;
    }

    private static string EmitDelegate(FunctionType function, IMistType? closedReturn = null)
    {
        var types = closedReturn is null ? function.ParameterTypes : SubstituteSpreads(function.ParameterTypes);
        var parameters = Expand(types).Select(Emit).ToList();
        DelegateCeiling.Spelled(function, parameters.Count);

        return SpellDelegate(parameters, OptionalUnion.IsVoid(closedReturn ?? function.ReturnType) ? null : Emit(function.ReturnType));
    }

    private static string SpellDelegate(IReadOnlyList<string> parameters, string? result)
    {
        return result is not null ? $"{TypeNames.Of("System.Func")}<{string.Join(", ", parameters.Append(result))}>"
            : parameters.Count == 0 ? TypeNames.Of("System.Action")
            : $"{TypeNames.Of("System.Action")}<{string.Join(", ", parameters)}>";
    }

    /// <summary>
    /// The C# type a generic emitted once declares for a slot of one closing: the nominal closing where the slot names a
    /// parameter of the generic, and what every caller spells anywhere else, as for a closing with <c>unknown</c> written out there.
    /// </summary>
    public static string EmitDeclared(IMistType declared, IMistType closed)
    {
        return (Unaliased(declared), Unaliased(Closed(closed))) switch
        {
            (FunctionType written, FunctionType function) when written.ParameterTypes.Count == function.ParameterTypes.Count
                => SpellDelegate([.. written.ParameterTypes.Zip(function.ParameterTypes, EmitDeclared)],
                    OptionalUnion.IsVoid(function.ReturnType) ? null : EmitDeclared(written.ReturnType, function.ReturnType)),
            (ITupleType written, ITupleType tuple) when written.ElementTypes.Count == tuple.ElementTypes.Count && tuple.ElementTypes.Count > 1
                => $"({string.Join(", ", written.ElementTypes.Zip(tuple.ElementTypes, EmitDeclared))})",
            (UnionType written, UnionType union) when OptionalUnion.InnerType(written) is { } slot && OptionalUnion.InnerType(union) is { } inner && Unaliased(slot) is IFunctionType or ITupleType
                => $"{EmitDeclared(slot, inner)}?",
            var (written, held) => DynamicOperands.TakesNominal(written) ? EmitNominal(held) : Emit(held),
        };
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
            _ when signing => ValueTupleNesting.Spelled(parts),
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
}