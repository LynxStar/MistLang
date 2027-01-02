using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class RefinementSteps(SyntaxNode node, Func<RefinedType, Pattern?> predicateOf) : IRefinementSteps
{
    private List<Pattern>? operands;

    public object? Predicate(IRefinedType refined)
    {
        return predicateOf((RefinedType)refined);
    }

    public IReadOnlyList<object>? Operands(object pattern)
    {
        return (pattern as ConjunctionPattern)?.Operands;
    }

    public void Add(object pattern)
    {
        (operands ??= []).Add((Pattern)pattern);
    }

    public object Conjoin(IRefinedType refined)
    {
        var result = new ConjunctionPattern(node, refined, operands ?? []);
        operands = null;
        return result;
    }
}