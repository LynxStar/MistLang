using System.Globalization;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal static class RefinementFindings
{
    public static void Report(
        AnalysisContext context, Admitted known, Expression value, Requirement required, SlotValue target, Expression at,
        string? onConstraint, Expression? onIndex = null, Proof? proof = null)
    {
        var predicate = Describe(required);
        IReadOnlyList<Expression> about = onIndex is not null ? [value, onIndex] : [value, at];

        if(proof is Exhausted)
        {
            context.Report(ProgramAnalysisDiagnostics.RefinementProofExhausted, at.Node, about, new NameValue(predicate), new NameValue(Display(value)));
            return;
        }

        var shown = Case(proof);

        if(onIndex is not null)
        {
            if(known.Intervals is [var only] && only.Low == only.High && !required.Values.Contains(only.Low))
            {
                context.Report(ProgramAnalysisDiagnostics.IndexOutOfBounds, at.Node, about, new NameValue(only.Low.ToString(CultureInfo.InvariantCulture)), target, new NameValue(predicate), shown);
            }
            else
            {
                context.Report(ProgramAnalysisDiagnostics.IndexUnproven, at.Node, about, new NameValue(Display(value)), target, new NameValue(predicate), shown);
            }
        }
        else if(onConstraint is not null)
        {
            if(Violating(value, known, required) is { } constant)
            {
                context.Report(ProgramAnalysisDiagnostics.ConstraintViolated, at.Node, about, new NameValue(constant.ToString(CultureInfo.InvariantCulture)), new NameValue(predicate), new NameValue(onConstraint), shown);
            }
            else
            {
                context.Report(ProgramAnalysisDiagnostics.ConstraintUnproven, at.Node, about, new NameValue(Display(value)), new NameValue(predicate), new NameValue(onConstraint), shown);
            }
        }
        else if(Violating(value, known, required) is { } constant)
        {
            context.Report(ProgramAnalysisDiagnostics.RefinementViolated, at.Node, about, new NameValue(constant.ToString(CultureInfo.InvariantCulture)), new NameValue(predicate), target, shown);
        }
        else if(Requirement.Refined(value.Type) is not null)
        {
            context.Report(ProgramAnalysisDiagnostics.RefinementNotImplied, at.Node, about, DiagnosticSnapshot.Type(value.Type), target, new NameValue(known.ToString()), new NameValue(predicate), shown);
        }
        else
        {
            context.Report(ProgramAnalysisDiagnostics.RefinementUnproven, at.Node, about, DiagnosticSnapshot.Type(value.Type), target, new NameValue(predicate), shown);
        }
    }

    public static OptionalValue Case(Proof? proof)
    {
        return new OptionalValue(SlotKind.Name, proof is Refuted refuted && FailingCase.Describe(refuted) is { } failing ? new NameValue($" ({failing})") : null);
    }

    public static void ReportPosition(
        AnalysisContext context, Admitted position, Requirement required, Storm.Runtime.SyntaxNode at, string shown, string parameter,
        IReadOnlyList<Expression> about)
    {
        var predicate = Describe(required);

        if(Lengths.Exact(position) is { } only && !required.Values.Contains(only))
        {
            context.Report(ProgramAnalysisDiagnostics.ConstraintViolated, at, about, new NameValue(only.ToString(CultureInfo.InvariantCulture)), new NameValue(predicate), new NameValue(parameter), Case(null));
        }
        else
        {
            context.Report(ProgramAnalysisDiagnostics.ConstraintUnproven, at, about, new NameValue(shown), new NameValue(predicate), new NameValue(parameter), Case(null));
        }
    }

    public static void ReportUnreadable(
        AnalysisContext context, Expression value, IMistType constituent, TypeValue target, Expression at, string? onConstraint, Proof? proof = null)
    {
        var predicate = Describe(constituent);

        if(proof is Exhausted)
        {
            context.Report(ProgramAnalysisDiagnostics.RefinementProofExhausted, at.Node, [value, at], new NameValue(predicate), new NameValue(Display(value)));
        }
        else if(onConstraint is not null)
        {
            context.Report(ProgramAnalysisDiagnostics.ConstraintUnproven, at.Node, [value, at], new NameValue(Display(value)), new NameValue(predicate), new NameValue(onConstraint), Case(proof));
        }
        else
        {
            context.Report(ProgramAnalysisDiagnostics.RefinementUnproven, at.Node, [value, at], DiagnosticSnapshot.Type(value.Type), target, new NameValue(predicate), Case(proof));
        }
    }

    public static void ReportLiteral(
        AnalysisContext context, Expression value, IMistType constituent, TypeValue target, Expression at, string? onConstraint,
        LiteralValue? literal, TimeSpan matchLimit, Proof? proof = null)
    {
        if(LiteralPredicates.Decide(constituent, literal, matchLimit) != false)
        {
            ReportUnreadable(context, value, constituent, target, at, onConstraint, proof);
            return;
        }

        context.Report(
            onConstraint is null ? ProgramAnalysisDiagnostics.RefinementViolated : ProgramAnalysisDiagnostics.ConstraintViolated,
            at.Node, [value, at], new NameValue(literal!.ToString()), new NameValue(Describe(constituent)),
            onConstraint is null ? target : new NameValue(onConstraint), Case(null));
    }

    public static void ReportPositionUnreadable(
        AnalysisContext context, IMistType slot, Storm.Runtime.SyntaxNode at, string shown, string parameter, IReadOnlyList<Expression> about)
    {
        context.Report(ProgramAnalysisDiagnostics.ConstraintUnproven, at, about, new NameValue(shown), new NameValue(Describe(slot)), new NameValue(parameter), Case(null));
    }

    public static TypeValue Snapshot(IMistType type)
    {
        return Requirement.IsAnonymous(type)
            ? DiagnosticSnapshot.Type(type, $"{TypeDisplay.Diagnostic(type)} where {Describe(type)}")
            : DiagnosticSnapshot.Type(type);
    }

    private static string Describe(IMistType constituent)
    {
        return Requirement.Refined(constituent) is RefinedType refined
            ? Requirement.Refined(refined.BaseType) is null ? Describe(refined.Predicate) : $"{Describe(refined.BaseType)} and {Describe(refined.Predicate)}"
            : TypeDisplay.Diagnostic(constituent);
    }

    internal static string Describe(Pattern? pattern)
    {
        return pattern switch
        {
            ComparisonPattern { Kind: ComparisonKind.Equal, Bound: var bound } => Shown(bound),
            ComparisonPattern { Kind: var kind, Bound: var bound } => $"{Symbol(kind)} {Shown(bound)}",
            ConjunctionPattern conjunction => string.Join(" and ", conjunction.Operands.Select(Describe)),
            DisjunctionPattern disjunction => $"({string.Join(" or ", disjunction.Operands.Select(Describe))})",
            NegatedPattern negated => $"not {Describe(negated.Operand)}",
            PropertyPattern property => $"{{ {string.Join(", ", property.Subpatterns.Select(sub => $"{sub.MemberName}: {Describe(sub.Pattern)}"))} }}",
            RegexPattern regex => $"`{regex.Pattern.Replace("\\\"", "\"").Replace("\\\\", "\\")}`",
            TypeTestPattern { Refinement: { } refinement } test => $"{TypeDisplay.Diagnostic(test.NarrowedType)} {Describe(refinement)}",
            TypeTestPattern test => TypeDisplay.Diagnostic(test.NarrowedType),
            _ => "_",
        };
    }

    private static string Shown(Expression bound)
    {
        return bound is LiteralExpression { Value: string text } ? $"\"{text}\"" : Display(bound);
    }

    private static long? Violating(Expression value, Admitted known, Requirement required)
    {
        return (Requirement.Constant(value) ?? Lengths.Exact(known)) is { } only && !required.Values.Contains(only) ? only : null;
    }

    public static string Display(Expression expression)
    {
        return Display(expression, expression.Type);
    }

    // A member is read from the value an optional receiver holds, so a receiver spelled by its type is spelled by the held one.
    private static string Display(Expression expression, IMistType spelled)
    {
        return expression switch
        {
            LocalReferenceExpression local => local.Local.Name,
            FieldReferenceExpression field => field.Field.Name,
            PropertyReferenceExpression property => property.Property.Name,
            ThisExpression => "this",
            TypeReferenceExpression { ReferencedType: TypeParameter { IsDependent: true } named } => named.Name,
            MemberAccessExpression access => $"{Receiver(access.Receiver, OptionalUnion.InnerType(SlotReads.Plain(access.Receiver.Type)) ?? access.Receiver.Type)}.{access.MemberName}",
            LiteralExpression { Value: bool constant } => constant ? "true" : "false",
            LiteralExpression { Value: { } constant } => Convert.ToString(constant, CultureInfo.InvariantCulture) ?? "",
            UnaryExpression { OperatorKind: UnaryOperatorKind.FromEnd, Operand: var offset } => $"^{Display(offset)}",
            UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operand: LiteralExpression { Value: not null } negated } => $"-{Display(negated)}",
            UnaryExpression { OperatorKind: UnaryOperatorKind.Negate, Operator: null or { Modifiers.IsIntrinsic: true }, Operand: var negated } => $"-{Grouped(negated)}",
            BinaryExpression { OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply or BinaryOperatorKind.Divide or BinaryOperatorKind.Modulo, Operator: null or { Modifiers.IsIntrinsic: true } } binary
                => $"{(binary.OperatorKind is BinaryOperatorKind.Add or BinaryOperatorKind.Subtract ? Display(binary.Left) : Grouped(binary.Left))} {Arithmetic(binary.OperatorKind)} {(binary.OperatorKind == BinaryOperatorKind.Add ? Display(binary.Right) : Grouped(binary.Right))}",
            RangeExpression range => $"{(range.Start is { } start ? Display(start) : "")}..{(range.End is { } end ? Display(end) : "")}",
            InvocationExpression { Node: AwaitExpressionUnaryNode } call when TaskResult.Dropped(call) is { } task => $"await {Grouped(task)}",
            InvocationExpression call => $"{(call.Receiver is MethodReferenceExpression callee ? callee.Method.Name : Receiver(call.Receiver))}({Listed(call.Arguments)})",
            NewExpression created => $"new {TypeDisplay.Diagnostic(created.Type)}({Listed(created.Arguments)})",
            ArrayCreationExpression creation => $"new {TypeDisplay.Diagnostic(creation.ElementType)}[{Display(creation.Size)}]",
            StackallocExpression allocation => $"stackalloc {TypeDisplay.Diagnostic(allocation.ElementType)}[{Display(allocation.Size)}]",
            ArrayLiteralExpression literal => $"[{Listed(literal.Elements)}]",
            FlagsLiteralExpression literal => $"[{Listed(literal.Elements)}]",
            FlagReadExpression read => $"{Receiver(read.Receiver)}[{Display(read.Flags)}]",
            CompoundAssignmentExpression { Value: FlagChangeExpression change } write => Changed(write.Target, change),
            BinaryExpression { Right: FlagChangeExpression change } changed => Changed(changed.Left, change),
            CompoundAssignmentExpression { IncrementForm: IncrementForm.Postfix } step => $"{Display(step.Target)}{Arithmetic(step.OperatorKind)}{Arithmetic(step.OperatorKind)}",
            CompoundAssignmentExpression { IncrementForm: IncrementForm.Prefix } step => $"{Arithmetic(step.OperatorKind)}{Arithmetic(step.OperatorKind)}{Display(step.Target)}",
            CompoundAssignmentExpression compound => $"{Display(compound.Target)} {Arithmetic(compound.OperatorKind)}= {Display(compound.Value)}",
            ImplicitConversionExpression conversion => Display(conversion.Operand),
            SpreadSourceExpression source => Display(source.Operand, spelled),
            SpreadSourceReadExpression read => Display(read.Source, spelled),
            CastExpression cast => $"({TypeDisplay.Diagnostic(cast.TargetType)}){Grouped(cast.Operand)}",
            _ => TypeDisplay.Diagnostic(spelled),
        };
    }

    public static string Receiver(Expression expression)
    {
        return Receiver(expression, expression.Type);
    }

    private static string Receiver(Expression expression, IMistType spelled)
    {
        var text = Display(expression, spelled);
        return IsAwait(expression) ? $"({text})" : text;
    }

    private static bool IsAwait(Expression expression)
    {
        return expression switch
        {
            InvocationExpression { Node: AwaitExpressionUnaryNode } call => TaskResult.Dropped(call) is not null,
            ImplicitConversionExpression conversion => IsAwait(conversion.Operand),
            SpreadSourceExpression source => IsAwait(source.Operand),
            SpreadSourceReadExpression read => IsAwait(read.Source),
            _ => false,
        };
    }

    private static string Changed(Expression target, FlagChangeExpression change)
    {
        return $"{Display(target)}[{Display(change.Flags)}] = {Display(change.On)}";
    }

    private static string Listed(IEnumerable<Expression> expressions)
    {
        return string.Join(", ", expressions.Select(Display));
    }

    private static string Grouped(Expression operand)
    {
        return operand is BinaryExpression { OperatorKind: BinaryOperatorKind.Add or BinaryOperatorKind.Subtract or BinaryOperatorKind.Multiply or BinaryOperatorKind.Divide or BinaryOperatorKind.Modulo }
            ? $"({Display(operand)})" : Display(operand);
    }

    private static string Arithmetic(BinaryOperatorKind kind)
    {
        return kind switch
        {
            BinaryOperatorKind.Subtract => "-",
            BinaryOperatorKind.Multiply => "*",
            BinaryOperatorKind.Divide => "/",
            BinaryOperatorKind.Modulo => "%",
            _ => "+",
        };
    }

    public static string Describe(Requirement required)
    {
        var parts = new List<string>();

        if(!required.Values.IsEverything)
        {
            parts.Add(required.Values.ToString());
        }

        foreach(var bound in required.Bounds)
        {
            parts.Add($"{Symbol(bound.Kind)} {(bound.Operand is { } operand ? Display(operand) : bound.Name)}");
        }

        return parts.Count == 0 ? "anything" : string.Join(" and ", parts);
    }

    private static string Symbol(ComparisonKind kind)
    {
        return kind switch
        {
            ComparisonKind.LessThan => "<",
            ComparisonKind.LessThanOrEqual => "<=",
            ComparisonKind.GreaterThan => ">",
            ComparisonKind.GreaterThanOrEqual => ">=",
            _ => "==",
        };
    }
}