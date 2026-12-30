using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Semantics;

public sealed class NewtypeConversionBindingTests
{
    private readonly NewtypeConversionFragments f = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Point", "Position", "Point", "Probe.Position")]
    [InlineData("Money", "Cash", "Money", "Probe.Cash")]
    [InlineData("Position", "Coord", "Point", "Probe.Coord")]
    [InlineData("Reading", "Position", "Point", "Probe.Position")]
    [InlineData("Pair<int,string>", "IntPair", "Pair<int,string>", "Probe.IntPair")]
    [InlineData("Held<int>", "Kept<int>", "Held<int>", "Probe.Kept<Int32>")]
    [InlineData("Held<string>", "Kept<string>", "Held<string>", "Probe.Kept<String>")]
    [InlineData("Pair<string,int>", "Swapped<int,string>", "Pair<string,int>", "Probe.Swapped<Int32, String>")]
    [InlineData("Held<string>", "Kept<int>", "Held<int>", "Probe.Kept<Int32>")]
    public void ACopyCastSelectsTheOperatorAndClosesItsSignature(string from, string to, string parameter, string resultName)
    {
        var selected = Assert.Single(CastOperatorSelection.Best(f[from], f[to], f.Interner));

        Assert.True(selected.Operator is { CopiesClone: true, IsImplicit: false });
        Assert.True(ConversionRelation.IsIdentity(f[parameter], selected.Parameter));
        Assert.True(ConversionRelation.IsIdentity(f[to], selected.Result));
        Assert.Equal(resultName, selected.Result.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Position", "Point|Entity", "Probe.Point")]
    [InlineData("Kept<int>", "Held<int>|Entity", "Probe.Held<Int32>")]
    public void ALeaveIntoAUnion_IsRecordedAsTheCopyItCalls(string from, string to, string result)
    {
        var value = new LocalReferenceExpression(Node(), new LocalVariable("source", f[from]));

        var conversion = Assert.IsType<ImplicitConversionExpression>(ImplicitConversions.At(value, f[to], f.Interner));

        Assert.True(conversion.Operator?.CopiesClone);
        Assert.Equal(result, conversion.Type.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Position", "Point?")]
    [InlineData("Kept<int>", "Held<int>?")]
    public void ALeaveCSharpCarriesUnaided_StaysContainment(string from, string to)
    {
        var value = new LocalReferenceExpression(Node(), new LocalVariable("source", f[from]));

        Assert.Same(value, ImplicitConversions.At(value, f[to], f.Interner));
        Assert.True(ConversionRelation.IsWithin(f[from], f[to]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Position", "Point", false)]
    [InlineData("Kept<int>", "Held<int>", false)]
    [InlineData("Point", "Point", true)]
    public void AnExtensionDeclaredForTheSource_ReachesOnlyTheSource(string receiver, string source, bool found)
    {
        var bind = new BindingFragments();
        var block = new ExtensionBlock("self", "", new Scope(null), null) { ResolvedReceiverType = f[source] };
        var method = new Method("Doubled", bind.Built.Type("Int32"), [], DeclarationFragments.Public);
        block.MethodsList.Add(method);
        bind.Built.Model.GetOrAddNamespace("").Extensions[f[source]] = [block];

        var lookup = MemberResolution.Resolve(f[receiver], "Doubled", MemberVisibility.InstanceOnly, Node(), bind.Builder, bind.Scope);

        if(found)
        {
            Assert.Same(method, Assert.Single(Assert.IsType<MethodGroupResult>(lookup.Found).Methods));
            Assert.Empty(bind.Diagnostics.ToImmutableArray());
        }
        else
        {
            _ = Assert.IsType<NotFoundResult>(lookup.Found);
            Assert.True(lookup.Reported);
            Assert.Equal("MIST0301", Assert.Single(bind.Diagnostics.ToImmutableArray()).Number.Value);
        }
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, 2)]
    [InlineData(true, 0)]
    public void ACloneInsideAGenericOverASourceTheNamespaceCannotName_ConvertsNothing(bool generic, int count)
    {
        var vault = Class("Vault");
        vault.Modifiers = DeclarationFragments.Public;
        var encloser = Class(generic ? "Open<>" : "Plain", vault);
        if(generic)
        {
            _ = DeclarationFragments.Parameter(encloser, encloser.Scope, "U");
        }

        var source = new ClassType("Src<>", "Probe", new Scope(null), vault, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Protected, IsReadonly = true },
        };
        _ = DeclarationFragments.Parameter(source, source.Scope, "T");
        var clone = new ClassType("W<>", "Probe", new Scope(null), encloser, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
            CloneSource = source,
        };
        var v = DeclarationFragments.Parameter(clone, clone.Scope, "V");
        clone.CloneSourceType = f.Interner.GetOrCreateConstructedType(source, [v]);

        NewtypeConversions.Synthesize(clone, f.Interner);

        Assert.Equal(count, clone.CastOperatorsList.Count);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void ANewtypeArgument_RanksItsSourceAboveAWiderParameter()
    {
        var sink = Class("Sink");
        var narrow = BindingFragments.Member(sink, "Take", f["int"], f["Point"]);
        var wide = BindingFragments.Member(sink, "Take", f["int"], UnknownType.Instance);
        var argument = new LocalReferenceExpression(Node(), new LocalVariable("position", f["Position"]));

        var selected = OverloadResolution.Select([narrow, wide], [argument], null, null, f.Interner);

        Assert.Same(narrow, selected.Selected);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Position", "Point")]
    [InlineData("Point", "Position")]
    public void AnAsTestCannotUseACopyBetweenTheCloneAndSource(string from, string to)
    {
        Assert.Equal("MIST0403", OperatorBinder.AsFinding(f[from], f[to])?.Number.Value);
    }
}