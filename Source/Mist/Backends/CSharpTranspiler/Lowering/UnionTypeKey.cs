using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class UnionTypeKey
{
    public static string Of(IMistType type, bool keepsRoutedSlots = false, bool keepsPurity = true, bool keepsRefinements = true)
    {
        return Of(type, keepsRoutedSlots, keepsPurity, keepsRefinements, erasesAnchors: true);
    }

    /// <summary>
    /// The order <see cref="UnionType.NormalizeConstituents"/> gives the union once every type with a Standard twin is
    /// written by its Standard name. A refinement sorts by its declared name there, which its key does not start with.
    /// </summary>
    public static IEnumerable<IMistType> Ordered(UnionType union)
    {
        return union.Constituents.Any(NamesARuntimeTwin)
            ? union.Constituents.OrderBy(member => member is RefinedType ? member.FullyQualifiedName : Of(member), StringComparer.Ordinal)
                .ThenBy(member => Of(member, keepsRoutedSlots: true), StringComparer.Ordinal)
            : union.Constituents;
    }

    public static string Spelling(IMistType type)
    {
        return string.Join(",", Declarations(type).Select(declared => declared.FullyQualifiedName));
    }

    private static bool NamesARuntimeTwin(IMistType type)
    {
        return Declarations(type).Any(declared => ClrSpelling.DeclaredName(declared) != declared.FullyQualifiedName);
    }

    private static IEnumerable<DeclaredType> Declarations(IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Declarations(aliased),
            IQualifiedType qualified => Declarations(qualified.ReferentType),
            ConstructedType constructed => (constructed.Enclosing is { } enclosing ? Declarations(enclosing) : [])
                .Concat(Declarations(constructed.Definition)).Concat(constructed.TypeArguments.SelectMany(Declarations)),
            ITupleType tuple => tuple.ElementTypes.SelectMany(Declarations),
            IFunctionType function => function.ParameterTypes.Append(function.ReturnType).SelectMany(Declarations),
            UnionType union => union.Constituents.SelectMany(Declarations),
            LiftedType { Value: TypePackValue pack } => pack.Elements.SelectMany(Declarations),
            DeclaredType declared => [declared],
            _ => [],
        };
    }

    private static string Of(IMistType type, bool keepsRoutedSlots, bool keepsPurity, bool keepsRefinements, bool erasesAnchors)
    {
        string part(IMistType nested)
        {
            return Of(nested, keepsRoutedSlots, keepsPurity, keepsRefinements, erasesAnchors);
        }

        string signature(IMistType nested)
        {
            return Of(nested, keepsRoutedSlots: true, keepsPurity, keepsRefinements: true);
        }

        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => part(aliased),
            IQualifiedType qualified => $"{QualifiedType.Spelling(qualified.Ownership)} ({part(qualified.ReferentType)})",
            RefinedType refined when keepsRefinements => $"refined({part(refined.BaseType)},{refined.FullyQualifiedName},{RefinedConstituentNames.Of(refined)})",
            RefinedType refined => part(refined.BaseType),
            ConstructedType constructed => Construction(constructed, keepsRoutedSlots, keepsPurity, keepsRefinements, erasesAnchors),
            ITupleType tuple => $"({string.Join(",", tuple.ElementTypes.Select(part))})",
            IFunctionType function => $"{(keepsPurity && function.IsPure ? "pure " : "")}func<{string.Join(",", function.ParameterTypes.Append(function.ReturnType).Select(signature))}>",
            UnionType union => $"union({string.Join(",", Ordered(union).Select(member => Of(member, keepsRoutedSlots: true, keepsPurity, keepsRefinements)))})",
            LiftedType { Value: TypePackValue pack } => $"pack({string.Join(",", pack.Elements.Select(part))})",
            LiftedType lifted => $"value({part(lifted.Type)},{DependentCarrierNames.Carrier(lifted.Value) ?? lifted.Name})",
            RefinementArgument refinement => $"slot({Of(refinement.Refinement, keepsRoutedSlots, keepsPurity, keepsRefinements: true, erasesAnchors)})",
            UnknownValueType unknown => $"unknown({part(unknown.Domain)})",
            CapturedValue captured => $"capture({part(captured.Domain)},{captured.Name})",
            DeclaredType declared => Declaration(declared),
            _ => type.FullyQualifiedName,
        };
    }

    private static string Construction(ConstructedType constructed, bool keepsRoutedSlots, bool keepsPurity, bool keepsRefinements, bool erasesAnchors)
    {
        var head = constructed.Enclosing is { } enclosing
            ? $"{Of(enclosing, keepsRoutedSlots, keepsPurity, keepsRefinements, erasesAnchors: false)}+{constructed.Definition.Name}"
            : Of(constructed.Definition, keepsRoutedSlots, keepsPurity, keepsRefinements);
        var arguments = constructed.TypeArguments.Select((argument, ordinal) =>
        {
            if(!keepsRoutedSlots && SlotRoutes.ValueRoutedSlot(constructed.Definition, ordinal) is { } slot)
            {
                if(!SlotRoutes.IsAnchored(slot) || (erasesAnchors && TypeNameEmitter.IsWholeCase(constructed)))
                {
                    return "routed";
                }

                var carrier = SlotAnchors.Whole(constructed) ? SlotAnchors.Canonical(slot, deferred: false) : SlotAnchors.Carrier(slot, argument, deferred: false);
                return $"anchor({carrier})";
            }

            // Entering a constructed type suspends the anchor erasure used by a carrier's payload.
            return Of(argument, keepsRoutedSlots, keepsPurity, keepsRefinements, erasesAnchors: false);
        });

        return $"{head}<{string.Join(",", arguments)}>";
    }

    private static string Declaration(DeclaredType type)
    {
        return type.DeclaringType is DeclaredType owner ? $"{Declaration(owner)}+{type.Name}" : ClrSpelling.DeclaredName(type);
    }
}