using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class LambdaBindingRefusalTests
{
    [Theory]
    [InlineData("lambda-whose-parameter-nothing-fixes", "MIST0391", 4)]
    [InlineData("lambda-parameter-stated-against-an-inferred-type", "MIST0392", 4)]
    [InlineData("lambda-body-broken-under-the-inferred-parameter", "MIST0301", 20)]
    [InlineData("overloaded-callback-no-candidate-beats", "MIST0386", 4)]
    public void LambdaParticipatesInRealBindingAndInference(string refusal, string diagnosticId, int column)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Callbacks");
        var intType = f.Built.Type("Int32");
        _ = f.Local("api", owner);
        string arguments;
        if(refusal == "overloaded-callback-no-candidate-beats")
        {
            _ = BindingFragments.Member(owner, "Apply", intType, new FunctionType([intType], intType));
            _ = BindingFragments.Member(owner, "Apply", intType, new FunctionType([f.Built.Type("Int64")], intType));
            arguments = "x => 1";
        }
        else
        {
            var method = BindingFragments.Member(owner, "Apply", intType);
            var t = BindingFragments.Parameter(method, "T");
            var r = refusal == "lambda-whose-parameter-nothing-fixes" ? t : BindingFragments.Parameter(method, "R");
            if(refusal != "lambda-whose-parameter-nothing-fixes")
            {
                method.ParametersList.Add(new Parameter("value", t));
            }

            method.ParametersList.Add(new Parameter("callback", new FunctionType([t], r)));
            arguments = refusal switch
            {
                "lambda-whose-parameter-nothing-fixes" => "x => x",
                "lambda-parameter-stated-against-an-inferred-type" => "1, (String x) => x",
                _ => "1, x => x.Length",
            };
        }

        _ = PostfixBinder.BindPostfix(ParsedSyntax.Postfix($"api.Apply({arguments})"), f.Binding, f.Builder);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(diagnosticId, diagnostic.Number.Value);
        Assert.Equal(column, diagnostic.Position().Start.Column);
    }
}