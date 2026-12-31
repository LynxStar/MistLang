using Mist.Generated;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ScopeResolverSpreadArgumentTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ARefusedSpreadBecomesAnErrorAtItsOwnPositionAndFailsTheResolution(int position)
    {
        var (f, _) = Fixture();
        var pair = Generic(f, "Pair<,>", TypePackKind.None, TypePackKind.None);
        var written = "Pair" + WrittenArguments(position, count: 2);
        var reference = ParsedSyntax.Parse(written, MistParser.WithPositions.ParseTypeReference);
        var resolution = f.Builder.Resolver.ResolveWithFailure(reference, f.Types);

        Assert.True(resolution.IsFailed);
        var constructed = Assert.IsType<ConstructedType>(resolution.Type);
        Assert.Same(pair, constructed.Definition);
        Assert.Same(ErrorType.Instance, constructed.TypeArguments[position]);
        Assert.Same(f.Built.Type("Int32"), constructed.TypeArguments[1 - position]);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0421", diagnostic.Number.Value);
        Assert.Equal(
            "'Ts...' cannot fill a fixed type-argument slot of 'Pair'. A symbolic spread requires a pack slot that accepts every permitted width.",
            diagnostic.Message);
        Assert.Equal(position == 0 ? 6 : 13, diagnostic.Position().Start.Column);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void ASpreadIsJudgedAgainstTheWrittenArgumentCountNotTheSlotCount(int spreadAt, bool admitted)
    {
        var (f, ts) = Fixture();
        var lead = Generic(f, "Lead<,>", TypePackKind.None, TypePackKind.Unbracketed);

        var arguments = f.Builder.Resolver.ResolveTypeArguments(ParsedSyntax.Parse(WrittenArguments(spreadAt, count: 3), MistParser.WithPositions.ParseTypeArgumentList), f.Types, lead);

        Assert.Equal(3, arguments.Count);
        if(admitted)
        {
            var spread = Assert.IsType<SpreadType>(arguments[spreadAt]);
            Assert.Same(ts, spread.Operand);
            Assert.Empty(f.Diagnostics.ToImmutableArray());
        }
        else
        {
            Assert.Same(ErrorType.Instance, arguments[spreadAt]);
            Assert.Equal("MIST0421", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        }
    }

    [Fact]
    public void ADefinitionWithoutTypeParametersLeavesTheResolvedArgumentsUnjudged()
    {
        var (f, ts) = Fixture();

        var arguments = f.Builder.Resolver.ResolveTypeArguments(ParsedSyntax.Parse("<Ts..., Int32>", MistParser.WithPositions.ParseTypeArgumentList), f.Types, ErrorType.Instance);

        Assert.Equal(2, arguments.Count);
        Assert.Same(ts, Assert.IsType<SpreadType>(arguments[0]).Operand);
        Assert.Same(f.Built.Type("Int32"), arguments[1]);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static (BindingFragments F, TypeParameter Ts) Fixture()
    {
        var f = new BindingFragments();
        var ts = new TypeParameter("Ts", 0, f.Types, null) { PackKind = TypePackKind.Unbracketed };
        f.Register(ts);
        return (f, ts);
    }

    private static ClassType Generic(BindingFragments f, string name, params TypePackKind[] kinds)
    {
        var generic = HandBuiltModel.Class(name);
        for(var i = 0; i < kinds.Length; i++)
        {
            generic.TypeParametersList.Add(new TypeParameter($"T{i}", i, generic.Scope, generic)
            {
                PackKind = kinds[i],
                Domain = kinds[i] == TypePackKind.None ? null : f.Built.Type("Type"),
            });
        }

        f.Register(generic);
        return generic;
    }


    private static string WrittenArguments(int spreadAt, int count)
    {
        var arguments = Enumerable.Range(0, count).Select(position => position == spreadAt ? "Ts..." : "Int32");
        return $"<{string.Join(", ", arguments)}>";
    }
}