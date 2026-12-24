using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Ref-structs Requirement 3.6 refuses even computed properties in non-ref classes and structs;
/// static properties in a ref struct are refused only when backed by storage. A hole formats its value as an
/// object, except a span of characters, which is appended as text without leaving the stack, and a ref struct
/// whose own implicit conversion C# applies first, which formats the result instead; several with none preferred are
/// an ambiguous conversion (cast-operators Requirements 7.6 and 13.5). A type slot takes its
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

    public static MistDiagnostic? Hole(IMistType type, TypeInterner? interner = null)
    {
        if(!RefStructs.Is(type) || RefStructText.IsCharacters(type) || RefStructText.InHole(type, interner) is not null)
        {
            return null;
        }

        return Assignability.JudgeSelection(RefStructText.Rivals(type).Count) ?? ProgramAnalysisDiagnostics.RefStructBoxed;
    }

    public static MistDiagnostic? Receiver(IMistType receiver, ExtensionBlock? block, TypeInterner interner)
    {
        return block is { ResolvedReceiverType: { } extended } && ConversionClassifier.Normalized(extended, interner) is UnionType
            ? Assignability.Boxing(receiver, extended, interner) : null;
    }

    /// <summary>
    /// The type an extension takes its receiver as, or null where C# may run a member of the receiver instead: a .NET
    /// extension, which a span's own method can stand in for, and one with the shape of a member of <c>object</c>.
    /// </summary>
    public static IMistType? Extended(Method? method)
    {
        return method is { Modifiers.IsStatic: false, DeclaringBlock: { DeclarationNode: not null, ResolvedReceiverType: { } declared } }
            && (method.Name, method.ParametersList.Count) is not (("ToString", 0) or ("GetHashCode", 0) or ("Equals", 1))
                ? method.BlockClosing.Apply(declared, interner: null)
                : null;
    }

    public static IMistType? Extended(ExtensionPropertyAccessExpression access)
    {
        return access.Block?.ResolvedReceiverType is { } declared ? (access.BlockClosing ?? TypeSubstitution.Empty).Apply(declared, interner: null) : null;
    }

    public static bool HoldsReceiver(FunctionReferenceExpression group)
    {
        return !group.Method.Modifiers.IsStatic && (group.Method.DeclaringType is not null || group.Method.ReceiverBlock is not null);
    }

    public static bool Boxes(IMistType target)
    {
        var taken = Requirement.Unrefined(target);
        return taken is UnknownType || (taken is ConstructedType constructed ? constructed.Definition : taken) is AbstractType;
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