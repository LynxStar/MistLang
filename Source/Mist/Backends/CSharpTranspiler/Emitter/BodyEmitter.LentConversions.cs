using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<Expression, string>? heldConversions;

    [ThreadStatic]
    private static Expression? statementCall;

    [ThreadStatic]
    private static Dictionary<InvocationExpression, List<string>>? restoredAfterStatement;

    // A member value lent to a union or optional parameter is converted into a carrier C# cannot alias, so the carrier is
    // named and its member is stored back into the lender when the call returns (ownership-v3 Requirement 7.1).
    private static List<LentConversion> LentConversions(InvocationExpression invocation)
    {
        var method = invocation.Method;
        var parameters = method?.SourceDeclaration is not null ? AsyncPromotion.Declaration(method).ParametersList : invocation.Parameters;
        if(method is null || parameters is null || FlattenedTupleSlot(parameters) is not null || method.Modifiers.IsRef
            || invocation.Type is ErrorType)
        {
            return [];
        }

        var arguments = invocation.Arguments;
        var lent = new List<LentConversion>();
        for(var index = 0; index < arguments.Count && index < parameters.Count; index++)
        {
            var argument = arguments[index];
            var operand = argument is ImplicitConversionExpression { Operator: null } conversion ? conversion.Operand : argument;
            if(ArgumentKeywords.BorrowsByRef(parameters[index], method) && !AsyncLentLocations.TakesCell(method, parameters[index])
                && invocation.ParameterTypes is { } targets && index < targets.Count
                && TypeNameEmitter.Closed(targets[index]) is var carrier && !SameLocationType(operand.Type, carrier)
                && LentMember(LocationOperand(operand), carrier) is { } lender
                && !arguments.Skip(index + 1).Any(ContainsAwait))
            {
                lent.Add(new LentConversion(argument, lender, carrier));
            }
        }

        return OptionalUnion.IsVoid(invocation.Type) && !ReferenceEquals(statementCall, invocation) ? [] : lent;
    }

    private static Expression? LentMember(Expression lender, IMistType carrier)
    {
        return lender is not LocalReferenceExpression { IsNarrowed: true }
            && LendingConvention.Located(lender.Type) && LendingConvention.Located(carrier)
            && !NeedsHeldLocation(lender)
            && PlanLocation(lender).KindFor(lender, readOnly: false) == LocationKind.Direct
            && StoredLocations.Of("_", carrier, lender.Type) is not null
                ? lender
                : null;
    }

    private static void EmitRestoringCall(InvocationExpression invocation, Action emitCall, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var lent = LentConversions(invocation);
        if(lent.Count == 0)
        {
            emitCall();
            return;
        }

        LifetimeLowering.RequireRuntime();
        var outer = heldConversions;
        heldConversions = new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance);
        var restores = new List<(string Lender, string Value)>();
        foreach(var conversion in lent)
        {
            var held = TemporaryName();
            heldConversions[conversion.Argument] = held;
            restores.Add((RenderLocation(conversion.Lender, diagnostics),
                StoredLocations.Of($"{held}[0]", conversion.Carrier, conversion.Lender.Type)!));
        }

        var returnsValue = !OptionalUnion.IsVoid(invocation.Type);
        try
        {
            if(returnsValue)
            {
                writer.Append(string.Concat(restores.Select(_ => $"{TypeNames.Of("MistOwnership")}.Restored(")));
            }

            emitCall();
        }
        finally
        {
            heldConversions = outer;
        }

        if(returnsValue)
        {
            writer.Append(string.Concat(restores.Select(restore => $", ref {restore.Lender}, {restore.Value})")));
            return;
        }

        (restoredAfterStatement ??= new(ReferenceEqualityComparer.Instance))[invocation] = [.. restores.Select(restore => $"{restore.Lender} = {restore.Value};")];
    }

    private static bool EmitHeldConversion(Expression argument, IMistType? target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(heldConversions is null || !heldConversions.TryGetValue(argument, out var held) || target is null)
        {
            return false;
        }

        writer.Append($"{TypeNames.Of("MistOwnership")}.Held(new {TypeNameEmitter.EmitInferable(target)}[] {{ ");
        EmitCoerced(argument, target, writer, diagnostics);
        writer.Append($" }}, out var {held})[0]");
        return true;
    }

    private static void EmitStatementCall(Expression expression, Action emit, CSharpWriter writer)
    {
        var outerCall = statementCall;
        var outerRestores = restoredAfterStatement;
        statementCall = Operands.Unwrapped(expression) as InvocationExpression;
        restoredAfterStatement = null;
        try
        {
            emit();
            foreach(var restore in restoredAfterStatement?.Values.SelectMany(restores => restores) ?? [])
            {
                writer.WriteLine(restore);
            }
        }
        finally
        {
            statementCall = outerCall;
            restoredAfterStatement = outerRestores;
        }
    }

    private readonly record struct LentConversion(Expression Argument, Expression Lender, IMistType Carrier);
}