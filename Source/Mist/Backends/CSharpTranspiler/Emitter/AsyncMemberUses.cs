using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Model = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncMemberUses
{
    public static bool Refused(Model model, DiagnosticBag diagnostics)
    {
        if(!AsyncPromotion.HasSpecialMembers)
        {
            return false;
        }

        foreach(var source in SourceBodies.Of(model))
        {
            var initializer = source.Member is Field or null || source.Member is Property property && ReferenceEquals(property.Initializer, source.Root);
            foreach(var (node, synchronous) in BodyWalker.DescendantsAndSelf(source.Root, initializer, static (node, enclosing) => node switch
            {
                LambdaExpression lambda => !lambda.IsAsync,
                LocalFunctionStatement or AsyncExpression { IsLift: true } or AsyncBlockExpression => false,
                _ => enclosing,
            }))
            {
                if(Unsupported(node, synchronous, initializer) is { } failure)
                {
                    AsyncMemberPosition.Refuse(failure.At, failure.Position, diagnostics);
                    return true;
                }
            }
        }

        return false;
    }

    private static (SyntaxNode At, string Position)? Unsupported(object node, bool synchronous, bool initializer)
    {
        return node switch
        {
            Expression expression when synchronous && AsyncPromotion.RequiresSpecialAwait(expression)
                => (expression.Node, initializer ? "a synchronous initializer" : "a synchronous delegate"),
            FunctionReferenceExpression reference when AsyncPromotion.ThroughSpecial(reference.Method)
                => (reference.Node, "a synchronous method reference"),
            CompoundAssignmentExpression compound when AsyncAccessors.IsUse(compound) || AsyncAccessors.IsUse(compound.Target)
                => (compound.Node, "a read-modify-write accessor use"),
            AssignmentExpression { IsCoalescing: true } assignment when AsyncAccessors.IsUse(assignment) || AsyncAccessors.IsUse(assignment.Target)
                => (assignment.Node, "a coalescing accessor assignment"),
            PropertySubpattern { Member: PropertyResult found } pattern when AsyncPromotion.IsPromoted(found.Property.Getter)
                => (pattern.Node, "a property pattern"),
            ListPattern list when AsyncPromotion.IsPromoted(list.Indexer?.Getter) || AsyncPromotion.IsPromoted(list.Count?.Getter)
                || AsyncPromotion.IsPromoted(list.Slice?.Indexer?.Getter) || AsyncPromotion.IsPromoted(list.Slice?.Count.Getter)
                => (list.Node, "a list pattern"),
            ForEachStatement loop when AsyncPromotion.IsPromoted(loop.Current?.Getter)
                || AsyncPromotion.ThroughSpecial(loop.GetEnumerator) || AsyncPromotion.ThroughSpecial(loop.MoveNext)
                => (loop.Collection.Node, "synchronous enumeration"),
            IndexExpression index when AsyncPromotion.IsPromoted(index.FromEnd?.Count.Getter) || AsyncPromotion.IsPromoted(index.Slice?.Count.Getter)
                || AsyncPromotion.IsPromoted(index.Slice?.Indexer?.Getter)
                => (index.Node, "a counted index or slice"),
            ObjectInitializerAssignment { Member: PropertyResult found } entry when AsyncPromotion.IsPromoted(found.Property.Setter)
                => (entry.Node, "an object initializer"),
            ObjectInitializerAssignment { Add: { } add } entry when AsyncPromotion.ThroughSpecial(add)
                => (entry.Node, "a collection initializer"),
            SwapExpression swap when AsyncAccessors.UsesStorage(swap.Left) || AsyncAccessors.UsesStorage(swap.Right)
                => (swap.Node, "a swap of an accessor location"),
            ReplaceExpression replace when AsyncAccessors.UsesStorage(replace.Slot)
                => (replace.Node, "replacement of an accessor location"),
            _ => null,
        };
    }
}
