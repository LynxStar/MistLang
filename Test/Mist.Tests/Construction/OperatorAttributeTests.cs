using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class OperatorAttributeTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType host;
    private readonly ClassType mark;

    public OperatorAttributeTests()
    {
        host = new ClassType("Holder", "Probe", f.Types, null, null);
        mark = new ClassType("MarkAttribute", "Probe", new Scope(null), null, null)
        {
            BaseType = new ClassType("Attribute", "System", new Scope(null), null, null),
        };
        f.Types.DeclareTopLevelType(mark.Name, mark);
    }

    [Fact]
    public void AnAttributeWrittenOnAnOperatorIsDeclaredOnThatOperator()
    {
        var declaration = ParsedSyntax.Parse("[Mark] static Int32 operator +(Int32 left, Int32 right) { }",
            MistParser.WithPositions.ParseOperatorDeclaration);

        new OperatorBuilder(f.Builder, f.Builder.Resolver, Delegates()).Resolve(declaration, host);

        AssertMarked(Assert.Single(host.OperatorsList));
    }

    [Fact]
    public void AnAttributeWrittenOnACastOperatorIsDeclaredOnThatOperator()
    {
        var declaration = ParsedSyntax.Parse("[Mark] static explicit operator Int32(Int32 value) { }",
            MistParser.WithPositions.ParseCastOperatorDeclaration);

        new CastOperatorBuilder(f.Builder, f.Builder.Resolver, Delegates()).Resolve(declaration, host);

        AssertMarked(Assert.Single(host.CastOperatorsList));
    }

    private void AssertMarked(Method declared)
    {
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(mark, Assert.Single(declared.DeclaredAttributesList).AttributeType);
        Assert.Empty(host.DeclaredAttributesList);
        Assert.All(declared.ParametersList, parameter => Assert.Empty(parameter.DeclaredAttributesList));
    }

    private DelegateResolver Delegates()
    {
        var resolver = f.Builder.Resolver;
        return new DelegateResolver(f.Builder, new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), resolver);
    }
}