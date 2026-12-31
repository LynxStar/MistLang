using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ContextualExpressionContractArgumentTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 1)]
    [InlineData(2, 3)]
    public void AClosedValuePackWithTheWrongWidthKeepsItsCallArityDiagnostic(int width, int count)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var pack = new TypeParameter("TArgs", 0, owner.Scope, owner) { PackKind = TypePackKind.Unbracketed };
        owner.TypeParametersList.Add(pack);
        var integer = f.Built.Type("Int32");
        var method = BindingFragments.Member(owner, "Pick", integer);
        method.ParametersList.Add(new Parameter("args", new TupleType([new SpreadType(pack)])) { IsFlattened = true });
        var lifted = new LiftedType(f.Built.Type("Type"), new TypePackValue(Enumerable.Repeat<IMistType>(integer, width).ToList()));
        var receiver = f.Built.Interner.GetOrCreateConstructedType(owner, [lifted]);
        _ = f.Local("api", receiver);

        _ = Assert.IsType<ErrorExpression>(f.BindPostfix($"api.Pick({string.Join(", ", Enumerable.Repeat("1", count))})", f.Binding));

        Assert.Equal("MIST0385", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("new")]
    [InlineData("default")]
    [InlineData("array")]
    [InlineData("parenthesized")]
    public void KnownArgumentChoosesTheContextAndExactDeclaration(string form)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = f.Built.Type("Int32");
        var first = form == "array" ? f.Builder.Resolver.ConstructArray(thing, null) : thing;
        var second = form == "array" ? f.Builder.Resolver.ConstructArray(other, null) : other;
        var chosen = BindingFragments.Member(owner, "Pick", intType, first, intType);
        _ = BindingFragments.Member(owner, "Pick", intType, second, f.Built.Type("String"));
        _ = f.Local("api", owner);

        var bound = Assert.IsType<InvocationExpression>(f.BindPostfix($"api.Pick({Contextual(form)}, 1)", f.Binding));

        Assert.Same(chosen, bound.Method);
        if(form == "array")
        {
            Assert.Same(thing, Assert.IsType<ArrayLiteralExpression>(bound.Arguments[0]).ElementType);
        }
        else
        {
            Assert.Same(first, bound.Arguments[0].Type);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("new")]
    [InlineData("default")]
    [InlineData("array")]
    public void GenuineContextualTieHasOneCallDiagnostic(string form)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = f.Built.Type("Int32");
        var first = form == "array" ? f.Builder.Resolver.ConstructArray(thing, null) : thing;
        var second = form == "array" ? f.Builder.Resolver.ConstructArray(other, null) : other;
        _ = BindingFragments.Member(owner, "Pick", intType, first, intType);
        _ = BindingFragments.Member(owner, "Pick", intType, second, intType);
        _ = f.Local("api", owner);

        _ = Assert.IsType<ErrorExpression>(f.BindPostfix($"api.Pick({Contextual(form)}, 1)", f.Binding));

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0386", diagnostic.Number.Value);
        Assert.Equal(4, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void RejectedConstructorTrialDoesNotReportOrPoisonChosenNew()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = f.Built.Type("Int32");
        var chosen = BindingFragments.Member(owner, "Pick", intType, thing);
        _ = BindingFragments.Member(owner, "Pick", intType, other);
        var constructor = Constructor(other, intType, intType);
        other.ConstructorsList.Add(constructor);
        _ = f.Local("api", owner);

        var bound = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick(new())", f.Binding));

        Assert.Same(chosen, bound.Method);
        Assert.Same(thing, Assert.IsType<NewExpression>(bound.Arguments[0]).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ConstructorConversionsParticipateInTheTrial()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = f.Built.Type("Int32");
        thing.ConstructorsList.Add(Constructor(thing, intType));
        other.ConstructorsList.Add(Constructor(other, f.Built.Type("String")));
        var chosen = BindingFragments.Member(owner, "Pick", intType, thing);
        _ = BindingFragments.Member(owner, "Pick", intType, other);
        _ = f.Local("api", owner);

        var bound = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick(new(1))", f.Binding));

        Assert.Same(chosen, bound.Method);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void UniqueKnownCandidateReportsItsOwnFailedConstruction()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = f.Built.Type("Int32");
        thing.ConstructorsList.Add(Constructor(thing, intType));
        var chosen = BindingFragments.Member(owner, "Pick", intType, thing, intType);
        _ = BindingFragments.Member(owner, "Pick", intType, other, f.Built.Type("String"));
        _ = f.Local("api", owner);

        var bound = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick(new(), 1)", f.Binding));

        Assert.Same(chosen, bound.Method);
        _ = Assert.IsType<ErrorExpression>(bound.Arguments[0]);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0385", diagnostic.Number.Value);
        Assert.Equal(10, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void CandidateTrialRegistrationsAreDiscardedBeforeSettlement()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = f.Built.Type("Int32");
        thing.ConstructorsList.Add(Constructor(thing, intType));
        other.ConstructorsList.Add(Constructor(other, intType));
        var chosen = BindingFragments.Member(owner, "Pick", intType, thing, intType);
        _ = BindingFragments.Member(owner, "Pick", intType, other, f.Built.Type("String"));
        var nested = BindingFragments.Member(owner, "Value", intType);
        _ = BindingFragments.Parameter(nested, "T");
        _ = f.Local("api", owner);

        var bound = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick(new(api.Value<Int32>()), 1)", f.Binding));

        Assert.Same(chosen, bound.Method);
        Assert.Same(nested, Assert.Single(f.Built.Model.GenericCalls.All()).Method);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void NewAloneDoesNotInferAnUnknownGenericParameter()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var method = BindingFragments.Member(owner, "Pick", f.Built.Type("Int32"));
        var parameter = BindingFragments.Parameter(method, "T");
        method.ParametersList.Add(new Parameter("value", parameter));
        _ = f.Local("api", owner);

        _ = Assert.IsType<ErrorExpression>(f.BindPostfix("api.Pick(new())", f.Binding));

        Assert.Equal("MIST0391", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefFlagsStillDistinguishCandidatesWithContextualArguments(bool byRef)
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var intType = f.Built.Type("Int32");
        var valueMethod = BindingFragments.Member(owner, "Pick", intType, thing, intType);
        var refMethod = BindingFragments.Member(owner, "Pick", intType, thing);
        refMethod.ParametersList.Add(new Parameter("key", intType, new ParameterModifier { IsRef = true }));
        _ = f.Local("api", owner);
        _ = f.Local("key", intType);
        var call = byRef ? "api.Pick(new(), ref key)" : "api.Pick(new(), key)";

        var bound = Assert.IsType<InvocationExpression>(f.BindPostfix(call, f.Binding));

        Assert.Same(byRef ? refMethod : valueMethod, bound.Method);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ExpandedParamsStillTargetAndSelectEachArgument()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var owner = HandBuiltModel.Class("Api");
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = f.Built.Type("Int32");
        var chosen = BindingFragments.Member(owner, "Pick", intType, thing);
        chosen.ParametersList.Add(new Parameter("keys", f.Builder.Resolver.ConstructArray(intType, null)) { IsFlattened = true });
        var rejected = BindingFragments.Member(owner, "Pick", intType, other);
        rejected.ParametersList.Add(new Parameter("keys", f.Builder.Resolver.ConstructArray(f.Built.Type("String"), null)) { IsFlattened = true });
        _ = f.Local("api", owner);

        var bound = Assert.IsType<InvocationExpression>(f.BindPostfix("api.Pick(new(), 1, 1)", f.Binding));

        Assert.Same(chosen, bound.Method);
        Assert.Same(thing, bound.Arguments[0].Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstructorChainAdapterPreservesTheSelectedTarget(bool isBase)
    {
        var f = new BindingFragments();
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var owner = HandBuiltModel.Class("Container");
        var derived = HandBuiltModel.Class("Derived", owner);
        var intType = f.Built.Type("Int32");
        var chosen = Constructor(owner, thing, intType);
        owner.ConstructorsList.Add(chosen);
        owner.ConstructorsList.Add(Constructor(owner, other, f.Built.Type("String")));
        var current = new Constructor("Current", isBase ? derived : owner, [], DeclarationFragments.Public)
        {
            DeclaringType = isBase ? derived : owner,
            Scope = f.Scope,
            Body = HandBuiltModel.Block(),
            ChainNode = ParsedSyntax.Parse(isBase ? ": base(new(), 1)" : ": this(new(), 1)", MistParser.WithPositions.ParseConstructorChain),
        };

        BodyBinder.BindDelegate(current, f.Builder);

        Assert.Same(chosen, current.ChainedConstructor);
        Assert.Same(thing, Assert.IsType<NewExpression>(current.ChainArgumentsList[0]).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private static Constructor Constructor(ClassType owner, params IMistType[] types)
    {
        return new Constructor(owner.Name, owner, types.Select((type, i) => new Parameter($"p{i}", type)).ToList(), DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Scope = owner.Scope,
        };
    }

    private static string Contextual(string form)
    {
        return form switch
        {
            "default" => "default",
            "array" => "[]",
            "parenthesized" => "(new())",
            _ => "new()",
        };
    }
}

[Trait("Tier", "1")]
public sealed class ContextualExpressionContractSelectionTests
{
    [Fact]
    public void KnownArgumentSelectsExactCandidateWithUntypedFirstArgument()
    {
        var built = new HandBuiltModel();
        var thing = HandBuiltModel.Class("Thing");
        var other = HandBuiltModel.Class("Other");
        var intType = built.Type("Int32");
        var chosen = new Method("Pick", intType, [new Parameter("x", thing), new Parameter("k", intType)], new MemberModifiers());
        var rejected = new Method("Pick", intType, [new Parameter("x", other), new Parameter("k", built.Type("String"))], new MemberModifiers());
        var deferred = new UnboundContextualExpression(ParsedSyntax.Expression("new()"));

        var choice = OverloadResolution.Select([chosen, rejected], [deferred, HandBuiltModel.Literal(intType, 1)], null, null, built.Interner,
            contextual: new AcceptsContexts());

        Assert.Same(chosen, choice.Selected);
    }

    private sealed class AcceptsContexts : IContextualExpressionTrials
    {
        public IContextualExpressionTrials AdmittingPriorFailures => this;

        public bool Fits(UnboundContextualExpression expression, IMistType target)
        {
            return true;
        }
    }
}

[Trait("Tier", "1")]
public sealed class ContextualExpressionContractRetainedTrialTests
{
    [Fact]
    public void AnUnsettledContextualArgumentIsAnAnalysisLeaf()
    {
        var expression = new UnboundContextualExpression(ParsedSyntax.Expression("new()"));

        Assert.Empty(Mist.ProgramAnalysis.BodyWalker.ChildrenOf(expression));
    }
}