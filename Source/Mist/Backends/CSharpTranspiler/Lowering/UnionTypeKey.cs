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
            UnionType union => $"union({string.Join(",", union.Constituents.Select(member => Of(member, keepsRoutedSlots: true, keepsPurity, keepsRefinements)))})",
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