using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The interned types that carry a declared parameter, in interning order, which decides the order
/// instances are admitted and so emitted in. The interner only appends, so each query reads what was
/// interned since the last one and returns a snapshot the caller can intern under.
/// </summary>
internal sealed class InternedMentions<T>(
    IReadOnlyCollection<T> interned, Func<T, IEnumerable<TypeParameter>> carried, Func<T, bool> alwaysIncluded)
    where T : IMistType
{
    private readonly List<T> indexed = [];

    private readonly List<int> always = [];

    private readonly Dictionary<TypeParameter, List<int>> mentions = [];

    private int read;

    public IReadOnlyList<T> Of(IEnumerable<TypeParameter> parameters)
    {
        Extend();
        var found = new SortedSet<int>(always);

        foreach(var parameter in parameters)
        {
            if(mentions.TryGetValue(parameter, out var positions))
            {
                found.UnionWith(positions);
            }
        }

        return [.. found.Select(position => indexed[position])];
    }

    private void Extend()
    {
        if(read == interned.Count)
        {
            return;
        }

        foreach(var type in interned.Skip(read))
        {
            var parameters = carried(type).Select(TypeParameterReach.Source).Distinct().ToList();
            var included = alwaysIncluded(type);

            if(parameters.Count > 0 || included)
            {
                indexed.Add(type);
            }

            foreach(var parameter in parameters)
            {
                if(!mentions.TryGetValue(parameter, out var positions))
                {
                    positions = [];
                    mentions.Add(parameter, positions);
                }

                positions.Add(indexed.Count - 1);
            }

            if(included)
            {
                always.Add(indexed.Count - 1);
            }
        }

        read = interned.Count;
    }
}