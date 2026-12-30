using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

public sealed class InferenceThroughBasesTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, "Int32")]
    [InlineData(true, "String")]
    public void AnArgumentConformingToAConstructionOfTheParameterInfersThroughIt(bool generic, string expected)
    {
        var h = new HandBuiltModel();
        var (holder, method) = Setup();
        var fixedType = h.Type(expected);
        var conformer = HandBuiltModel.Class(generic ? "Wrapper<>" : "IntHolder");
        var element = generic ? Parameter(conformer, "T") : (MistType)fixedType;
        conformer.BaseAbstractTypes.Add(new ConstructedType(holder, [element]));
        var argumentType = generic ? new ConstructedType(conformer, [fixedType]) : (MistType)conformer;

        var choice = OverloadResolution.Select([method], [HandBuiltModel.Literal(argumentType)], null, null, h.Interner);

        Assert.Same(method, choice.Selected);
        Assert.Same(fixedType, choice.Substitution.Apply(method.ReturnType, h.Interner));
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