using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class AsyncMemberUses
{
    public static bool Refused(Model model, DiagnosticBag diagnostics)
    {
        foreach(var field in SourceTypes.Of(model).OfType<ConcreteType>().SelectMany(type => type.FieldsList))
        {
            if(!field.Modifiers.IsStatic && field.Initializer is { } initializer && AsyncLifts.NeedsAwait(initializer))
            {
                AsyncMemberPosition.Refuse(initializer.Node, "a synchronous initializer", diagnostics);
                return true;
            }
        }

        if(!AsyncPromotion.HasSpecialMembers)
        {
            return false;
        }

        var fixedMethods = SourceTypes.Of(model).OfType<ConcreteType>()
            .SelectMany(type => ContextCalls.Answers(type, model.TypeInterner))
            .Where(answer => !answer.Slot.Modifiers.IsAsync)
            .Select(answer => answer.Answer.Member).ToHashSet();

        foreach(var source in SourceBodies.Of(model))
        {
            if(source.Member is Method method && AsyncPromotion.ThroughSpecial(method))
            {
                var contract = method switch
                {
                    { Name: "Drop", Modifiers.IsStatic: false, ParametersList.Count: 0, DeclaringType: ConcreteType } and not Constructor
                        => "a synchronous scope-exit Drop contract",
                    _ when NativeSlotFills.Fills(method) || (fixedMethods.Contains(method) && !AsyncStructReceiver.NeedsCell(method)) => "a method implementing a synchronous contract",
                    _ => null,
                };
                if(contract is not null)
                {
                    AsyncMemberPosition.Refuse(method.DeclarationNode ?? method.Body!.Node, contract, diagnostics);
                    return true;
                }
            }

            var position = source.Member switch
            {
                Field or null => "a synchronous initializer",
                Property property when ReferenceEquals(property.Initializer, source.Root) => "a synchronous initializer",
                Method { DeclaringType: AbstractType, Modifiers.IsAsync: false } => "a synchronous abstract contract",
                _ => null,
            };
            var pending = new Stack<(object Node, string? Boundary)>();
            pending.Push((source.Root, position));
            while(pending.TryPop(out var next))
            {
                var (node, enclosing) = next;
                var boundary = node switch
                {
                    LambdaExpression lambda => lambda.IsAsync ? null : "a synchronous delegate",
                    LocalFunctionStatement or AsyncExpression { IsLift: true } or AsyncBlockExpression => null,
                    _ => enclosing,
                };
                if(Unsupported(node, boundary) is { } failure)
                {
                    AsyncMemberPosition.Refuse(failure.At, failure.Position, diagnostics);
                    return true;
                }

                foreach(var child in AsyncCallGraph.EvaluatedChildren(node).Reverse())
                {
                    pending.Push((child, boundary));
                }
            }
        }

        return false;
    }

    private static (SyntaxNode At, string Position)? Unsupported(object node, string? boundary)
    {
        return node switch
        {
            Expression expression when boundary is not null && AsyncPromotion.RequiresSpecialAwait(expression)
                => (expression.Node, boundary),
            FunctionReferenceExpression reference when AsyncPromotion.ThroughSpecial(reference.Method)
                => (reference.Node, "a synchronous method reference"),
            CompoundAssignmentExpression compound when AsyncAccessors.IsUse(compound) || AsyncAccessors.IsUse(compound.Target)
                => (compound.Node, "a read-modify-write accessor use"),
            AssignmentExpression { IsCoalescing: true } assignment when AsyncAccessors.IsUse(assignment) || AsyncAccessors.IsUse(assignment.Target)
                => (assignment.Node, "a coalescing accessor assignment"),
            PropertySubpattern { Member: PropertyResult found } pattern when AsyncPromotion.IsPromoted(found.Property.Getter)
                => (pattern.Node, "a property pattern"),
            ListPattern list when AsyncPromotion.IsPromoted(list.Indexer?.Getter) || AsyncPromotion.IsPromoted(list.Count?.Getter)
                || AsyncPromotion.IsPromoted(list.Slice?.Indexer?.Getter) || AsyncPromotion.IsPromoted(list.Slice?.Count.Getter) || AsyncPromotion.ThroughSpecial(list.Slice?.Method)
                => (list.Node, "a list pattern"),
            ForEachStatement loop when AsyncPromotion.IsPromoted(loop.Current?.Getter)
                || AsyncPromotion.ThroughSpecial(loop.GetEnumerator) || AsyncPromotion.ThroughSpecial(loop.MoveNext)
                => (loop.Collection.Node, "synchronous enumeration"),
            IndexExpression index when AsyncAccessorReceiver.InheritedIndexerPosition(index) is { } position
                => (index.Node, position),
            AssignmentExpression { Target: IndexExpression target } when AsyncAccessorReceiver.InheritedIndexerPosition(target) is { } position
                => (target.Node, position),
            IndexExpression index when AsyncPromotion.IsPromoted(index.FromEnd?.Count.Getter) || AsyncPromotion.IsPromoted(index.Slice?.Count.Getter)
                || AsyncPromotion.IsPromoted(index.Slice?.Indexer?.Getter) || AsyncPromotion.IsPromoted(index.FromEnd?.Indexer.Getter)
                => (index.Node, "a counted index or slice"),
            AssignmentExpression { Target: IndexExpression { FromEnd: { } counted } } write when AsyncPromotion.IsPromoted(counted.Count.Getter)
                || AsyncPromotion.IsPromoted(counted.Indexer.Setter)
                => (write.Node, "a counted index assignment"),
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