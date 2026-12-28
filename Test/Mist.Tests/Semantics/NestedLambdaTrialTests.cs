using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using SourceSpan = Storm.Runtime.SourceSpan;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NestedLambdaTrialTests
{
    private const int Depth = 10;
    private const string Names = "x text missing";

    private readonly BindingFragments fragments = new();
    private readonly ClassType api = HandBuiltModel.Class("Api");
    private readonly CountingScope counted;

    public NestedLambdaTrialTests()
    {
        _ = fragments.Local("api", api);
        _ = fragments.Local("text", fragments.Built.Type("String"));
        counted = new CountingScope(fragments.Scope);
        fragments.Binding.Scope = new BodyScope(counted);
    }

    [Fact]
    public void TheInnermostLambdaIsNotTriedTwiceAsOftenWithEachLevel()
    {
        _ = Overload("Run", [], "Int32");
        var chosen = Overload("Run", [], "String");

        var call = Assert.IsType<InvocationExpression>(Bind(Nested("text")));

        Assert.Same(chosen, call.Method);
        Assert.Same(fragments.Built.Type("String"), call.Type);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.InRange(counted.Lookups("text"), 1, Depth * Depth);
    }

    [Fact]
    public void ALambdaNoOverloadTakesIsNotTriedTwiceAsOftenWithEachLevel()
    {
        _ = Overload("Run", [], "Int32");
        _ = Overload("Run", [], "String");

        _ = Bind(Nested("missing"));

        Assert.Equal("MIST0390", Assert.Single(fragments.Diagnostics.ToImmutableArray()).Number.Value);
        Assert.InRange(counted.Lookups("missing"), 1, Depth * Depth);
    }

    [Fact]
    public void AnInnerLambdaIsTriedAnewForEachTypeAnOuterParameterItNamesHas()
    {
        _ = Overload("Run", [], "Int32");
        _ = Overload("Run", [], "String");
        _ = Overload("Give", ["Boolean"], "String");
        var chosen = Overload("Give", ["String"], "String");
        var body = BindingFragments.Lambda(Call("Run", Lambda(BindingFragments.Expression(BindingFragments.Identifier("x")))));

        var call = Assert.IsType<InvocationExpression>(Bind(Call("Give", body)));

        Assert.Same(chosen, call.Method);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnAnswerTakenAgainStillSaysThatItWantedAFlagsValue()
    {
        var readings = fragments.Binding.LambdaReadings;
        var outer = Lambda(BindingFragments.Expression(BindingFragments.Identifier("text")));
        var inner = Lambda(BindingFragments.Expression(BindingFragments.Identifier("text")));
        var bindings = 0;
        var wanted = new List<bool>();

        _ = attempt(fragments.Binding, fragments.Builder, outer, (enclosing, trial) =>
        {
            for(var i = 0; i < 2; i++)
            {
                enclosing.Enums.WasWanted = false;
                wanted.Add(enclosing.Flags.Withhold(() => attempt(enclosing, trial, inner, (child, _) =>
                {
                    bindings++;
                    child.Flags.WasWanted = true;
                    child.Enums.WasWanted = true;
                })).Wanted);
                Assert.True(enclosing.Enums.WasWanted);
            }
        });

        Assert.Equal(1, bindings);
        Assert.Equal([true, true], wanted);
        Assert.True(fragments.Binding.Enums.WasWanted);

        LambdaReadings.Reading attempt(BindingContext parent, BuilderContext builder, LambdaExpressionNode lambda, Action<BindingContext, BuilderContext> bind)
        {
            return readings.Try(lambda, [null], isTarget: true, parent, builder, (child, trial) =>
            {
                bind(child, trial);
                return new ErrorExpression(lambda);
            });
        }
    }

    private Method Overload(string name, string[] parameters, string result)
    {
        var function = fragments.Built.Interner.GetOrCreateFunctionType(
            [.. parameters.Select(parameter => (IMistType)fragments.Built.Type(parameter))], fragments.Built.Type(result));

        return BindingFragments.Member(api, name, fragments.Built.Type(result), function);
    }

    private static ExpressionNode Nested(string innermost)
    {
        return Enumerable.Range(0, Depth).Aggregate(
            BindingFragments.Expression(BindingFragments.Identifier(innermost)), (body, _) => Call("Run", Lambda(body)));
    }

    private static ExpressionLambdaLambdaExpressionNode Lambda(ExpressionNode body)
    {
        var lambda = BindingFragments.Lambda(body);
        lambda.Params = new ParenthesizedLambdaParamsLambdaParameterListNode();
        lambda.Span = new SourceSpan(0, Names.Length);
        lambda.Origin = new ParsedOrigin(new SourceText("lambda.mist", Names));
        return lambda;
    }

    private static ExpressionNode Call(string name, LambdaExpressionNode argument)
    {
        return BindingFragments.Expression(BindingFragments.Identifier("api"), new MethodCallSuffixPostfixSuffixNode
        {
            Name = BindingFragments.Token(name),
            Arguments = BindingFragments.Arguments(new LambdaFormExpressionNode { Lambda = argument }),
        });
    }

    private Expression Bind(ExpressionNode expression)
    {
        return ExpressionBinder.BindExpression(expression, fragments.Binding, fragments.Builder);
    }

    private sealed class CountingScope(Scope parent) : Scope(parent)
    {
        private readonly List<string> asked = [];

        public int Lookups(string name)
        {
            return asked.Count(name.Equals);
        }

        protected override LookupResult LookupSelf(LookupRequest request)
        {
            asked.Add(request.Name);
            return base.LookupSelf(request);
        }
    }
}