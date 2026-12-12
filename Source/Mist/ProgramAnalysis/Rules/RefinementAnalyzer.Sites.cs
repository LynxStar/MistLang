using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        // Every site judged by Judge must participate here.
        private bool NeedsFacts(FlowGraph graph)
        {
            return graph.Blocks.SelectMany(block => block.Steps).Any(step => (step.Node is Expression met && sites.TargetOf(met) is { } target && SlotIdentity.OwesThroughOperands(met, target)) || step.Node switch
            {
                ForEachStatement loop => loop.ElementConversion is null && SlotIdentity.Owes(EnumerableElement.Of(loop.Collection.Type), loop.Variable.Type),
                TupleDeconstructionStatement deconstruction => Deconstructed(deconstruction).Any(pair => SlotIdentity.Owes(pair.Element, pair.Target.Type)),
                LocalDeclarationStatement { Local: SlotCapture } => true,
                LocalDeclarationStatement declaration => Refined(declaration.Local.Type) || SlotIdentity.OwesThroughOperands(declaration.Initializer, declaration.Local.Type)
                    || (declaration.Local.IsRef && SlotReads.HasSlots(declaration.Local.Type)),
                AssignmentExpression assignment => Refined(assignment.Target.Type) || assignment.Target is IndexExpression || SlotIdentity.OwesThroughOperands(assignment.Value, assignment.Target.Type)
                    || SlotIdentity.OwesThrough(Through(assignment.Target), Stored(assignment.Target), StorageDeclaration(assignment.Target).Type, OwnSlots.Path(assignment.Target)),
                CompoundAssignmentExpression compound => Refined(compound.Target.Type) || compound.Target is IndexExpression
                    || Operates((BinaryExpression)CompoundAssignments.LongForm(compound).Value) || SlotIdentity.OwesThrough(Through(compound.Target), Stored(compound.Target), StorageDeclaration(compound.Target).Type, OwnSlots.Path(compound.Target)),
                SwapExpression or ReplaceExpression => Exchanges.Written(step.Node).Any(written => Refined(written.Type) || written is IndexExpression)
                    || Exchanges.Stores(step.Node).Any(store => SlotIdentity.OwesThroughOperands(store.Value, store.Target.Type) || SlotIdentity.OwesThrough(Through(store.Target), store.Target.Type, StorageDeclaration(store.Target).Type, OwnSlots.Path(store.Target))),
                BinaryExpression { Operator.Modifiers.IsIntrinsic: false } operation => Operates(operation),
                ReturnStatement returned => Refined(returned.TargetType) || SlotIdentity.OwesThroughOperands(returned.Value, returned.TargetType),
                IndexExpression => true,
                InvocationExpression call => Targets(call.ParameterTypes) || Owed(call.Arguments, call.ParameterTypes) || Lent(call.Parameters)
                    || call.ParameterTypes?.Where((type, i) => SlotIdentity.OwesThrough((call.Receiver as MemberAccessExpression)?.Receiver, type, SlotIdentity.Declared(call.Signature, i), OwnSlots.Path(call))).Any() == true,
                NewExpression creation => Targets(creation.ParameterTypes) || Owed(creation.Arguments, creation.ParameterTypes) || Lent(creation.Constructor?.ParametersList),
                ObjectInitializerAssignment entry => Refined(entry.TargetType) || Targets(entry.AddParameterTypes)
                    || SlotIdentity.OwesThroughOperands(entry.Value, entry.TargetType) || Owed([entry.Value], entry.AddParameterTypes),
                CastExpression cast => Refined(cast.ParameterType ?? cast.TargetType) || SlotIdentity.OwesThroughOperands(cast.Operand, cast.ParameterType ?? cast.TargetType),
                FunctionReferenceExpression { Type: IFunctionType function } reference => function.ParameterTypes.Zip(reference.ClosedParameterTypes).Any(pair => SlotIdentity.Owes(pair.First, pair.Second))
                    || SlotIdentity.Owes(reference.ClosedReturnType, function.ReturnType) || reference.ClosedParameterTypes.Where((type, i) => SlotIdentity.OwesThrough(reference.Receiver, type, SlotIdentity.Declared(reference.Method, i))).Any(),
                _ => false,
            });
        }

        public void NeedArguments(
            FactState state, IReadOnlyList<Expression> arguments,
            IReadOnlyList<IMistType>? parameterTypes, IReadOnlyList<Parameter>? parameters, Expression? receiver = null, Method? callee = null,
            IReadOnlyCollection<SlotCapture>? exact = null, IEnumerable<IMistType>? stated = null, IReadOnlyList<ConstructedType>? path = null)
        {
            if(parameterTypes is null)
            {
                return;
            }

            var flattened = parameters is not null && ValuePack.FlattenedSlot(parameters) is not null;
            var reading = Reading.Of(state, arguments, callee?.SourceDeclaration ?? callee, flattened, this, receiver);
            var inner = SlotMeeting.Inside(exact ?? [], stated);
            var targets = flattened
                ? ArgumentTargets.Of(
                    parameters, parameterTypes, [.. arguments.Select(argument => argument is SpreadExpression ? null : argument.Type)],
                    context.Model.TypeInterner)
                : parameterTypes;

            for(var i = 0; targets is not null && i < arguments.Count && i < targets.Count; i++)
            {
                var slot = flattened ? ValuePack.SlotOf(parameters!, arguments.Count, i) : i;
                var parameter = parameters is not null && slot < parameters.Count ? parameters[slot] : null;
                var declared = flattened ? null : SlotIdentity.Declared(callee, slot) ?? parameter?.Type;

                if(targets[i] is not { } target || (flattened && arguments[i] is SpreadExpression))
                {
                    continue;
                }

                if(parameter is { Modifier.Direction: ByRefDirection.Out } || (parameter is not null && SlotBorrowArguments.IsSlotBorrow(parameter)))
                {
                    NeedClosing(state, arguments[i].Type, target, arguments[i].Node, [arguments[i]],
                        SlotMeeting.Equal with { TargetSite = parameter.DeclarationNode });
                    continue;
                }

                Need(
                    state, arguments[i], target, arguments[i], onConstraint: parameter?.Name ?? RefinementFindings.Display(arguments[i]), measured: Measured(receiver),
                    reading: reading,
                    meeting: new SlotMeeting(exact ?? [], Alike: parameter is { Modifier.Direction: ByRefDirection.Ref }, Receiver: receiver)
                    {
                        Inner = inner,
                        Declared = declared,
                        Path = path,
                        TargetSite = parameter?.DeclarationNode,
                    });
            }
        }

        public bool NeedOperands(FactState state, BinaryExpression operation)
        {
            if(operation.ParameterTypes is not [var left, var right])
            {
                return true;
            }

            var closer = SlotIdentity.Closer(operation);

            foreach(var (operand, target, declared) in new[] { (operation.Left, left, SlotIdentity.Declared(operation.Operator, 0)), (operation.Right, right, SlotIdentity.Declared(operation.Operator, 1)) })
            {
                var meeting = new SlotMeeting([], Receiver: closer) { Declared = declared };

                if(operand.Type is not ErrorType && SlotIdentity.Judge(state, operand, target, factReading, budget, Met(meeting)) is { } unproven)
                {
                    ReportClosing(unproven, operand.Node, [operand]);
                    return false;
                }
            }

            return true;
        }

        private static bool Operates(BinaryExpression operation)
        {
            return SlotIdentity.Closer(operation) is not null || Owed([operation.Left, operation.Right], operation.ParameterTypes);
        }

        // The value a written member, or a user operator's owner, is reached through, whose own slots each value met there meets.
        private static Expression? Through(Expression target)
        {
            return target switch
            {
                MemberAccessExpression { Member: FieldResult or PropertyResult } member => member.Receiver,
                IndexExpression { Indexer: not null } index => index.Receiver,
                _ => null,
            };
        }

        private static SlotMeeting Exchanged(object exchange, Expression target)
        {
            return new SlotMeeting(SlotCapture.Of(target), Alike: exchange is SwapExpression, Receiver: Through(target)) { Declared = StorageDeclaration(target).Type, Path = OwnSlots.Path(target) };
        }

        private static IMistType Stored(Expression target)
        {
            return target is MemberAccessExpression { IsConditional: true } && OptionalUnion.InnerType(target.Type) is { } stored
                && !OptionalUnion.ContainsVoid(StorageDeclaration(target).Type ?? stored) ? stored : target.Type;
        }

        private static (IMistType? Type, SyntaxNode? Site) StorageDeclaration(Expression target)
        {
            return target switch
            {
                FieldReferenceExpression { Field: var field } => (field.Type, field.DeclarationNode),
                PropertyReferenceExpression { Property: var property } => (property.Type, property.DeclarationNode),
                MemberAccessExpression { Member: FieldResult { Field: var field } } => (field.Type, field.DeclarationNode),
                MemberAccessExpression { Member: PropertyResult { Property: var property } } => (property.Type, property.DeclarationNode),
                IndexExpression { Indexer: { } indexer } => (indexer.Type, indexer.DeclarationNode),
                _ => (null, SlotIdentity.LocalSite(target)),
            };
        }

        private static bool Lent(IReadOnlyList<Parameter>? parameters)
        {
            return parameters?.Any(parameter => parameter.Modifier.Direction is ByRefDirection.Ref or ByRefDirection.Out && SlotReads.HasSlots(parameter.Type)) == true;
        }

        private static bool Owed(IReadOnlyList<Expression> arguments, IReadOnlyList<IMistType>? types)
        {
            return types is not null && arguments.Any(argument => types.Any(type => SlotIdentity.OwesThroughOperands(argument, type)));
        }

        private static bool Targets(IReadOnlyList<IMistType>? types)
        {
            return types?.Any(Refined) == true;
        }

        private static bool Refined(IMistType? type)
        {
            return type is UnionType union ? union.Constituents.Any(Refined) : type is not null && Requirement.Refined(type) is not null;
        }
    }
}