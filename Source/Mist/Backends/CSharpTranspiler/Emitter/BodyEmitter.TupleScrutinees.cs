using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    /// <summary>
    /// C# tests the elements of a tuple literal without building the tuple, and tests a by-value local in place, so it sees
    /// what a later element stored there. It copies the elements itself in a switch statement and once an arm has a guard.
    /// </summary>
    private static UnitHoisting.Hoisting? CopyChangedElements(Expression scrutinee, DiagnosticBag diagnostics)
    {
        if(Operands.Unwrapped(scrutinee) is not TupleLiteralExpression literal)
        {
            return null;
        }

        var changed = literal.Elements.Where((element, at) => UnitHoisting.ChangesLater(element, literal.Elements.Skip(at + 1))).ToList();
        if(changed.Count == 0)
        {
            return null;
        }

        var copies = new UnitHoisting.Hoisting([], []);
        foreach(var element in changed)
        {
            var copy = TemporaryName();
            copies.Bind(element, $"({Render(element, diagnostics)} is var {copy} ? {copy} : default!)");
        }

        return copies;
    }
}