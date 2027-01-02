using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model.Scopes;

internal static class DeclaringChain
{
    public static IReadOnlyList<IMistType> Outward(IMistType? innermost)
    {
        var chain = new List<IMistType>();
        for(var current = innermost; current is not null; current = current.DeclaringType)
        {
            chain.Add(current);
        }

        return chain;
    }
}