using System.Collections.Immutable;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Model;

internal interface IVariadicUseFacts
{
    IMethod? SourceOf(IMethod method);

    bool IsPack(ITypeParameter parameter);

    ImmutableArray<IMistType>? ElementsOf(IMistType argument);

    bool IsSpread(IMistType element);
}

internal sealed class VariadicUseGroup(IMethod method)
{
    private readonly SortedDictionary<string, IReadOnlyList<int>> widths = new(StringComparer.Ordinal);

    public IMethod Method { get; } = method;

    public IReadOnlyCollection<IReadOnlyList<int>> Widths => widths.Values;

    internal bool Add(IReadOnlyList<int> observed)
    {
        return widths.TryAdd(string.Join("_", observed), observed);
    }
}

internal sealed class VariadicUseLog(IVariadicUseFacts facts)
{
    private readonly Dictionary<IMethod, VariadicUseGroup> byMethod = [];
    private readonly List<VariadicUseGroup> uses = [];

    public IReadOnlyList<VariadicUseGroup> Uses => uses;

    public void Record(IMethod method, IReadOnlyList<IMistType> typeArguments)
    {
        if(Observe(method.TypeParameters, typeArguments) is { Count: > 0 } observed)
        {
            _ = RecordWidths(method, observed);
        }
    }

    public bool RecordWidths(IMethod method, IReadOnlyList<int> observed)
    {
        var declaration = facts.SourceOf(method) ?? method;

        if(!byMethod.TryGetValue(declaration, out var group))
        {
            group = new VariadicUseGroup(declaration);
            byMethod.Add(declaration, group);
            uses.Add(group);
        }

        return group.Add(observed);
    }

    public IReadOnlyCollection<IReadOnlyList<int>> WidthsOf(IMethod method)
    {
        return byMethod.TryGetValue(facts.SourceOf(method) ?? method, out var group) ? group.Widths : [];
    }

    public void Absorb(VariadicUseLog attempted)
    {
        foreach(var group in attempted.uses)
        {
            foreach(var observed in group.Widths)
            {
                _ = RecordWidths(group.Method, observed);
            }
        }
    }

    // One call fixes every pack or none: two packs used at (2, 1) need that declaration, not the four a cross product names.
    private List<int>? Observe(IReadOnlyList<ITypeParameter> parameters, IReadOnlyList<IMistType> typeArguments)
    {
        var observed = new List<int>();

        for(var i = 0; i < parameters.Count && i < typeArguments.Count; i++)
        {
            if(!facts.IsPack(parameters[i]))
            {
                continue;
            }

            if(facts.ElementsOf(typeArguments[i]) is not { } elements || elements.Any(facts.IsSpread))
            {
                return null;
            }

            observed.Add(elements.Length);
        }

        return observed;
    }
}