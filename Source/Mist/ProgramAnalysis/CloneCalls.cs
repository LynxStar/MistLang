using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Which <c>Clone()</c> calls give a value nothing else holds (ownership-v3 Requirements 6.3 and 6.4). The
/// <c>IClonable</c> slot is trusted because every filler is verified: an ordinary one by the freshness rule of
/// Requirement 6.2, an owned one by its owned return and the conformance rule that demands it.
/// </summary>
internal static class CloneCalls
{
    public static bool IsSlot(Method method)
    {
        var declared = method.SourceDeclaration ?? method;

        return IsClone(declared) && declared.DeclaringType is AbstractType declaring
            && string.Equals(declaring.FullyQualifiedName, WellKnownTypes.IClonable.FullyQualifiedName, StringComparison.Ordinal);
    }

    public static bool IsTrusted(Method method)
    {
        var declared = method.SourceDeclaration ?? method;

        if(!IsClone(declared) || declared.Modifiers.IsClrProjected || declared.Modifiers.IsAsync)
        {
            return false;
        }

        return declared.IsDerivedClone || IsSlot(declared)
            || (declared is { Body: not null } && (declared.DeclaringType ?? declared.DeclaringBlock?.ResolvedReceiverType) is { } declaring
                && declaring is ConcreteType or ConstructedType { Definition: ConcreteType } && !OwnedDeclarations.IsOwned(declaring));
    }

    public static bool IsVerified(Method method, Signatures? published)
    {
        var declared = method.SourceDeclaration ?? method;

        return IsTrusted(declared) && (declared.IsDerivedClone || (!IsSlot(declared) && published?.Of(declared).ReturnsFresh == true));
    }

    public static bool YieldsOwned(InvocationExpression call)
    {
        return call.Method is { } method && IsSlot(method)
            && Operands.ReceiverOf(call)?.Type is TypeParameter parameter && OwnedTypes.ConstrainedOwned(parameter);
    }

    /// <summary>
    /// What a position takes: the source itself where the ownership check made the inserted copy a move of it.
    /// </summary>
    public static Expression Taken(FlowGraphs flowGraphs, Expression expression)
    {
        return Operands.Unwrapped(expression) is CloneExpression clone && flowGraphs.Check()?.RunsClone(clone) == false
            ? Taken(flowGraphs, clone.Source)
            : expression;
    }

    public static IEnumerable<(IMistType Type, Method? Method)> ForOwnedFields(FlowGraphs flowGraphs, CloneExpression clone, CloneDerivation clones)
    {
        if(flowGraphs.Check()?.RunsClone(clone) == false)
        {
            return [];
        }

        return CopiedTypes(OwnedStructCopies.Of(clone.Type, clones)).Select(type => (type, FieldCloneOf(type)));
    }

    private static IEnumerable<IMistType> CopiedTypes(OwnedCopy copy)
    {
        return copy.Kind switch
        {
            OwnedCopyKind.Clone when copy.Refusal is null => [copy.Type],
            OwnedCopyKind.Struct => copy.Slots.SelectMany(slot => CopiedTypes(slot.Copy)),
            OwnedCopyKind.Tuple or OwnedCopyKind.Union => copy.Elements.SelectMany(CopiedTypes),
            _ => [],
        };
    }

    public static IEnumerable<(InstanceStorage Storage, IMistType Type, Method? Copy)> Components(ConcreteType owner,
        TypeSubstitution closing, CloneDerivation clones)
    {
        foreach(var slot in InstanceStorage.Of(owner))
        {
            var type = closing.Apply(slot.Type, null);
            if(clones.Judge(type).Kind != CloneKind.Unchangeable)
            {
                yield return (slot, type, FieldCloneOf(type));
            }
        }
    }

    private static Method? FieldCloneOf(IMistType type)
    {
        var target = type is TypeParameter parameter
            ? CloneDerivation.ClonableBound(parameter) ?? OwnedTypes.ClassBound(parameter)
            : type;

        for(var current = target; current is not null; current = (PurityJudge.DefinitionOf(current) as ConcreteType)?.BaseType)
        {
            if(PurityJudge.CloneOf(current) is { } method)
            {
                return method;
            }
        }

        return null;
    }

    public static bool IsClone(Method method)
    {
        return method is { Name: "Clone", ParametersList.Count: 0, Modifiers.IsStatic: false };
    }
}