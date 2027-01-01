using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The binder gives these nodes error types; their complaint is reported here about the operands,
/// whose types remain sound.
/// </summary>
internal sealed class OperatorAnalyzer : IProgramAnalyzer
{
    public string Id => "operator-and-positional-checks";

    public void Analyze(AnalysisContext context)
    {
        var judged = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var node in context.Nodes)
        {
            visit(node);
        }

        void visit(object node)
        {
            if(!judged.Add(node))
            {
                return;
            }

            foreach(var child in BodyWalker.ChildrenOf(node))
            {
                visit(child);
            }

            switch(node)
            {
                case InvocationExpression invocation:
                    RequireDerivable(context, invocation);
                    break;

                case CastExpression { Operator.CopiesDerivedClone: true } cast:
                    RequireDerivable(context, cast, context.Model.Clones.Judge(cast.Operand.Type).Kind == CloneKind.Refused ? cast.Operand.Type : cast.TargetType);
                    break;

                case BinaryExpression binary when binary.Type is ErrorType:
                    JudgeBinary(context, binary);
                    break;

                case CompoundAssignmentExpression { ResultType: ErrorType, Target: not TupleLiteralExpression } compound:
                    JudgeCompound(context, compound);
                    break;

                case UnaryExpression { Type: ErrorType } unary when OperatorDecision.Tie(unary.AmbiguousOperators) is { } tie:
                    context.Refuse(
                        unary, tie, [unary.Operand],
                        OperatorDecision.Callee(unary.AmbiguousOperators, $"operator '{Spelling(unary.OperatorKind)}'"), OperatorDecision.Signatures(unary.AmbiguousOperators));
                    break;

                case UnaryExpression unary when unary.Type is ErrorType
                    && !context.HasFailure(unary.Operand)
                    && OperatorDecision.Unary(unary.OperatorKind, unary.Operand.Type) is { } refused:
                    context.Refuse(
                        unary.OperatorKind == UnaryOperatorKind.BitwiseNot ? unary.Operand : unary, refused, [],
                        Operands(refused, Spelling(unary.OperatorKind), unary.Operand.Type, unary.Operand.Type,
                            unary.OperatorKind == UnaryOperatorKind.BitwiseNot ? OperatorDecision.Remedy(BinaryOperatorKind.BitwiseAnd, unary.Operand.Type, unary.Operand.Type, context.Model.TypeInterner) : null));
                    break;

                case MemberAccessExpression { IsConditional: true } access
                    when OperatorDecision.Conditional(access.Receiver.Type) is { } conditional:
                    context.Refuse(
                        access, conditional, [access.Receiver],
                        DiagnosticSnapshot.Type(access.Receiver.Type));
                    break;

                case CoalesceExpression coalesce when OperatorDecision.Coalescing(coalesce.Left.Type, assigns: false) is { } descriptor:
                    context.Refuse(coalesce, descriptor, [coalesce.Left], DiagnosticSnapshot.Type(coalesce.Left.Type));
                    break;

                case AssignmentExpression { IsCoalescing: true, Target: not TupleLiteralExpression } assignment
                    when OperatorDecision.Coalescing(StoredType(assignment.Target), assigns: true) is { } descriptor:
                    context.Refuse(assignment, descriptor, [assignment.Target], DiagnosticSnapshot.Type(StoredType(assignment.Target)));
                    break;

                case MemberAccessExpression { Receiver.Type: UnknownType, Member: null or NotFoundResult, Type: ErrorType } access:
                    context.Refuse(access, OperatorDecision.Member(access.Receiver.Type)!, [access.Receiver], new NameValue(access.MemberName));
                    break;

                case MemberAccessExpression { MemberName: "Clone", Member: NotFoundResult, IsFailed: false, Receiver: not TypeReferenceExpression } access:
                    var receiver = MemberResolution.Answering(access.IsConditional
                        ? OptionalLifting.NonVoidPortion(access.Receiver.Type, context.Model.TypeInterner)
                        : access.Receiver.Type);

                    if(CloneDerivation.IsInMist((receiver is ConstructedType constructed ? constructed.Definition : receiver) as MistType))
                    {
                        if(context.Model.Clones.Judge(receiver).Refusal is { } refusal)
                        {
                            context.Refuse(access, ProgramAnalysisDiagnostics.NotClonable, [access.Receiver],
                                DiagnosticSnapshot.Type(receiver), new NameValue(CloneDerivation.Describe(receiver, refusal)));
                        }
                        else
                        {
                            context.Refuse(access, ProgramModelDiagnostics.UnresolvedMember, [access.Receiver],
                                DiagnosticSnapshot.Type(receiver), new NameValue(access.MemberName));
                        }
                    }

                    break;
            }
        }
    }

    private static void RequireDerivable(AnalysisContext context, InvocationExpression invocation)
    {
        if((invocation.Method?.SourceDeclaration ?? invocation.Method) is { IsDerivedClone: true }
            && invocation.Receiver is MemberAccessExpression { Receiver: { } receiver })
        {
            RequireDerivable(context, invocation, receiver.Type);
        }
    }

    private static void RequireDerivable(AnalysisContext context, Expression copying, IMistType type)
    {
        if(context.Model.Clones.Judge(type).Refusal is { } refusal)
        {
            context.Report(
                ProgramAnalysisDiagnostics.NotClonable, copying.Node, [copying],
                DiagnosticSnapshot.Type(type), new NameValue(CloneDerivation.Describe(type, refusal)));
        }
    }

    private static void JudgeBinary(AnalysisContext context, BinaryExpression binary)
    {
        IMistType wellKnown(WellKnownType type)
        {
            return context.Model.TypesByFQN[type.FullyQualifiedName];
        }

        if(OperatorDecision.Tie(binary.AmbiguousOperators) is { } tie)
        {
            context.Refuse(
                binary, tie, [binary.Left, binary.Right],
                OperatorDecision.Callee(binary.AmbiguousOperators, $"operator '{Spelling(binary.OperatorKind)}'"), OperatorDecision.Signatures(binary.AmbiguousOperators));
            return;
        }

        if(OperatorDecision.Binary(binary.OperatorKind, binary.Left.Type, binary.Right.Type, wellKnown, context.Model.TypeInterner,
            OperatorAdmissibility.ConstantsOf(binary.Left, binary.Right)) is not { } descriptor)
        {
            return;
        }

        context.Refuse(
            InvalidBitwiseOperand(binary.OperatorKind, binary.Left, binary.Right) ?? binary, descriptor, [binary.Left, binary.Right],
            Operands(descriptor, Spelling(binary.OperatorKind), binary.Left.Type, binary.Right.Type,
                OperatorDecision.Remedy(binary.OperatorKind, binary.Left.Type, binary.Right.Type, context.Model.TypeInterner)));
    }

    private static void JudgeCompound(AnalysisContext context, CompoundAssignmentExpression compound)
    {
        var write = SourceWrite.Of(compound);
        IMistType wellKnown(WellKnownType type)
        {
            return context.Model.TypesByFQN[type.FullyQualifiedName];
        }

        var spelling = Spelling(compound.OperatorKind, compound.IncrementForm);

        if(OperatorDecision.Tie(compound.AmbiguousOperators) is { } tie)
        {
            context.Refuse(
                compound, tie, [write.Target, write.Operand],
                OperatorDecision.Callee(compound.AmbiguousOperators, $"operator '{spelling}'"), OperatorDecision.Signatures(compound.AmbiguousOperators));
            return;
        }

        var descriptor = compound.IncrementForm == IncrementForm.None
            ? OperatorDecision.Binary(compound.OperatorKind, write.Target.Type, write.Operand.Type, wellKnown, context.Model.TypeInterner,
                OperatorAdmissibility.ConstantsOf(write.Target, write.Operand))
            : OperatorDecision.Increment(write.Target.Type, compound.OperatorKind, wellKnown);

        if(descriptor is null || context.HasFailure(write.Target))
        {
            return;
        }

        context.Refuse(
            InvalidBitwiseOperand(compound.OperatorKind, write.Target, write.Operand) ?? compound, descriptor, [],
            Operands(descriptor, spelling, write.Target.Type, write.Operand.Type,
                OperatorDecision.Remedy(compound.OperatorKind, write.Target.Type, write.Operand.Type, context.Model.TypeInterner)));
    }

    private static Expression? InvalidBitwiseOperand(BinaryOperatorKind kind, Expression left, Expression right)
    {
        if(!BitwiseOperators.IsBinary(kind))
        {
            return null;
        }

        return BitwiseOperators.Width(left.Type) == 0 ? left : BitwiseOperators.Width(right.Type) == 0 ? right : null;
    }

    private static SlotValue[] Operands(MistDiagnostic descriptor, string spelling, IMistType left, IMistType right, OptionalValue? remedy = null)
    {
        SlotValue[] operands = [new NameValue(spelling), DiagnosticSnapshot.Type(left), DiagnosticSnapshot.Type(right)];

        return descriptor == ProgramAnalysisDiagnostics.OperatorNotApplicable
            ? [.. operands, remedy ?? new OptionalValue(SlotKind.Text, null)]
            : operands;
    }

    private static string Spelling(BinaryOperatorKind kind, IncrementForm form)
    {
        return form == IncrementForm.None
            ? Spelling(kind) + "="
            : kind == BinaryOperatorKind.Add ? "++" : "--";
    }

    private static string Spelling(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.Add or BinaryOperatorKind.Concatenate => "+",
            BinaryOperatorKind.Subtract => "-",
            BinaryOperatorKind.Multiply => "*",
            BinaryOperatorKind.Divide => "/",
            BinaryOperatorKind.Modulo => "%",
            BinaryOperatorKind.BitwiseAnd => "&",
            BinaryOperatorKind.BitwiseOr => "|",
            BinaryOperatorKind.ExclusiveOr => "^",
            BinaryOperatorKind.LeftShift => "<<",
            BinaryOperatorKind.RightShift => ">>",
            BinaryOperatorKind.Equal => "==",
            BinaryOperatorKind.NotEqual => "!=",
            BinaryOperatorKind.LessThan => "<",
            BinaryOperatorKind.GreaterThan => ">",
            BinaryOperatorKind.LessThanOrEqual => "<=",
            BinaryOperatorKind.GreaterThanOrEqual => ">=",
            BinaryOperatorKind.LogicalAnd => "&&",
            BinaryOperatorKind.LogicalOr => "||",
            _ => kind.ToString(),
        };
    }

    private static IMistType StoredType(Expression target)
    {
        return target is MemberAccessExpression { IsConditional: true, PresentType: { } stored } ? stored : target.Type;
    }

    private static string Spelling(UnaryOperatorKind kind)
    {
        return kind switch
        {
            UnaryOperatorKind.BitwiseNot => "~",
            UnaryOperatorKind.Negate => "-",
            UnaryOperatorKind.LogicalNot => "!",
            _ => kind.ToString(),
        };
    }
}