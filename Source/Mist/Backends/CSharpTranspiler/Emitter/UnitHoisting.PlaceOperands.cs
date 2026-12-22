using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An operand that names the place of an Owned_Value is used when the operation that takes it runs, not where it
/// is written (ownership-v3 Requirement 21.7), while C# reads an operand where it is written. So a later operand
/// that can store another value in that place is computed into a temporary first, with every operand written
/// before it that is no such place, and the place stays in the operation to be read when it runs. Only a later
/// operand that reaches the place can change it: one that names the place's local, or any at all where the place
/// is reached through <c>this</c> or through a local a <c>with</c> scope installs, which a member can reach
/// without naming it.
/// </summary>
internal static partial class UnitHoisting
{
    private static readonly object ThisRoot = new();

    [ThreadStatic]
    private static HashSet<LocalVariable>? installed;

    private static int PlaceDeferral(List<Operand> operands)
    {
        var first = operands.FindIndex(operand => PlaceRoot(operand) is not null);
        if(first < 0)
        {
            return -1;
        }

        for(var later = operands.Count - 1; later > first; later--)
        {
            var value = operands[later].Expression;
            if(operands[later].Conditional || operands[later].Initializer || !MayStore(value))
            {
                continue;
            }

            for(var earlier = first; earlier < later; earlier++)
            {
                if(PlaceRoot(operands[earlier]) is { } root && Reaches(value, root))
                {
                    return later;
                }
            }
        }

        return -1;
    }

    private static bool MayStore(Expression expression)
    {
        return Substitution(expression) is null
            && (expression is InvocationExpression or NewExpression or PropertyReferenceExpression or ExtensionPropertyAccessExpression
                or AssignmentExpression or CompoundAssignmentExpression or ReplaceExpression or SwapExpression
                or MemberAccessExpression { Member: PropertyResult { Property.Modifiers.IsIntrinsic: false } }
                or IndexExpression { Indexer.Modifiers.IsIntrinsic: false }
                or BinaryExpression { Operator.Modifiers.IsIntrinsic: false } or UnaryExpression { Operator.Modifiers.IsIntrinsic: false }
                or CastExpression { Operator.Modifiers.IsIntrinsic: false } or ImplicitConversionExpression { Operator.Modifiers.IsIntrinsic: false }
                || Operands(expression).Exists(operand => MayStore(operand.Expression)));
    }

    private static Expression? CompoundTargetReadFirst(Expression? owner)
    {
        return owner is CompoundAssignmentExpression { Target: var target } && target is MemberAccessExpression or IndexExpression
            && !OwnedTypes.IsOwnedValue(target.Type, CloneDemand.Clones ?? FlowGraphs.Shared.Clones)
            ? target : null;
    }

    private static object? PlaceRoot(Operand operand)
    {
        if(operand.Conditional || operand.Initializer || Substitution(operand.Expression) is not null)
        {
            return null;
        }

        var clones = CloneDemand.Clones ?? FlowGraphs.Shared.Clones;
        var at = ProgramAnalysis.Operands.Unwrapped(operand.Expression);
        var owned = OwnedTypes.IsOwnedValue(at.Type, clones);
        if(!owned && operand.Reading == Reading.Value)
        {
            return null;
        }

        var fields = 0;
        while(at is MemberAccessExpression { IsConditional: false, Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver })
        {
            at = ProgramAnalysis.Operands.Unwrapped(receiver);
            owned |= OwnedTypes.IsOwnedValue(at.Type, clones);
            fields++;
        }

        return at switch
        {
            LocalReferenceExpression local when owned => local.Local,
            ThisExpression when owned && (fields > 0 || TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(at.Type))) => ThisRoot,
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false, DeclaringType: { } holder } }
                when owned || OwnedTypes.IsOwnedValue(holder, clones) => ThisRoot,
            BackingFieldReferenceExpression { Property: { Modifiers.IsStatic: false, DeclaringType: { } holder } }
                when owned || OwnedTypes.IsOwnedValue(holder, clones) => ThisRoot,
            _ => null,
        };
    }

    private static bool Reaches(Expression later, object root)
    {
        return root is not LocalVariable local
            || BodyWalker.DescendantsAndSelf(later).Any(node => node is LocalReferenceExpression reference && ReferenceEquals(reference.Local, local))
            || IsInstalled(local);
    }

    private static bool IsInstalled(LocalVariable local)
    {
        if(body is null)
        {
            return false;
        }

        if(installed is null)
        {
            installed = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance);
            foreach(var scope in BodyWalker.DescendantsAndSelf(body).OfType<WithBlockStatement>())
            {
                installed.UnionWith(BodyWalker.DescendantsAndSelf(scope.Value).OfType<LocalReferenceExpression>().Select(reference => reference.Local));
                if(scope.Binding is { } binding)
                {
                    _ = installed.Add(binding);
                }
            }
        }

        return installed.Contains(local);
    }
}