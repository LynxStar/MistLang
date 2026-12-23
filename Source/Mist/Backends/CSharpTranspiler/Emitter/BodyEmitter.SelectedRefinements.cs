using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// Decided here where the value's predicate is, and otherwise by testing each predicate at run time. The last is
    /// not tested, since Stage 5 has proved that the value satisfies one of them.
    /// </summary>
    private static bool EmitSelectedRefinement(Expression value, IMistType? slot, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var refinements = UnionEntry.Refinements(value, slot);

        if(refinements.Count == 0)
        {
            return false;
        }

        if(refinements.FirstOrDefault(refinement => RefinementDecision.Satisfies(value, refinement.Constituent)) is { Entry: { } selected, Constituent: var satisfied })
        {
            writer.Append($"{selected}(({TypeNameEmitter.Emit(satisfied)})");
            EmitSubExpression(value, PrefixPrecedence, writer, diagnostics);
            writer.Append(")");
            return true;
        }

        var bound = TemporaryName();
        writer.Append("(");
        EmitSubExpression(value, RelationalPrecedence, writer, diagnostics);
        writer.Append($" is var {bound} ? ");

        foreach(var (constituent, entry) in refinements.SkipLast(1))
        {
            var held = $"({TypeNameEmitter.Emit(constituent)}){bound}";
            var tests = Predicates(TypeNameEmitter.Closed(constituent)).Select(predicate => RenderPatternCondition(predicate, held, diagnostics));
            writer.Append($"{string.Join(" && ", tests)} ? {entry}({held}) : ");
        }

        writer.Append($"{refinements[^1].Entry}(({TypeNameEmitter.Emit(refinements[^1].Constituent)}){bound}) : default)");
        return true;
    }
}