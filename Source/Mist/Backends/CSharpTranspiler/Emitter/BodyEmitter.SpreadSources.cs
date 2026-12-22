using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static Dictionary<Expression, string>? spreadSources;

    /// <summary>
    /// A spread's tuple, evaluated in place and kept in a pattern variable the later elements read. A pattern
    /// variable rather than a statement ahead of the call, because a call also stands where C# admits no statement:
    /// a constructor chain, an expression lambda, a loop's condition. C# holds it assigned after the conditional,
    /// a <c>var</c> pattern never failing. Each rendering names its own, so a call written twice declares two.
    /// </summary>
    private static string KeepSpreadSource(Expression source, Expression operand, DiagnosticBag diagnostics)
    {
        var type = TypeNameEmitter.EmitInferable(operand.Type);
        var value = Render(operand, diagnostics);
        var local = TemporaryName();
        spreadSources ??= new(ReferenceEqualityComparer.Instance);
        spreadSources[source] = local;

        return $"({(type == "var" ? $"({value})" : $"({type})({value})")} is var {local} ? {local} : default!)";
    }

    private static bool EmitAfterEmptySpreads(Expression expression, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(UnitHoisting.PlanInline(expression) is not { Count: > 0 } steps)
        {
            return false;
        }

        using var ahead = new UnitHoisting.Hoisting([], []);
        for(var i = 0; i < steps.Count; i++)
        {
            writer.Append(i == 0 ? "(" : " && ");
            EmitInlineSpill(steps[i], ahead, writer, diagnostics);
        }

        var returnsLocation = ReturnsLocation(expression)
            && !GenericReadonlyLoan.ReturnsLoan((expression as InvocationExpression)?.Method);
        writer.Append(returnsLocation ? " ? ref " : " ? ");
        EmitUnmarked(expression, writer, diagnostics);
        if(returnsLocation)
        {
            LifetimeLowering.RequireRuntime();
            writer.Append($" : ref MistOwnership.NoMatchingLocation<{TypeNameEmitter.EmitInferable(expression.Type)}>())");
        }
        else
        {
            writer.Append(" : default!)");
        }

        return true;
    }

    private static string KeptSpreadSource(Expression source)
    {
        return spreadSources?.GetValueOrDefault(source)
            ?? throw new InvalidOperationException("ICE: a spread's later element was emitted before the tuple it reads.");
    }
}