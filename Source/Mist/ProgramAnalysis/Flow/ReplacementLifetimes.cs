using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis.Flow;

internal static class ReplacementLifetimes
{
    public static bool Ends(IMistType type)
    {
        return LocalLifetimes.IsTracked(type) || LocalLifetimes.IsRelevant(type);
    }

    public static bool Applies(AssignmentExpression assignment)
    {
        return !assignment.IsCoalescing && Ends(assignment.Target.Type)
            && assignment.Target is LocalReferenceExpression or FieldReferenceExpression
                or MemberAccessExpression { Member: FieldResult }
            && !UnconstructedStatic(assignment.Target);
    }

    // A static value slot without an initializer may still hold the default nobody constructed, and no run-time test tells it apart.
    private static bool UnconstructedStatic(Expression target)
    {
        var field = target switch
        {
            FieldReferenceExpression reference => reference.Field,
            MemberAccessExpression { Member: FieldResult found } => found.Field,
            _ => null,
        };

        return field is { Modifiers.IsStatic: true, Initializer: null } && OwnedTypes.IsValueHolder(target.Type);
    }
}

internal sealed partial class LifetimePlan
{
    private readonly Dictionary<AssignmentExpression, object?> replacements = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> replacementFlags = new(ReferenceEqualityComparer.Instance);

    public IEnumerable<Field> ReplacementFields => replacementFlags.OfType<Field>();

    public bool Replaces(AssignmentExpression assignment, out object? owner)
    {
        return replacements.TryGetValue(assignment, out owner);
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