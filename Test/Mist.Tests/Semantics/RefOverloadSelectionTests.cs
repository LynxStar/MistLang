using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CallFragments;

namespace Mist.Tests.Semantics;

public sealed class RefOverloadSelectionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Ov.Pick(arg)", false)]
    [InlineData("Ov.Pick(ref arg)", true)]
    public void ArgumentSpellingSelectsTheMatchingOverload(string text, bool isRef)
    {
        var f = new CallFragments();
        var owner = f.Class("Ov");
        var byValue = Method(owner, "Pick", f.Int, true, f.Int);
        var byRef = Method(owner, "Pick", f.Int, true, f.Int);
        byRef.ParametersList[0] = Ref("v", f.Int);
        f.Local("arg", f.Int);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix(text));

        Assert.Same(isRef ? byRef : byValue, call.Method);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void SoleByRefCandidate_IsStillSelected()
    {
        var f = new HandBuiltModel();
        var owner = HandBuiltModel.Class("Ov");
        var integer = f.Type("Int32");
        var method = Method(owner, "Only", integer, true, integer);
        method.ParametersList[0] = Ref("v", integer);

        var arg = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("arg", integer));
        var choice = OverloadResolution.Select([method], [arg], null, null, f.Interner,
            argumentIsRef: [true]);

        Assert.Same(method, choice.Selected);
    }
}