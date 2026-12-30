using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// A family is registered under its SLOT count, so one declaration serves every arity a use site writes.
/// </summary>
[Trait("Tier", "2")]
public sealed class PackBindingTests
{
    private static TypeResolutionFragments Fixture()
    {
        var f = new TypeResolutionFragments();
        f.Binding.Register(f.Binding.Built.Type("Array<,>"));
        var family = f.Generic("F", "TArgs", "TResult");
        var between = f.Generic("Between", "TFirst", "TMid", "TLast");
        var two = f.Generic("TwoPacks", "A", "B");
        TypeResolutionFragments.Pack(family.TypeParametersList[0], TypePackKind.Unbracketed);
        TypeResolutionFragments.Pack(between.TypeParametersList[1], TypePackKind.Unbracketed);
        TypeResolutionFragments.Pack(two.TypeParametersList[0], TypePackKind.Bracketed);
        TypeResolutionFragments.Pack(two.TypeParametersList[1], TypePackKind.Bracketed);
        return f;
    }

    private static IReadOnlyList<string> Slots(TypeResolutionFragments f, string text)
    {
        var type = Assert.IsType<ConstructedType>(f.Resolve(text));
        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());

        return [.. type.TypeArguments.Select(argument => argument.Name)];
    }

    [Fact]
    public void EmptyPack_IsWellFormed()
    {
        Assert.Equal(["[]", "Int32"], Slots(Fixture(), "F<int>"));
    }

    [Fact]
    public void ArityMatchingTheSlotCount_StillBinds()
    {
        // TArgs is bound to a list holding int, not to a bare int, though the counts match.
        Assert.Equal(["[Int32]", "String"], Slots(Fixture(), "F<int, string>"));
    }

    [Fact]
    public void SurplusArguments_GoToThePack()
    {
        Assert.Equal(["[Int32, String]", "Boolean"], Slots(Fixture(), "F<int, string, bool>"));
    }

    [Fact]
    public void MiddlePack_BindsInwardFromBothEnds()
    {
        Assert.Equal(
            ["Int32", "[String, Boolean]", "Double"],
            Slots(Fixture(), "Between<int, string, bool, double>"));
    }

    [Fact]
    public void PackOrderAndLength_BothCount()
    {
        var f = Fixture();

        Assert.NotEqual(Slots(f, "F<int, string, bool>"), Slots(f, "F<string, int, bool>"));
        Assert.NotEqual(Slots(f, "F<int, bool>"), Slots(f, "F<int, string, bool>"));
    }

    /// <summary>
    /// The two spellings are ONE type, not two that agree. Which is the whole reason a bracketed
    /// argument is adopted rather than wrapped: wrapping would nest a pack inside a pack and make
    /// these differ, while resolving and emitting perfectly well.
    /// </summary>
    [Fact]
    public void BracketedAndFlatConstruction_AreTheSameType()
    {
        var f = Fixture();

        var flat = Assert.IsType<ConstructedType>(f.Resolve("F<int, string, bool>"));
        var bracketed = Assert.IsType<ConstructedType>(f.Resolve("F<[int, string], bool>"));

        Assert.Same(flat, bracketed);
        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void BracketsSupplyAnEmptyPackExplicitly()
    {
        Assert.Equal(["[]", "Boolean"], Slots(Fixture(), "F<[], bool>"));
    }

    /// <summary>
    /// Brackets are what let a list carry more than one pack: with each supplied directly, the
    /// argument count matches the slot count and nothing has to work out where one pack ends.
    /// </summary>
    [Fact]
    public void SeveralBracketedPacks_AreEachSuppliedDirectly()
    {
        Assert.Equal(["[Int32, Int32]", "[String]"], Slots(Fixture(), "TwoPacks<[int, int], [string]>"));
    }

    /// <summary>
    /// A pack makes the count flexible upward only, so the slots around it are a floor. Reported as
    /// the shortfall it is rather than as an unresolved name, which needs lookup to probe past the
    /// arities the arguments could fill -- bounded by the widest variadic family the program
    /// actually declares, since any fixed ceiling is wrong for some program.
    /// </summary>
    [Fact]
    public void TooFewForTheFixedSlots_IsRefusedAsAShortfall()
    {
        var f = Fixture();

        _ = f.Resolve("Between<int>");

        var error = Assert.Single(f.Binding.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0411" && d.Severity == DiagnosticSeverity.Error);
        Assert.Contains("needs at least 2 type arguments", error.Message);
    }

    [Fact]
    public void JustEnoughForTheFixedSlots_BindsAnEmptyPack()
    {
        Assert.Equal(["Int32", "[]", "Boolean"], Slots(Fixture(), "Between<int, bool>"));
    }
}