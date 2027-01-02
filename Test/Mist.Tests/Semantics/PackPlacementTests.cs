using System.Reflection;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PackPlacementTests
{
    private readonly TypeInterner interner = new();
    private readonly IMistType domain = new TypeParameter("Domain", 0, new Scope(null), null);
    private readonly Dictionary<string, IMistType> named = [];

    /// <summary>
    /// A slot is '.' for an ordinary parameter, 'U' for an unbracketed pack and 'B' for a bracketed one.
    /// </summary>
    [Theory]
    [InlineData("U", "", "[]")]
    [InlineData("U", "a b", "[a b]")]
    [InlineData("U.", "a", "[] a")]
    [InlineData("U.", "a b c", "[a b] c")]
    [InlineData(".U", "a", "a []")]
    [InlineData(".U", "a b c", "a [b c]")]
    [InlineData(".U.", "a b", "a [] b")]
    [InlineData(".U.", "a b c d", "a [b c] d")]
    [InlineData(".U.", "a [] b", "a [] b")]
    [InlineData(".U.", "a [b c] d", "a [b c] d")]
    [InlineData(".U.", "a [b] [c] d", "a [[b] [c]] d")]
    [InlineData(".U.", "a b [c] d", "a [b [c]] d")]
    [InlineData("BUB", "[a] b [c d]", "[a] [b] [c d]")]
    [InlineData("BUB", "[a] []", "[a] [] []")]
    [InlineData(".U.", "a ... [b c] d", "a [b c] d")]
    [InlineData(".U.", "a ... [] d", "a [] d")]
    [InlineData(".U.", "a b ... [c d] e f", "a [b c d e] f")]
    [InlineData(".U.", "a ... [[b c]] d", "a [b c] d")]
    [InlineData(".U.", "a ... t d", "a [... t] d")]
    [InlineData("U.", "... t ... [a] b", "[... t a] b")]
    [InlineData(".U.", "... [a b] c", "... [a b] [] c")]
    [InlineData(".U.", "a", null)]
    [InlineData("BUB", "[a]", null)]
    [InlineData("U...", "... [a b c]", null)]
    public void ThePackTakesTheMiddleAndTheEndsKeepTheirArguments(string slots, string written, string? expected)
    {
        var parameters = Slots(slots);
        var absorbing = slots.IndexOf('U');
        Assert.Equal(absorbing, PackBinding.AbsorbingSlot(parameters));

        var bound = PackBinding.Bind(parameters, Arguments(written), absorbing, interner, domain);

        if(expected is null)
        {
            Assert.Null(bound);
            return;
        }

        Assert.NotNull(bound);
        var wanted = Arguments(expected);
        Assert.Equal(wanted.Count, bound.Count);
        Assert.All(wanted.Zip(bound), pair => Assert.Same(pair.First, pair.Second));
    }

    [Theory]
    [InlineData("..", 3, "0 1 -")]
    [InlineData("BB", 2, "0 1")]
    [InlineData("..", 1, "0")]
    [InlineData("U", 2, "- -")]
    [InlineData("U.", 3, "- - 1")]
    [InlineData(".U", 3, "0 - -")]
    [InlineData(".UB.", 5, "0 - - 2 3")]
    [InlineData(".UB.", 3, "0 2 3")]
    [InlineData(".U..", 2, "0 3")]
    public void AWrittenPositionReadsTheFixedSlotItFills(string slots, int written, string expected)
    {
        var parameters = Slots(slots);

        var read = Enumerable.Range(0, written)
            .Select(position => PackBinding.SlotAt(parameters, written, position) is { } slot ? $"{parameters.IndexOf(slot)}" : "-");

        Assert.Equal(expected, string.Join(" ", read));
    }

    [Fact]
    public void AnAdoptedPackKeepsItsValueInTheSlotsDomain()
    {
        var value = new TypePackValue([Named("a")]);
        var written = interner.LiftPack(Named("other"), value);

        var bound = PackBinding.Bind(Slots("U"), [written], 0, interner, domain);

        Assert.NotNull(bound);
        var adopted = Assert.IsType<LiftedType>(Assert.Single(bound));
        Assert.Same(domain, adopted.Type);
        Assert.Same(value, adopted.Value);
    }

    [Fact]
    public void AShortListIsRefusedByTheSelectedTargetBeforeAnyValueIsRead()
    {
        Assert.Null(PackPlacement.Bind(3, 1, [Named("a")], new UnreadValues()));

        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.Equal(target, typeof(PackPlacement).Assembly.GetName().Name);
    }

    private static List<TypeParameter> Slots(string kinds)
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

    private List<IMistType> Arguments(string text)
    {
        var tokens = new Queue<string>(text.Replace("[", " [ ").Replace("]", " ] ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return List(tokens);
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
            "[" => interner.LiftPack(domain, new TypePackValue(List(tokens))),
            "..." => Spread(Item(tokens.Dequeue(), tokens)),
            _ => Named(token),
        };
    }

    private IMistType Spread(IMistType operand)
    {
        return Remember($"{operand.Name}...", () => new SpreadType(operand));
    }

    private IMistType Named(string name)
    {
        return Remember(name, () => new TypeParameter(name, 0, new Scope(null), null));
    }

    private IMistType Remember(string name, Func<IMistType> create)
    {
        if(!named.TryGetValue(name, out var type))
        {
            named[name] = type = create();
        }

        return type;
    }

    private sealed class UnreadValues : IPackValues
    {
        public IMistType? SpreadOperand(IMistType argument)
        {
            throw new InvalidOperationException();
        }

        public IReadOnlyList<IMistType>? Elements(IMistType candidate)
        {
            throw new InvalidOperationException();
        }

        public IMistType Adopt(IMistType pack)
        {
            throw new InvalidOperationException();
        }

        public IMistType Lift(IReadOnlyList<IMistType> elements)
        {
            throw new InvalidOperationException();
        }
    }
}