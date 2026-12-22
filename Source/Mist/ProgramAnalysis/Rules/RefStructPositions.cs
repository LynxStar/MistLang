using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Ref-structs Requirement 3.6 refuses even computed properties in non-ref classes and structs;
/// static properties in a ref struct are refused only when backed by storage. A hole formats its value as an
/// object, except a span of characters, which is appended as text without leaving the stack, and a ref struct
/// whose own implicit conversion C# applies first, which formats the result instead. A type slot takes its
/// filler as a type argument (Requirement 3.7); one with type parameters of its own stands for its bound.
/// </summary>
internal static class RefStructPositions
{
    public static MistDiagnostic? Field(MemberType container, Field field)
    {
        if(!RefStructs.Is(field.Type))
        {
            return null;
        }

        if(field.Modifiers.IsStatic)
        {
            return ProgramAnalysisDiagnostics.RefStructStaticStorage;
        }

        return container is StructType { IsRef: true } ? null : ProgramAnalysisDiagnostics.RefStructField;
    }

    public static MistDiagnostic? Property(MemberType container, Property property)
    {
        if(!RefStructs.Is(property.Type))
        {
            return null;
        }

        if(container is ConcreteType and not StructType { IsRef: true })
        {
            return ProgramAnalysisDiagnostics.RefStructProperty;
        }

        return property.Modifiers.IsStatic && property.HasBackingStorage ? ProgramAnalysisDiagnostics.RefStructStaticStorage : null;
    }

    public static MistDiagnostic? Slot(TypeSlot slot, IMistType filler)
    {
        return slot.TypeParametersList.Count == 0 && RefStructs.Is(filler) ? ProgramAnalysisDiagnostics.RefStructTypeArgument : null;
    }

    public static MistDiagnostic? Hole(IMistType type)
    {
        return Boxes(type) && !ConversionRelation.DeclaredOn(Requirement.Unrefined(type)).Any(conversion => conversion.Operator.IsImplicit && !Boxes(conversion.Result))
            ? ProgramAnalysisDiagnostics.RefStructBoxed
            : null;
    }

    private static bool Boxes(IMistType type)
    {
        return RefStructs.Is(type) && !IsText(type);
    }

    private static bool IsText(IMistType type)
    {
        return FrameScopes.IsSpan(type)
            && Requirement.Unrefined(type) is ConstructedType { TypeArguments: [var element, ..] }
            && Requirement.Unrefined(element) is MistType { FullyQualifiedName: var name }
            && name == WellKnownTypes.Char.FullyQualifiedName;
    }

    public static (string Position, string Reason) Element(CompositeKind kind)
    {
        return kind switch
        {
            CompositeKind.Tuple => ("a tuple element", "a tuple holds its elements as type arguments, which a ref struct cannot be"),
            CompositeKind.Array => ("an array element", "an array keeps its elements on the heap"),
            _ => throw new InvalidOperationException($"ICE: a {kind} has constituents, not elements."),
        };
    }
}