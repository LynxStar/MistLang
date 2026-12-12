using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class RefinementAnalyzer
{
    private sealed partial class Proving
    {
        // Every site judged by Judge must participate here; nested bodies own independent entry facts.
        private bool NeedsFacts(FlowGraph graph)
        {
            return graph.Blocks.SelectMany(block => block.Steps).Any(step => sites.OwesProof(step.Node) || step.Node switch
            {
                ForEachStatement loop => loop.ElementConversion is null && SlotIdentity.Owes(EnumerableElement.Of(loop.Collection.Type), loop.Variable.Type),
                TupleDeconstructionStatement deconstruction => Deconstructed(deconstruction).Any(pair => SlotIdentity.Owes(pair.Element, pair.Target.Type)),
                LocalDeclarationStatement { Local: SlotCapture } => true,
                LocalDeclarationStatement declaration => Refined(declaration.Local.Type) || SlotIdentity.OwesThroughOperands(declaration.Initializer, declaration.Local.Type)
                    || (declaration.Local.IsRef && SlotReads.HasSlots(declaration.Local.Type)),
                AssignmentExpression assignment => Refined(assignment.Target.Type) || assignment.Target is IndexExpression || SlotIdentity.OwesThroughOperands(assignment.Value, assignment.Target.Type)
                    || StorageClosing.OwesThrough(assignment.Target, StorageClosing.Assigned(assignment, context.Model.TypeInterner)),
                CompoundAssignmentExpression compound => Refined(compound.Target.Type) || compound.Target is IndexExpression
                    || Operates((BinaryExpression)CompoundAssignments.LongForm(compound).Value) || StorageClosing.OwesThrough(compound.Target, StorageClosing.Stored(compound.Target)),
                SwapExpression or ReplaceExpression => Exchanges.Written(step.Node).Any(written => Refined(written.Type) || written is IndexExpression)
                    || Exchanges.Stores(step.Node).Any(store => SlotIdentity.OwesThroughOperands(store.Value, store.Target.Type) || StorageClosing.OwesThrough(store.Target, store.Target.Type)),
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

            var reading = Reading.Of(state, arguments, callee?.SourceDeclaration ?? callee, ArgumentClosing.HasPack(parameters), this, receiver);

            foreach(var (argument, target, parameter, meeting, typeOnly) in ArgumentClosing.Of(
                context.Model.TypeInterner, arguments, parameterTypes, parameters, receiver, callee, exact, stated, path))
            {
                if(typeOnly)
                {
                    NeedClosing(state, argument.Type, target, argument.Node, [argument], meeting);
                    continue;
                }

                Need(
                    state, argument, target, argument, onConstraint: parameter?.Name ?? RefinementFindings.Display(argument), measured: Measured(receiver),
                    reading: reading, meeting: meeting);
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