using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

/// <summary>
/// Type arguments written as names, <c>[a b]</c> for a bound pack and <c>... x</c> for a spread. One name is one object.
/// The test says how a pack is made.
/// </summary>
internal sealed class PackNotation(Func<IReadOnlyList<IMistType>, IMistType> pack)
{
    private readonly Dictionary<string, IMistType> named = [];

    /// <summary>
    /// A slot is '.' for an ordinary parameter, 'U' for an unbracketed pack and 'B' for a bracketed one.
    /// </summary>
    public static List<TypeParameter> Slots(string kinds)
    {
        return [.. kinds.Select((kind, index) => new TypeParameter($"T{index}", index, new Scope(null), null)
        {
            PackKind = kind switch
            {
                'U' => TypePackKind.Unbracketed,
                'B' => TypePackKind.Bracketed,
                _ => TypePackKind.None,
            },
        })];
    }

    public List<IMistType> Arguments(string text)
    {
        return List(new Queue<string>(text.Replace("[", " [ ").Replace("]", " ] ").Split(' ', StringSplitOptions.RemoveEmptyEntries)));
    }

    private List<IMistType> List(Queue<string> tokens)
    {
        var items = new List<IMistType>();
        while(tokens.TryDequeue(out var token) && token != "]")
        {
            items.Add(Item(token, tokens));
        }

        return items;
    }

    private IMistType Item(string token, Queue<string> tokens)
    {
        return token switch
        {
            "[" => pack(List(tokens)),
            "..." => Spread(Item(tokens.Dequeue(), tokens)),
            _ => Remember(token, () => new TypeParameter(token, 0, new Scope(null), null)),
        };
    }

    private IMistType Spread(IMistType operand)
    {
        return Remember($"{operand.Name}...", () => new SpreadType(operand));
    }

    private IMistType Remember(string name, Func<IMistType> create)
    {
        if(!named.TryGetValue(name, out var type))
        {
            named[name] = type = create();
        }

        return type;
    }
}