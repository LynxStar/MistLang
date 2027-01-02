using System.Reflection;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class PackPlacementTests
{
    private static readonly IMistType Domain = Named("Domain");

    [Theory]
    [InlineData("", null)]
    [InlineData("..", null)]
    [InlineData("BB", null)]
    [InlineData("U.", 0)]
    [InlineData("B.U", 2)]
    public void OnlyAnUnbracketedPackAbsorbs(string slots, int? expected)
    {
        Assert.Equal(expected, PackPlacement.AbsorbingSlot(PackNotation.Slots(slots), new StatedSlots(slots)));
    }

    [Theory]
    [InlineData("..", 2, "")]
    [InlineData("BB", 2, "")]
    [InlineData("U", 2, "0 1")]
    [InlineData(".U.", 4, "1 2")]
    [InlineData(".U.", 2, "")]
    [InlineData(".U.", 1, "")]
    public void ASpreadStandsOnlyWhereThePackAbsorbs(string slots, int written, string expected)
    {
        var parameters = PackNotation.Slots(slots);
        var stated = new StatedSlots(slots);

        var accepted = Enumerable.Range(0, written)
            .Where(position => PackPlacement.AcceptsSpread(parameters, written, position, stated));

        Assert.Equal(expected, string.Join(" ", accepted));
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
        var parameters = PackNotation.Slots(slots);
        var stated = new StatedSlots(slots);

        var read = Enumerable.Range(0, written)
            .Select(position => PackPlacement.SlotAt(parameters, written, position, stated) is { } slot ? $"{slot}" : "-");

        Assert.Equal(expected, string.Join(" ", read));
    }

    /// <summary>
    /// The middle is written <c>lift</c> where the rule makes a new pack and <c>adopt</c> where it keeps the written one.
    /// </summary>
    [Theory]
    [InlineData(1, 0, "", "lift[]")]
    [InlineData(1, 0, "a b", "lift[a, b]")]
    [InlineData(2, 0, "a", "lift[] a")]
    [InlineData(2, 0, "a b c", "lift[a, b] c")]
    [InlineData(2, 1, "a", "a lift[]")]
    [InlineData(2, 1, "a b c", "a lift[b, c]")]
    [InlineData(3, 1, "a b", "a lift[] b")]
    [InlineData(3, 1, "a b c d", "a lift[b, c] d")]
    [InlineData(3, 1, "a [] b", "a adopt[] b")]
    [InlineData(3, 1, "a [b c] d", "a adopt[b, c] d")]
    [InlineData(3, 1, "a [b] [c] d", "a lift[[b], [c]] d")]
    [InlineData(3, 1, "a b [c] d", "a lift[b, [c]] d")]
    [InlineData(3, 1, "[a] b [c d]", "[a] lift[b] [c, d]")]
    [InlineData(3, 1, "[a] []", "[a] lift[] []")]
    [InlineData(3, 1, "a ... [b c] d", "a lift[b, c] d")]
    [InlineData(3, 1, "a ... [] d", "a lift[] d")]
    [InlineData(3, 1, "a b ... [c d] e f", "a lift[b, c, d, e] f")]
    [InlineData(3, 1, "a ... [[b c]] d", "a adopt[b, c] d")]
    [InlineData(3, 1, "a ... t d", "a lift[t...] d")]
    [InlineData(2, 0, "... t ... [a] b", "lift[t..., a] b")]
    [InlineData(3, 1, "... [a b] c", "[a, b]... lift[] c")]
    public void ThePackTakesTheMiddleAndTheEndsKeepTheirArguments(int slots, int absorbing, string written, string expected)
    {
        var arguments = new PackNotation(Pack).Arguments(written);

        var bound = PackPlacement.Bind(slots, absorbing, arguments, new StatedValues());

        Assert.NotNull(bound);
        Assert.Equal(expected, string.Join(" ", bound.Select(type => type.Name)));
        var after = slots - absorbing - 1;
        Assert.All(arguments.Take(absorbing).Zip(bound), pair => Assert.Same(pair.First, pair.Second));
        Assert.All(arguments.TakeLast(after).Zip(bound.TakeLast(after)), pair => Assert.Same(pair.First, pair.Second));
    }

    [Theory]
    [InlineData(2, 0, "")]
    [InlineData(3, 1, "a")]
    [InlineData(3, 1, "[a]")]
    [InlineData(4, 0, "... [a b c]")]
    public void AShortListIsRefusedBeforeAnyValueIsRead(int slots, int absorbing, string written)
    {
        Assert.Null(PackPlacement.Bind(slots, absorbing, new PackNotation(Pack).Arguments(written), new UnreadValues()));
    }

    [Fact]
    public void TheSelectedTargetHoldsTheRule()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.Equal(target, typeof(PackPlacement).Assembly.GetName().Name);
    }

    private static TypeParameter Named(string name)
    {
        return new TypeParameter(name, 0, new Scope(null), null);
    }

    private static LiftedType Pack(IReadOnlyList<IMistType> elements)
    {
        return new LiftedType(Domain, new TypePackValue(elements));
    }

    private sealed class StatedSlots(string kinds) : IPackSlots
    {
        public bool IsUnbracketedPack(ITypeParameter parameter)
        {
            return kinds[((TypeParameter)parameter).Ordinal] == 'U';
        }
    }

    private sealed class StatedValues : IPackValues
    {
        public IMistType? SpreadOperand(IMistType argument)
        {
            return (argument as SpreadType)?.Operand;
        }

        public IReadOnlyList<IMistType>? Elements(IMistType candidate)
        {
            return candidate is LiftedType { Value: TypePackValue pack } ? pack.Elements : null;
        }

        public IMistType Adopt(IMistType pack)
        {
            return Named($"adopt{pack.Name}");
        }

        public IMistType Lift(IReadOnlyList<IMistType> elements)
        {
            return Named($"lift{Pack(elements).Name}");
        }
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