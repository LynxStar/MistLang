using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Model.Patterns;

internal static class RefinementPattern
{
    internal static Pattern? Compose(IMistType tested, SyntaxNode node, Func<RefinedType, Pattern?> predicateOf)
    {
        return (Pattern?)RefinementTests.Compose(tested, new RefinementSteps(node, predicateOf));
    }
}