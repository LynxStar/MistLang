using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Packed;

internal static class PackedInheritedBodies
{
    public static void Analyze(AnalysisContext context, StructType owner, HashSet<(object Node, MistDiagnostic Diagnostic)> reported)
    {
        var chain = ConformanceAnalyzer.ReceiverChain(owner).ToList();
        foreach(var (ancestor, _, closing) in chain.Skip(1))
        {
            foreach(var (root, member) in SourceBodies.OfMembers(ancestor))
            {
                if(IsStatic(member) || replaced(member, ancestor))
                {
                    continue;
                }

                Walk(root, owner, context, reported);
            }

            bool replaced(object? member, ConcreteType declaring)
            {
                return chain.TakeWhile(link => !ReferenceEquals(link.Type, declaring)).Any(link => member switch
                {
                    Method { ImplementedClosing: null } method when method is not Constructor => link.Type.MethodsList.Exists(nearer => nearer.Name == method.Name
                        && nearer.ImplementedClosing is null && !InheritedConditions.SetApart(nearer, method)
                        && OverloadSignature.Of(nearer, link.Substitution, null) == OverloadSignature.Of(method, closing, null)),
                    Property { ImplementedClosing: null } property => link.Type.PropertiesList.Exists(nearer => nearer.Name == property.Name && nearer.ImplementedClosing is null),
                    _ => false,
                });
            }
        }
    }

    private static bool IsStatic(object? member)
    {
        return member switch
        {
            Method method => method.Modifiers.IsStatic,
            Property property => property.Modifiers.IsStatic,
            Indexer indexer => indexer.Modifiers.IsStatic,
            Field field => field.Modifiers.IsStatic,
            _ => false,
        };
    }

    private static void Walk(object root, StructType owner, AnalysisContext context, HashSet<(object Node, MistDiagnostic Diagnostic)> reported)
    {
        var inference = context.Purity;
        walk(root, scrutinee: null);

        string? describe(Expression expression)
        {
            return PackedComponents.Root(expression, owner) is not null && PackedComponents.Root(expression) is null ? "a packed field" : null;
        }

        void reference(Expression expression, string position)
        {
            if(describe(expression) is { } what && reported.Add((expression, ProgramAnalysisDiagnostics.ReferenceToNonLocation)))
            {
                context.Report(ProgramAnalysisDiagnostics.ReferenceToNonLocation, expression.Node, [expression], new NameValue(what), new EnumValue(position));
            }
        }

        void arguments(IReadOnlyList<Expression> values, IReadOnlyList<Parameter> parameters, Method? callee)
        {
            for(var i = 0; i < values.Count; i++)
            {
                var slot = ValuePack.SlotOf(parameters, values.Count, i);
                if(slot < parameters.Count && PositionDecision.ByReferenceArgument(parameters[slot].Modifier) is { } position
                    && !LentValues.ReadonlyTemporary(values[i], parameters[slot], callee, context.Model.Clones))
                {
                    reference(values[i], position);
                }
            }
        }

        void walk(object node, Expression? scrutinee)
        {
            if(node is InvocationExpression { Parameters: { } parameters } call)
            {
                arguments(call.Arguments, parameters, call.Method);
            }
            else if(node is NewExpression { Constructor: { } constructor } creation)
            {
                arguments(creation.Arguments, constructor.ParametersList, constructor);
            }
            else if(node is LocalDeclarationStatement { Local.IsRef: true, Initializer: { } initializer })
            {
                reference(initializer, "bound to a ref local");
            }
            else if(node is RefRebindStatement rebound)
            {
                reference(rebound.Source, "bound to a ref local");
            }
            else if(node is ReturnStatement { IsRef: true, Value: { } value })
            {
                reference(value, "returned by ref");
            }

            foreach(var (operand, action, symbol) in ExchangeDecision.Operands(node))
            {
                if(ExchangeDecision.NotAnOperand(operand) is null && ExchangeDecision.PackedOperand(operand, owner) is { } held
                    && reported.Add((operand, ProgramAnalysisDiagnostics.ExchangeOperandNotALocation)))
                {
                    context.Report(ProgramAnalysisDiagnostics.ExchangeOperandNotALocation, operand.Node, [operand],
                        new EnumValue(action), new NameValue(held), new EnumValue(symbol));
                }
            }

            var mutable = node is Expression expression
                ? ReadonlyLocalReceivers.MutableCall(expression, inference.IsReadonly, describe: describe)
                    ?? ReadonlyLocalReceivers.MutableGetter(expression, context.DirectionOf(expression), inference.IsReadonlyGetter, inference.IsReadonlyGetter, describe: describe)
                : null;
            mutable ??= ReadonlyLocalReceivers.MutableImplicitCall(node, scrutinee, inference.IsReadonly, inference.IsReadonlyGetter, inference.IsReadonlyGetter, describe: describe);
            if(mutable is { } hit)
            {
                var at = node is Expression site ? site.Node : node is ForEachStatement loop ? loop.Collection.Node : null;
                if(at is not null && reported.Add((node, hit.Diagnostic)))
                {
                    context.Report(hit.Diagnostic, at, [], new NameValue(hit.Member), new NameValue(hit.Receiver));
                }
            }

            var target = node switch
            {
                AssignmentExpression assignment => assignment.Target,
                CompoundAssignmentExpression compound => compound.Target,
                _ => null,
            };
            if(target is not null && PackedComponents.Written(target, owner) is null
                && StorageLocations.NotAssignable(target) is null
                && PositionDecision.ReceiverSet(target) is { } receiver && describe(receiver) is { } packed
                && reported.Add((target, ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable)))
            {
                context.Report(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, target.Node, [target],
                    new NameValue(PackedComponents.Member(target) is Property property ? property.Name : "this[]"), new NameValue(packed));
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                walk(child, ReadonlyLocalReceivers.PatternReceiver(node, child, scrutinee));
            }
        }
    }
}