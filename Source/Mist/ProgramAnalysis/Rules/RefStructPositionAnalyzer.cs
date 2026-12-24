using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Judge composites at their written declaration; alias uses answer only for newly closed arguments.
/// Inferred literals answer at formation unless a written target supplies their type. Interface conformance
/// stays legal: <see cref="Assignability.Boxing"/> refuses boxing at conversions and type tests instead.
/// </summary>
internal sealed class RefStructPositionAnalyzer : IProgramAnalyzer
{
    public string Id => "ownership-borrow-checking";

    public void Analyze(AnalysisContext context)
    {
        foreach(var type in context.Types.OfType<MemberType>())
        {
            JudgeStorage(context, type);
            JudgeSlots(context, type);
        }

        foreach(var closing in context.Model.ConstructorConstraintClosures.Closings)
        {
            if(RefStructs.Is(closing.Argument) && context.IsInSource(closing.Node))
            {
                context.Report(ProgramAnalysisDiagnostics.RefStructTypeArgument, closing.Node, [], DiagnosticSnapshot.Type(closing.Argument));
            }
        }

        foreach(var application in context.Model.OptionalApplications.Applications)
        {
            if(RefStructs.Is(application.Inner) && context.IsInSource(application.Node))
            {
                context.Report(ProgramAnalysisDiagnostics.RefStructOptional, application.Node, [], DiagnosticSnapshot.Type(application.Inner));
            }
        }

        foreach(var application in context.Model.CompositeApplications.Where(application => !application.FromLiteral && application.Kind != CompositeKind.Function))
        {
            foreach(var part in application.Parts.Where(RefStructs.Is))
            {
                Report(context, application.Kind, part, application.Node, []);
            }
        }

        foreach(var node in context.Nodes)
        {
            switch(node)
            {
                case TupleLiteralExpression { IsTargetTyped: false } tuple when tuple.Elements.FirstOrDefault(element => RefStructs.Is(element.Type)) is { } held:
                    Report(context, CompositeKind.Tuple, held.Type, tuple.Node, [tuple]);
                    break;

                case TupleDeconstructionStatement { HasExplicitTypes: true, Initializer: { Type: ITupleType sourceTuple } initializer }
                    when sourceTuple.ElementTypes.FirstOrDefault(RefStructs.Is) is { } elementType
                        && FormsTargetTypedTuple(initializer):
                    Report(context, CompositeKind.Tuple, elementType, initializer.Node, [initializer]);
                    break;

                case ArrayLiteralExpression { IsTargetTyped: false } array when RefStructs.Is(array.ElementType):
                    Report(context, CompositeKind.Array, array.ElementType, array.Node, [array]);
                    break;

                case InterpolatedStringExpression interpolated:
                    foreach(var held in interpolated.Parts.OfType<InterpolatedStringHole>().Select(hole => hole.Expression))
                    {
                        if(RefStructPositions.Hole(held.Type, context.Model.TypeInterner) is { } refused)
                        {
                            SlotValue[] conversion = [DiagnosticSnapshot.Type(held.Type), DiagnosticSnapshot.Type(UnknownType.Instance)];

                            context.Report(refused, held.Node, [held], refused == ProgramAnalysisDiagnostics.AmbiguousImplicitConversion
                                ? [.. conversion, CastAnalyzer.Signatures(RefStructText.Rivals(held.Type).Select(function => function.Operator))]
                                : conversion);
                        }
                    }

                    break;

                case WithBlockStatement scope when RefStructs.Is(scope.KeyType):
                    context.Report(ProgramAnalysisDiagnostics.RefStructContext, scope.DeclarationNode ?? scope.Value.Node, [scope.Value],
                        DiagnosticSnapshot.Type(scope.KeyType));
                    break;

                case IsPatternExpression test when RefStructs.Is(test.Scrutinee.Type):
                    JudgeTypeTests(context, test.Scrutinee, test.Pattern);
                    break;

                case InvocationExpression call:
                    JudgeDefault(context, call, call.Method, Operands.ReceiverOf(call), call.DefaultClosing);
                    JudgeExtension(context, call, Operands.ReceiverOf(call));
                    break;

                case ExtensionPropertyAccessExpression access:
                    JudgeReceiver(context, access, access.Receiver, access.Block ?? access.Property.DeclaringBlock, access.BlockClosing);
                    break;

                case FunctionReferenceExpression reference:
                    JudgeDefault(context, reference, reference.Method, reference.Receiver, reference.DefaultClosing);
                    break;

                case SwitchExpression switched when RefStructs.Is(switched.Scrutinee.Type):
                    foreach(var arm in switched.Arms)
                    {
                        JudgeTypeTests(context, switched.Scrutinee, arm.Pattern);
                    }

                    break;
            }
        }
    }

    private static void JudgeDefault(AnalysisContext context, Expression use, Method? selected, Expression? receiver, IMistType? closing)
    {
        var held = receiver is null or ThisExpression ? context.OwnerOf(use) ?? receiver?.Type : receiver.Type;

        if(RefStructDefaults.BoxedBy(selected, held, closing) is { } boxed)
        {
            context.ReportRelated(ProgramAnalysisDiagnostics.RefStructBoxed, use.Node, receiver is null ? [] : [receiver],
                [new RelatedLocation(RelatedRole.Instantiation, DiagnosticHelper.ResolveLocation(boxed.Self.Node).Location)],
                DiagnosticSnapshot.Type(held!), DiagnosticSnapshot.Type(boxed.Abstract));
        }
    }

    private static void JudgeExtension(AnalysisContext context, InvocationExpression call, Expression? receiver)
    {
        if(receiver is not null && RefStructDefaults.RunsObjectMember(call, receiver.Type))
        {
            context.Report(ProgramAnalysisDiagnostics.RefStructBoxed, call.Node, [receiver],
                DiagnosticSnapshot.Type(receiver.Type), DiagnosticSnapshot.Type(UnknownType.Instance));
        }
        else if(call.Method is { } method && !RefStructDefaults.IsObjectMember(method))
        {
            JudgeReceiver(context, call, receiver, method.DeclaringBlock, method.BlockClosing);
        }
    }

    private static void JudgeReceiver(AnalysisContext context, Expression use, Expression? receiver, ExtensionBlock? block, TypeSubstitution? closing)
    {
        if(block?.TypeParametersList.Select(parameter => closing?.Bindings.GetValueOrDefault(parameter)).FirstOrDefault(argument => argument is not null && RefStructs.Is(argument)) is { } held)
        {
            context.Report(ProgramAnalysisDiagnostics.RefStructTypeArgument, use.Node, [], DiagnosticSnapshot.Type(held));
        }
        else if(receiver is not null && RefStructPositions.Receiver(receiver.Type, block, context.Model.TypeInterner) is { } boxed)
        {
            context.Report(boxed, use.Node, [receiver], DiagnosticSnapshot.Type(receiver.Type), DiagnosticSnapshot.Type(block!.ResolvedReceiverType!));
        }
    }

    private static bool FormsTargetTypedTuple(Expression expression)
    {
        return expression switch
        {
            TupleLiteralExpression { IsTargetTyped: true } or DefaultExpression { IsTargetTyped: true } => true,
            SwitchExpression switched => switched.Arms.Any(arm => FormsTargetTypedTuple(arm.Result)),
            CoalesceExpression coalesce => FormsTargetTypedTuple(coalesce.Left) || FormsTargetTypedTuple(coalesce.Right),
            _ => false,
        };
    }

    private static void JudgeTypeTests(AnalysisContext context, Expression scrutinee, Pattern pattern)
    {
        switch(pattern)
        {
            case TypeTestPattern test when Assignability.Boxing(scrutinee.Type, test.NarrowedType, context.Model.TypeInterner) is { } boxed:
                context.Report(boxed, test.Node, [scrutinee], Assignability.Reported(boxed, scrutinee.Type, test.NarrowedType, context.Model.TypeInterner));
                break;

            case PropertyPattern { TypeTest: { } typeTest }:
                JudgeTypeTests(context, scrutinee, typeTest);
                break;

            case NegatedPattern negated:
                JudgeTypeTests(context, scrutinee, negated.Operand);
                break;

            case ConjunctionPattern conjunction:
                foreach(var operand in conjunction.Operands)
                {
                    JudgeTypeTests(context, scrutinee, operand);
                }

                break;

            case DisjunctionPattern disjunction:
                foreach(var operand in disjunction.Operands)
                {
                    JudgeTypeTests(context, scrutinee, operand);
                }

                break;
        }
    }

    private static void JudgeStorage(AnalysisContext context, MemberType container)
    {
        foreach(var field in (container as ConcreteType)?.FieldsList ?? [])
        {
            if(RefStructPositions.Field(container, field) is { } refusal && (field.DeclarationNode ?? Declarations.NodeOf(container)) is { } at)
            {
                context.Report(refusal, at, [], DiagnosticSnapshot.Type(field.Type), DiagnosticSnapshot.Type(container, container.Name));
            }
        }

        foreach(var property in container.PropertiesList)
        {
            if(RefStructPositions.Property(container, property) is { } refusal && (property.DeclarationNode ?? Declarations.NodeOf(container)) is { } at)
            {
                context.Report(refusal, at, [], DiagnosticSnapshot.Type(property.Type), DiagnosticSnapshot.Type(container, container.Name));
            }
        }
    }

    private static void JudgeSlots(AnalysisContext context, MemberType conformer)
    {
        if(conformer is not ConcreteType { DeclarationNode: { } at })
        {
            return;
        }

        var reached = ConformanceAnalyzer.Reached(TypeSlots.Reached(conformer), context.Model.TypeInterner, conformer);
        foreach(var slot in reached.SelectMany(each => each.Abstract.TypeSlotsList).Distinct())
        {
            if(TypeSlots.Filler(slot, conformer) is { } filler && RefStructPositions.Slot(slot, filler) is { } refusal)
            {
                context.Report(refusal, at, [], DiagnosticSnapshot.Type(filler));
            }
        }
    }

    private static void Report(AnalysisContext context, CompositeKind kind, IMistType held, SyntaxNode at, IReadOnlyList<Expression> about)
    {
        if(!context.IsInSource(at))
        {
            return;
        }

        if(kind == CompositeKind.Union)
        {
            context.Report(ProgramAnalysisDiagnostics.RefStructUnionConstituent, at, about, DiagnosticSnapshot.Type(held));
            return;
        }

        if(kind == CompositeKind.TypeArgument)
        {
            context.Report(ProgramAnalysisDiagnostics.RefStructTypeArgument, at, about, DiagnosticSnapshot.Type(held));
            return;
        }

        var (position, reason) = RefStructPositions.Element(kind);
        context.Report(ProgramAnalysisDiagnostics.RefStructElement, at, about, DiagnosticSnapshot.Type(held), new EnumValue(position), new NameValue(reason));
    }
}