using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class UnionTypeKey
{
    public static string Of(IMistType type, bool keepsRoutedSlots = false, bool keepsPurity = true, bool keepsRefinements = true)
    {
        string part(IMistType nested)
        {
            return Of(nested, keepsRoutedSlots, keepsPurity, keepsRefinements);
        }

        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => part(aliased),
            RefinedType refined when keepsRefinements => $"refined({part(refined.BaseType)},{refined.FullyQualifiedName},{RefinedConstituentNames.Of(refined)})",
            RefinedType refined => part(refined.BaseType),
            ConstructedType constructed => Construction(constructed, keepsRoutedSlots, keepsPurity, keepsRefinements),
            ITupleType tuple => $"({string.Join(",", tuple.ElementTypes.Select(part))})",
            IFunctionType function => $"{(keepsPurity && function.IsPure ? "pure " : "")}func<{string.Join(",", function.ParameterTypes.Append(function.ReturnType).Select(part))}>",
            UnionType union => $"union({string.Join(",", union.Constituents.Select(member => Of(member, keepsRoutedSlots: true, keepsPurity, keepsRefinements)))})",
            LiftedType { Value: TypePackValue pack } => $"pack({string.Join(",", pack.Elements.Select(part))})",
            LiftedType lifted => $"value({part(lifted.Type)},{DependentCarrierNames.Carrier(lifted.Value) ?? lifted.Name})",
            RefinementArgument refinement => $"slot({part(refinement.Refinement)})",
            UnknownValueType unknown => $"unknown({part(unknown.Domain)})",
            CapturedValue captured => $"capture({part(captured.Domain)},{captured.Name})",
            DeclaredType declared => Declaration(declared),
            _ => type.FullyQualifiedName,
        };
    }

    private static string Construction(ConstructedType constructed, bool keepsRoutedSlots, bool keepsPurity, bool keepsRefinements)
    {
        var head = constructed.Enclosing is { } enclosing
            ? $"{Of(enclosing, keepsRoutedSlots, keepsPurity, keepsRefinements)}+{constructed.Definition.Name}"
            : Of(constructed.Definition, keepsRoutedSlots, keepsPurity, keepsRefinements);
        var arguments = constructed.TypeArguments.Select((argument, ordinal) =>
        {
            if(!keepsRoutedSlots && SlotRoutes.ValueRoutedSlot(constructed.Definition, ordinal) is { } slot)
            {
                return !SlotRoutes.IsAnchored(slot) || TypeNameEmitter.IsWholeCase(constructed)
                    ? "routed"
                    : Of(argument, keepsRoutedSlots, keepsPurity, keepsRefinements: true);
            }

            return Of(argument, keepsRoutedSlots, keepsPurity, keepsRefinements);
        });

        return $"{head}<{string.Join(",", arguments)}>";
    }

    private static string Declaration(DeclaredType type)
    {
        return type.DeclaringType is DeclaredType owner ? $"{Declaration(owner)}+{type.Name}" : type.FullyQualifiedName;
    }
}