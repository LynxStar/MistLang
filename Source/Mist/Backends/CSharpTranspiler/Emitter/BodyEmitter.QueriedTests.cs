using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// A type test in a query, which <see cref="QueriedValues"/> names when it compares more than the C# type. Only a bare
    /// test is named, because a binding is read past it, and so is a value a capture evaluates.
    /// </summary>
    private static string? QueriedTest(Expression test, DiagnosticBag diagnostics)
    {
        var tested = !QueriedValues.Names ? null : test switch
        {
            IsPatternExpression { Pattern: TypeTestPattern { Binding: null, Refinement: null } pattern } match when Evaluated(pattern).Count == 0 => match.Scrutinee,
            AsExpression { Refinement: null } conversion when CheckedAtRuntime(conversion) && !conversion.Captures.Any(Evaluates) => conversion.Operand,
            _ => null,
        };

        if(tested is null)
        {
            return null;
        }

        var value = RenderAt(tested, PostfixPrecedence, diagnostics);
        return QueriedValues.Tested(() => TypeNameEmitter.Emit(test.Type), () =>
        {
            var passed = QueriedValues.Captured(tested, TypeNameEmitter.Emit(tested.Type), value);
            using var bound = new BoundCallScope(new Dictionary<Expression, string>(ReferenceEqualityComparer.Instance) { [tested] = passed });
            var written = new CSharpWriter();
            EmitUnchecked(test, written, diagnostics);
            return written.ToString();
        });
    }
}
