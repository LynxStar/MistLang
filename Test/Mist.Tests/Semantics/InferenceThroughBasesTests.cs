using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

public sealed class InferenceThroughBasesTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Api.First(new IntHolder())", "int")]
    [InlineData("Api.First(new Wrapper<string>(\"w\"))", "string")]
    public void AnArgumentConformingToAConstructionOfTheParameterInfersThroughIt(string text, string expected)
    {
        var f = new CallFragments();
        var (holder, method) = Setup();
        f.Fragment.Register(method.DeclaringType!);
        var fixedConformer = f.Class("IntHolder");
        fixedConformer.BaseAbstractTypes.Add(new ConstructedType(holder, [f.Int]));
        var genericConformer = f.Class("Wrapper<>");
        var element = Parameter(genericConformer, "T");
        genericConformer.BaseAbstractTypes.Add(new ConstructedType(holder, [element]));
        _ = Constructor(genericConformer, element);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix(text));

        Assert.Same(method, call.Method);
        Assert.Equal(expected, TypeDisplay.Mist(call.Type));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnArgumentReachingNoConstructionStillReportsTheInferenceFailure()
    {
        var h = new HandBuiltModel();
        var (_, method) = Setup();
        var arguments = new[] { HandBuiltModel.Literal(h.Type("Int32"), 3) };
        var choice = OverloadResolution.Select([method], arguments, null, null, h.Interner);
        var diagnostics = new DiagnosticBag();

        OverloadFailure.Report(choice, new[] { method }, arguments, "method 'First'", ParsedSyntax.Postfix("Api.First(3)"), diagnostics);

        Assert.Equal("MIST0391", Assert.Single(diagnostics.Admitted).Number.Value);
    }

    private static (AbstractType Holder, Method Method) Setup()
    {
        var holder = new AbstractType("Holder<>", "Probe", new Scope(null), null, null);
        _ = Parameter(holder, "T");
        var api = HandBuiltModel.Class("Api");
        var first = Generic(api, "First", true, ["T"], p => p[0], p => [new ConstructedType(holder, [p[0]])]);
        return (holder, first);
    }
}