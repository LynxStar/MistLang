using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal static class ReplacementLifetimes
{
    public static bool Ends(FlowGraphs flowGraphs, IMistType type)
    {
        return LocalLifetimes.IsTracked(flowGraphs, type) || LocalLifetimes.IsRelevant(flowGraphs, type);
    }

    public static bool IsStackOwner(FlowGraphs flowGraphs, IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is StructType { IsRef: true, IsIntrinsic: false }
            && LocalLifetimes.IsRelevant(flowGraphs, type);
    }

    public static bool Applies(FlowGraphs flowGraphs, AssignmentExpression assignment)
    {
        return !assignment.IsCoalescing && (Ends(flowGraphs, assignment.Target.Type) || UsesLocationConstruction(flowGraphs, assignment.Target))
            && (assignment.Target is LocalReferenceExpression or FieldReferenceExpression
                or MemberAccessExpression { Member: FieldResult }
                || ConstructorStorage(flowGraphs, assignment.Target) is not null
                || (assignment.Target is InvocationExpression { Signature.Modifiers: { IsRef: true, ReturnsReadonlyRef: false } }
                    && (UsesLocationConstruction(flowGraphs, assignment.Target) || IsStackOwner(flowGraphs, assignment.Target.Type)))
                || IsConstructionArrayElement(flowGraphs, assignment.Target))
            && (!UninitializedStaticValue(assignment.Target) || UsesConstructionState(flowGraphs, assignment.Target));
    }

    public static Property? ConstructorStorage(FlowGraphs flowGraphs, Expression target)
    {
        var property = target switch
        {
            PropertyReferenceExpression reference => reference.Property,
            MemberAccessExpression { Member: PropertyResult found } => found.Property,
            _ => null,
        };
        return property is not null && ReplacesInConstructors(flowGraphs, property) ? property : null;
    }

    public static bool ReplacesInConstructors(FlowGraphs flowGraphs, Property property)
    {
        return property is
        {
            Getter.IsAuto: true,
            Setter: null,
            DeclaringType: ConcreteType { IsIntrinsic: false },
            Modifiers: { IsIntrinsic: false, IsRef: false },
            ProjectedParameter: null,
        }
            && (LocalLifetimes.IsRelevant(flowGraphs, property.Type) || TracksConstruction(flowGraphs, property.Type) || HasRelevantParameter(property.Type));
    }

    private static bool IsConstructionArrayElement(FlowGraphs flowGraphs, Expression target)
    {
        return target is IndexExpression { Indexer: null, Slice: null } index
            && Indexability.ArrayElement(OwnedTypes.Unwrapped(index.Receiver.Type)) is not null
            && TracksConstruction(flowGraphs, index.Type);
    }

    public static bool UsesConstructionState(FlowGraphs flowGraphs, Expression target)
    {
        return FieldOf(target) is { Modifiers.IsStatic: true } && UsesLocationConstruction(flowGraphs, target);
    }

    public static bool UsesLocationConstruction(FlowGraphs flowGraphs, Expression target)
    {
        return TracksConstruction(flowGraphs, target.Type) || HasRelevantParameter(target.Type);
    }

    public static bool TracksConstruction(FlowGraphs flowGraphs, IMistType type)
    {
        return UnionMembers.Of(type) is { } members
            ? !LocalLifetimes.IsTracked(flowGraphs, type) && members.Any(type => TracksConstruction(flowGraphs, type))
            : PurityJudge.DefinitionOf(type) is StructType { IsIntrinsic: false, IsRef: false }
                && LocalLifetimes.IsRelevant(flowGraphs, type);
    }

    private static bool UninitializedStaticValue(Expression target)
    {
        return FieldOf(target) is { Modifiers.IsStatic: true, Initializer: null } && OwnedTypes.IsValueHolder(target.Type);
    }

    private static bool HasRelevantParameter(IMistType type)
    {
        return UnionMembers.Of(type) is { } members
            ? members.Any(HasRelevantParameter)
            : type is TypeParameter parameter
                && parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Relevant });
    }

    private static Field? FieldOf(Expression target)
    {
        return target switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Member: FieldResult found } => found.Field,
            _ => null,
        };
    }
}

internal sealed partial class LifetimePlan
{
    private readonly Dictionary<AssignmentExpression, object?> replacements = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> replacementFlags = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<AssignmentExpression, ConstructionFact> construction = new(ReferenceEqualityComparer.Instance);

    public IEnumerable<Field> ReplacementFields => replacementFlags.OfType<Field>();

    public bool Replaces(AssignmentExpression assignment, out object? owner)
    {
        return replacements.TryGetValue(assignment, out owner);
    }

    public ConstructionFact ConstructionBefore(AssignmentExpression assignment)
    {
        return construction.GetValueOrDefault(assignment, ConstructionFact.PathDependent);
    }

    internal void RecordConstruction(AssignmentExpression assignment, ConstructionFact fact)
    {
        construction[assignment] = construction.TryGetValue(assignment, out var previous) && previous != fact
            ? ConstructionFact.PathDependent : fact;
    }

    internal void Replace(AssignmentExpression assignment, object? owner, Holding holding)
    {
        if(!holding.HasFlag(Holding.Owned))
        {
            return;
        }

        replacements[assignment] = owner;
        if(owner is not null)
        {
            Owe(owner);
            if(holding.HasFlag(Holding.Unowned))
            {
                _ = replacementFlags.Add(owner);
            }
        }
    }
}