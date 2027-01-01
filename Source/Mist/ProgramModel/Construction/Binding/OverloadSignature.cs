using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// Whether two overloads have the same signature: as many type parameters of their own, and position
/// by position the same passing and the same parameter type. Between two methods Mist declares,
/// <see cref="Repeats"/> also asks for the same constraints, which <see cref="Of"/> leaves out. Duplicates within one type,
/// redeclarations of inherited members and hiding all ask it here; each caller picks the two members and
/// reads an inherited one through the substitution that reaches it, since a member hides what the
/// deriving type sees. A refinement reads as its base, as applicability reads it; a member's own type
/// parameter reads as its position, so a Take over its own T repeats an equally constrained Take over its own U while a
/// parameter of the declaring type stays itself. Mist declaration checks distinguish reference from
/// value passing, while CLR override lookup and conformance mapping require the exact direction.
/// The type is walked rather than read as one qualified name, because a construction spells its arguments by simple name, and
/// <see cref="OverloadFailure.DescribeSignatures"/> spells every type that way. A signature naming an
/// unresolved type is null and repeats nothing: that mistake is reported where the type is written.
/// </summary>
internal static class OverloadSignature
{
    public static string? Of(IOverload overload, TypeSubstitution substitution, TypeInterner? interner, bool exactPassing = false)
    {
        var own = overload.TypeParametersList;
        var closed = ValuePack.Expand(overload.ParametersList, substitution, interner);

        if(Each(closed.Select(parameter => parameter.Type), own) is not { } types)
        {
            return null;
        }

        var parameters = types.Select((type, i) => closed[i].Modifier switch
        {
            { IsRef: false } => type,
            { Direction: ByRefDirection.In } when exactPassing => $"in {type}",
            { Direction: ByRefDirection.Out } when exactPassing => $"out {type}",
            _ => $"ref {type}",
        });

        return $"{own.Count}({string.Join(", ", parameters)})";
    }

    internal static IEnumerable<string> Conditions(IOverload method, TypeSubstitution? closing = null)
    {
        var slots = method is Method declared ? method.TypeParametersList.Concat(declared.EnclosingConditions) : method.TypeParametersList;
        return slots.SelectMany(parameter => parameter.ConstraintsList.Select(constraint => slot(parameter) + constraint switch
        {
            TypeConstraint bound => $":type:{render(bound.ConstraintType)}",
            ConstructorConstraint constructor => $":new:{string.Join(",", constructor.ParameterTypes.Select(render))}",
            _ => $":{constraint.Kind}",
        })).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

        string? render(IMistType type)
        {
            return Render(closing is null ? type : closing.Apply(type, interner: null), method.TypeParametersList);
        }

        string slot(TypeParameter parameter)
        {
            return parameter.EnclosingParameter is not { } enclosing ? $"{parameter.Ordinal}"
                : closing is null ? $"outer:{parameter.Ordinal}"
                : $"outer:{render(enclosing)}";
        }
    }

    public static bool Repeats(
        IOverload later, IOverload earlier, TypeSubstitution? inherited = null, TypeInterner? interner = null)
    {
        return later.DeclarationNode is not null
            && earlier.DeclarationNode is not null
            && Of(later, TypeSubstitution.Empty, null) is { } signature
            && signature == Of(earlier, inherited ?? TypeSubstitution.Empty, interner)
            && (later is not Method || earlier is not Method
                || Conditions(later, inherited is null ? null : TypeSubstitution.Empty).SequenceEqual(Conditions(earlier, inherited)));
    }

    /// <summary>
    /// <see cref="Repeats"/> against a projected member, which has no declaration node. Only when
    /// <paramref name="slot"/> asks it to match a CLR slot does a parameter Mist spells <c>object</c>,
    /// <c>unknown</c> or its optional, repeat a projected <c>System.Object</c> one, because <c>object</c>
    /// resolves to <c>unknown</c> and a fill of <c>Object.Equals</c> must not hide instead; a redeclaration
    /// asks without it (clr-slot-filling Requirement 6.4). An optional reference repeats the reference in both
    /// questions: the CLR has one type for the two, so the member would hide the projected one.
    /// </summary>
    public static bool RepeatsProjected(
        IOverload later, IOverload earlier, TypeSubstitution inherited, TypeInterner? interner, bool slot)
    {
        if(later.DeclarationNode is null || later.TypeParametersList.Count != earlier.TypeParametersList.Count)
        {
            return false;
        }

        var mine = ValuePack.Expand(later.ParametersList, TypeSubstitution.Empty, null);
        var theirs = ValuePack.Expand(earlier.ParametersList, inherited, interner);

        return mine.Count == theirs.Count
            && mine.Zip(theirs).All(pair => pair.First.Modifier.IsRef == pair.Second.Modifier.IsRef
                && (!slot || !pair.First.Modifier.IsRef || pair.First.Modifier.Direction == pair.Second.Modifier.Direction)
                && ((slot && StandsForObject(pair.First.Type, pair.Second.Type))
                    || (Render(Projected(pair.First.Type, pair.Second.Type), later.TypeParametersList) is { } type
                        && type == Render(pair.Second.Type, earlier.TypeParametersList))));
    }

    public static string? ExtensionReceiver(ExtensionBlock block)
    {
        return block.ResolvedReceiverType is { } receiver
            && Render(receiver, [], block.TypeParametersList) is { } rendered
            ? rendered
            : null;
    }

    public static string? ExtensionMethod(ExtensionBlock block, IOverload method)
    {
        if(Each(method.ParametersList.Select(parameter => parameter.Type), method.TypeParametersList, block.TypeParametersList) is not { } types)
        {
            return null;
        }

        var parameters = types.Select((type, i) => method.ParametersList[i].Modifier.IsRef ? $"ref {type}" : type);
        return $"{method.TypeParametersList.Count}({string.Join(", ", parameters)})";
    }

    public static string? TypeOf(IMistType type, List<TypeParameter>? own = null)
    {
        return Render(type, own ?? []);
    }

    private static IMistType Projected(IMistType mine, IMistType projected)
    {
        return !OptionalUnion.ContainsVoid(ConversionRelation.Unrefined(projected))
            && OptionalUnion.InnerType(ConversionRelation.Unrefined(mine)) is { } inner && ClrInboundLifting.HoldsNull(inner) ? inner : mine;
    }

    private static bool StandsForObject(IMistType mine, IMistType projected)
    {
        return (ConversionRelation.Unrefined(mine) is UnknownType || OptionalUnion.InnerType(mine) is UnknownType)
            && projected is ClassType { FullyQualifiedName: "System.Object", Assembly.Kind: MistAssemblyKind.Ambient };
    }

    private static string? Render(IMistType type, List<TypeParameter> own, List<TypeParameter>? block = null)
    {
        return ConversionRelation.Unrefined(type) switch
        {
            ErrorType => null,
            AssociatedType associated => RenderAssociated(associated, own, block),
            TypeParameter parameter when own.FindIndex(declared => ReferenceEquals(declared, parameter)) is var position and >= 0 => block is null ? $"#{position}" : $"#m{position}",
            TypeParameter parameter when block is not null && block.FindIndex(declared => ReferenceEquals(declared, parameter)) is var position and >= 0 => $"#b{position}",
            TypeParameter when block is not null => null,
            NamedTupleType named => Render(named.Underlying, own, block),
            TupleType tuple => Each(tuple.ElementTypes, own, block) is { } elements ? $"({string.Join(", ", elements)})" : null,
            UnionType union => Each(union.Constituents, own, block) is { } constituents ? string.Join(" | ", constituents.Order(StringComparer.Ordinal)) : null,
            FunctionType function => Each(function.TypeArgumentsInSourceOrder(), own, block) is { } arguments ? $"func<{string.Join(", ", arguments)}>" : null,
            ConstructedType { Enclosing: { } enclosing } nested => Render(enclosing, own, block) is { } outer ? Constructed($"{outer}.{MistType.StripArity(nested.Definition.Name)}", nested, own, block) : null,
            ConstructedType constructed => Constructed(constructed.Definition.FullyQualifiedName, constructed, own, block),
            var unrefined => unrefined.FullyQualifiedName,
        };
    }

    private static string? RenderAssociated(AssociatedType type, List<TypeParameter> own, List<TypeParameter>? block)
    {
        var receiver = Render(type.Receiver, own, block);
        var arguments = Each(type.Arguments, own, block);
        return receiver is null || arguments is null
            ? null : $"{receiver}.{type.Slot.FullyQualifiedName}<{string.Join(", ", arguments)}>";
    }

    private static string? Constructed(string name, ConstructedType constructed, List<TypeParameter> own, List<TypeParameter>? block = null)
    {
        return constructed.TypeArguments.Count == 0 ? name
            : Each(constructed.TypeArguments, own, block) is { } arguments ? $"{name}<{string.Join(", ", arguments)}>"
            : null;
    }

    private static List<string>? Each(IEnumerable<IMistType> types, List<TypeParameter> own, List<TypeParameter>? block = null)
    {
        var rendered = new List<string>();

        foreach(var type in types)
        {
            if(Render(type, own, block) is not { } one)
            {
                return null;
            }

            rendered.Add(one);
        }

        return rendered;
    }
}