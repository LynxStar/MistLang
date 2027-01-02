using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class VariadicUseRegistryTests
{
    private readonly IMistType text = HandBuiltModel.Class("Text");
    private readonly VariadicUseRegistry registry = new();

    [Theory]
    [InlineData("U", "0", "0")]
    [InlineData("U", "3", "3")]
    [InlineData(".U.", "t 2 t", "2")]
    [InlineData(".U", "2 1", "1")]
    [InlineData("BU", "2 1", "2_1")]
    [InlineData("UB", "0 0", "0_0")]
    [InlineData("BU", "2", "2")]
    [InlineData("..", "t t", null)]
    [InlineData(".U", "t", null)]
    [InlineData("U", "", null)]
    [InlineData("U", "t", null)]
    [InlineData("U", "s", null)]
    [InlineData("BU", "2 s", null)]
    [InlineData("BU", "s 2", null)]
    [InlineData("BU", "2 t", null)]
    public void OneCallRecordsAWidthForEveryPackOrNothing(string slots, string arguments, string? expected)
    {
        var method = Declared("Wide", slots);

        registry.Record(method, [.. arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Argument)]);

        Assert.Equal(expected is null ? [] : new[] { expected }, Widths(registry, method));
        Assert.Equal(expected is null ? 0 : 1, registry.All().Count());
    }

    [Fact]
    public void WidthsStayCorrelatedAndInOrdinalOrderWithTheFirstOfTwoEqualOnes()
    {
        var method = Declared("Wide", "BU");
        int[] first = [2, 1];

        Assert.True(registry.Record(method, first));
        Assert.True(registry.Record(method, [10, 1]));
        Assert.True(registry.Record(method, [1, 11]));
        Assert.True(registry.Record(method, [11, 1]));
        Assert.False(registry.Record(method, [2, 1]));

        Assert.Equal(["10_1", "11_1", "1_11", "2_1"], Widths(registry, method));
        Assert.Same(first, registry.WidthsOf(method).Last());
    }

    [Fact]
    public void EveryClosingOfADeclarationSharesItsWidths()
    {
        var other = Declared("Wide", "U");
        var source = Declared("Wide", "U");
        var left = Declared("Wide", "U", source);
        var right = Declared("Wide", "U", source);

        registry.Record(other, [Argument("4")]);
        registry.Record(left, [Argument("2")]);
        registry.Record(right, [Argument("2")]);
        registry.Record(source, [Argument("1")]);

        Assert.Equal([(other, "4"), (source, "1"), (source, "2")], registry.All().Select(use => (use.Method, string.Join("_", use.Widths))));
        Assert.All([source, left, right], method => Assert.Equal(["1", "2"], Widths(registry, method)));
        Assert.Equal(["4"], Widths(registry, other));
    }

    [Fact]
    public void AViewOfARecordedMethodShowsItsLaterWidths()
    {
        var method = Declared("Wide", "U");
        var all = registry.All();
        Assert.Empty(registry.WidthsOf(method));
        _ = registry.Record(method, [2]);
        var widths = registry.WidthsOf(method);

        _ = registry.Record(method, [1]);

        Assert.Equal([1, 2], widths.Select(Assert.Single));
        Assert.Equal(2, widths.Count);
        Assert.Equal(2, all.Count());
    }

    [Fact]
    public void AnAbsorbedTrialAddsOnlyItsNewWidthsAndNeitherSeesTheOthersLaterOnes()
    {
        var shared = Declared("Shared", "U");
        var tried = Declared("Tried", "U");
        var trial = new VariadicUseRegistry();
        int[] kept = [1];
        _ = registry.Record(shared, kept);
        _ = trial.Record(tried, [3]);
        _ = trial.Record(shared, [1]);
        _ = trial.Record(shared, [0]);

        Assert.Empty(registry.WidthsOf(tried));
        registry.Absorb(trial);
        _ = trial.Record(tried, [4]);
        _ = registry.Record(tried, [5]);

        Assert.Equal([shared, shared, tried, tried], registry.All().Select(use => use.Method));
        Assert.Equal(["0", "1"], Widths(registry, shared));
        Assert.Same(kept, registry.WidthsOf(shared).Last());
        Assert.Equal(["3", "5"], Widths(registry, tried));
        Assert.Equal(["3", "4"], Widths(trial, tried));
    }

    private static IEnumerable<string> Widths(VariadicUseRegistry registry, Method method)
    {
        return registry.WidthsOf(method).Select(widths => string.Join("_", widths));
    }

    private Method Declared(string name, string slots, Method? source = null)
    {
        var method = new Method(name, text, [], DeclarationFragments.Public) { Scope = new Scope(null), SourceDeclaration = source };

        foreach(var slot in slots)
        {
            BindingFragments.Parameter(method, "T").PackKind = slot switch
            {
                'U' => TypePackKind.Unbracketed,
                'B' => TypePackKind.Bracketed,
                _ => TypePackKind.None,
            };
        }

        return method;
    }

    private IMistType Argument(string written)
    {
        return written switch
        {
            "t" => text,
            "s" => new LiftedType(text, new TypePackValue([text, new SpreadType(text)])),
            _ => new LiftedType(text, new TypePackValue([.. Enumerable.Repeat(text, int.Parse(written))])),
        };
    }
}