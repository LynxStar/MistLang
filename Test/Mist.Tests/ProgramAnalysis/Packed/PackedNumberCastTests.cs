using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

public sealed class PackedNumberCastTests
{
    private readonly HandBuiltRefinements refinements = new();

    [Theory]
    [InlineData("Int32", 0L, 100000L, null)]
    [InlineData("Int32", 0L, 65535L, null)]
    [InlineData("Int32", 0L, 65534L, "narrow the result")]
    [InlineData("Int32", 1L, 100000L, "narrow the result")]
    [InlineData("Int16", -32768L, 32767L, null)]
    [InlineData("Int16", 0L, 32767L, "narrow the result")]
    [InlineData("Byte", 0L, 200L, "at least 16")]
    [Trait("Tier", "1")]
    public void ARefinedNumberTakesAWordOnlyWhenItHoldsEveryWord(string number, long low, long high, string? refusal)
    {
        var refined = refinements.Between(Primitive(number), low, high);

        var reason = PackedCasts.Refusal(Word(), new TypeAlias("Named", "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = refined });

        if(refusal is null)
        {
            Assert.Null(reason);
        }
        else
        {
            Assert.Contains(refusal, reason, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefinedOperandKeepsEveryBitOfTheNumberItNarrows()
    {
        var word = Word();
        var refined = refinements.Between(refinements.Int, 0L, 100000L);
        var cast = new CastExpression(HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("number", refined)), word, [], word);

        Assert.EndsWith("PackedFrom(unchecked((ulong)(number)) & 0xFFFFFFFFUL)", BodyEmitter.Render(cast, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ARefinedOperandMakesAnOptionalPackedValue()
    {
        var fragments = new FlagsFragments();
        var word = Word();
        fragments.Fragments.Register(word);
        _ = fragments.Fragments.Local("refined", refinements.Between(fragments.Integer, 0L, 100000L));

        var plain = fragments.Bind(FlagsFragments.Cast("Word", FlagsFragments.Local("number")));
        var refined = fragments.Bind(FlagsFragments.Cast("Word", FlagsFragments.Local("refined")));

        Assert.Same(fragments.Optional(word), plain.Type);
        Assert.Same(plain.Type, refined.Type);
    }

    private static StructType Word()
    {
        var type = HandBuiltModel.Struct("Word");
        var region = new PackedRegion(HandBuiltModel.Node(), true, 2, null);
        type.PackedRegions.Add(region);
        region.Entries.Add(new PackedEntry(new Field("Value", Primitive("UInt16"), default, default), 0, HandBuiltModel.Node()));
        return type;
    }

    private static StructType Primitive(string name)
    {
        return new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    }
}