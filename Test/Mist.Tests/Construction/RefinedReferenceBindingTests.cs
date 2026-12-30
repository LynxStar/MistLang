using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class RefinedReferenceBindingTests
{
    [Theory]
    [InlineData("public ref Positive Make() { return ref held; }", true, false)]
    [InlineData("public void Fill(ref Positive value) { value = 1; }", false, false)]
    [InlineData("public ref T Make() { return ref held; }", true, true)]
    [InlineData("public void Fill(ref T value) { }", false, true)]
    public void AWrittenReferenceSignatureKeepsItsStorageType(string text, bool returns, bool generic)
    {
        var f = new BindingFragments();
        var refined = HandBuiltModel.Refined(f.Built.Type("Int32"), "Positive");
        f.Types.DeclareTopLevelType("Positive", refined);
        var host = new ClassType(generic ? "Base<>" : "Holder", "Probe", f.Types, null, null);
        var parameter = new TypeParameter("T", 0, host.Scope, host);
        if(generic)
        {
            host.TypeParametersList.Add(parameter);
        }

        var expected = generic ? (MistType)parameter : refined;
        var methodDeclaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseMethodDeclaration);
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        var delegates = new DelegateResolver(f.Builder, parameters, resolver);
        var builder = new MethodBuilder(f.Builder, resolver, delegates, new ConstraintResolver(f.Builder, resolver));

        builder.Resolve(methodDeclaration, host);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var method = Assert.Single(host.MethodsList);
        if(returns)
        {
            Assert.True(method.Modifiers.IsRef);
            Assert.Same(expected, method.ReturnType);
        }
        else
        {
            var input = Assert.Single(method.ParametersList);
            Assert.True(input.Modifier.IsRef);
            Assert.Equal(ByRefDirection.Ref, input.Modifier.Direction);
            Assert.Same(expected, input.Type);
        }
    }
}