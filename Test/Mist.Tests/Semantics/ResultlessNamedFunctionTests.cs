using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ResultlessNamedFunctionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StandardFuncWithoutArgumentsFailsOnce(bool pure)
    {
        var f = new BindingFragments();
        RegisterStandardFunc(f);
        var node = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>();
        node.Name = BindingFragments.Name("Func");
        node.Pure = pure ? BindingFragments.Token("pure") : null;

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.True(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.Same(ProgramModelDiagnostics.FunctionTypeNeedsAResult, Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }

    [Fact]
    public void AnotherTypeNamedFuncCanBeUsedWithoutArguments()
    {
        var f = new BindingFragments();
        var definition = HandBuiltModel.Class("Func");
        f.Register(definition);
        var node = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>();
        node.Name = BindingFragments.Name("Func");

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.False(resolution.IsFailed);
        Assert.Same(definition, resolution.Type);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData(null, false, true)]
    [InlineData("Func", false, false)]
    [InlineData("Func<>", false, false)]
    [InlineData("Func<,,,>", false, false)]
    [InlineData("Func<,>", true, true)]
    public void EmptyFunctionListUsesTheVisibleTypeFamily(string? shadow, bool qualified, bool standard)
    {
        var f = new BindingFragments();
        RegisterStandardFunc(f);
        if(shadow is not null)
        {
            f.Register(HandBuiltModel.Class(shadow));
        }

        var close = BindingFragments.Token(">");
        var node = new ResultlessFuncSingleTypeRefSingleTypeRefNode
        {
            ResultlessFunctionType = qualified
                ? new EmptyQualifiedFunctionTypeResultlessFunctionTypeNode { Close = close }
                : new EmptyNamedFunctionTypeResultlessFunctionTypeNode { Close = close },
        };

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.True(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, resolution.Type);
        Assert.Same(standard ? ProgramModelDiagnostics.FunctionTypeNeedsAResult : ParserDiagnostics.ParseIncomplete,
            Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }

    [Fact]
    public void EmptyFunctionListInAnArrayRetainsTheArrayShape()
    {
        var f = new BindingFragments();
        RegisterStandardFunc(f);
        f.Register(f.Built.Type("Array<,>"));
        var node = new ResultlessFuncSingleTypeRefSingleTypeRefNode
        {
            ResultlessFunctionType = new EmptyNamedFunctionTypeResultlessFunctionTypeNode { Close = BindingFragments.Token(">") },
            ArrayRank = new SizedArrayRankArrayRankSuffixNode { Size = BindingFragments.Token("1") },
        };

        var resolution = f.Builder.Resolver.ResolveWithFailure(node, f.Scope);

        Assert.True(resolution.IsFailed);
        Assert.Same(ErrorType.Instance, Indexability.ArrayElement(resolution.Type));
        Assert.Same(ProgramModelDiagnostics.FunctionTypeNeedsAResult, Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }

    private static void RegisterStandardFunc(BindingFragments f)
    {
        var definition = f.Built.Type("Func<,>");
        definition.TypeParametersList.Add(new TypeParameter("TArgs", 0, definition.Scope, definition)
        {
            PackKind = TypePackKind.Unbracketed,
            Domain = HandBuiltModel.Class("TypeArray"),
        });
        definition.TypeParametersList.Add(new TypeParameter("TResult", 1, definition.Scope, definition));
        f.Register(definition);
    }
}