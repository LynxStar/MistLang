using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class EnumArgumentOverloadTests
{
    private readonly BindingFragments fragments = new();
    private readonly ClassType api = HandBuiltModel.Class("Api");
    private readonly EnumType mode;

    public EnumArgumentOverloadTests()
    {
        mode = new EnumType("Mode", "Probe", null, null, null)
        {
            UnderlyingType = fragments.Built.Type("Int32"),
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
        };
        fragments.Register(mode);
        _ = fragments.Local("api", api);
        _ = fragments.Local("mode", mode);
    }

    [Theory]
    [InlineData("Int32", "String")]
    [InlineData("Int32", "Int64")]
    [InlineData("Int32", "UInt32")]
    [InlineData("Int64", "Double")]
    [InlineData("Mode", "Int32")]
    public void AnEnumIsTakenAsItselfAndOtherwiseAsItsUnderlyingValue(string expected, string other)
    {
        _ = Declare("Pick", TypeOf(other));
        var chosen = Declare("Pick", TypeOf(expected));

        var call = Assert.IsType<InvocationExpression>(Bind(ParsedSyntax.Expression("api.Pick(mode)")));

        Assert.Same(chosen, call.Method);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void TwoOverloadsThatEachTakeAnotherArgumentAsTheEnumStayAmbiguous()
    {
        var number = fragments.Built.Type("Int32");
        _ = Declare("Pick", number, mode);
        _ = Declare("Pick", mode, number);

        _ = Bind(ParsedSyntax.Expression("api.Pick(mode, mode)"));

        Assert.Equal("MIST0386", Assert.Single(fragments.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AGenericOverloadStillTakesTheEnumBeforeOneOfItsUnderlyingType()
    {
        _ = Declare("Pick", fragments.Built.Type("Int32"));
        var generic = Declare("Pick");
        generic.ParametersList.Add(new Parameter("value", BindingFragments.Parameter(generic, "T")));

        var call = Assert.IsType<InvocationExpression>(Bind(ParsedSyntax.Expression("api.Pick(mode)")));

        Assert.Same(generic, call.Method);
    }

    [Fact]
    public void ALambdaParameterTypeThatNeedsNoUnderlyingValueKeepsTheOuterCall()
    {
        _ = Declare("Pick", fragments.Built.Type("Int32"));
        _ = Declare("Pick", fragments.Built.Type("String"));
        _ = Declare("Run", Function(mode));
        var chosen = Declare("Run", Function(fragments.Built.Type("String")));

        var call = Assert.IsType<InvocationExpression>(Bind(ParsedSyntax.Expression("api.Run(x => api.Pick(x))")));

        Assert.Same(chosen, call.Method);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnOuterCallNothingElseAnswersLetsItsLambdaTakeTheUnderlyingValue()
    {
        var picked = Declare("Pick", fragments.Built.Type("Int32"));
        _ = Declare("Pick", fragments.Built.Type("String"));
        var chosen = Declare("Run", Function(mode));
        _ = Declare("Run", Function(fragments.Built.Type("Boolean")));

        var call = Assert.IsType<InvocationExpression>(Bind(ParsedSyntax.Expression("api.Run(x => api.Pick(x))")));

        Assert.Same(chosen, call.Method);
        var lambda = Assert.IsType<LambdaExpression>(Assert.Single(call.Arguments));
        Assert.Same(picked, Assert.IsType<InvocationExpression>(lambda.Result).Method);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnArgumentThatFailsBesideAnEnumIsReportedOnce()
    {
        var number = fragments.Built.Type("Int32");
        var text = fragments.Built.Type("String");
        _ = Declare("Pick", number, number);
        _ = Declare("Pick", text, text);

        _ = Bind(ParsedSyntax.Expression("api.Pick(mode, [mode, api])"));

        Assert.Equal("MIST0376", Assert.Single(fragments.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void AnIndexersLambdaThatNeedsNoUnderlyingValueKeepsTheIndexer()
    {
        DeclareNumberAndTextPicks();
        var list = Indexed(Function(mode), Function(fragments.Built.Type("String")));

        var access = Assert.IsType<IndexExpression>(Bind(ParsedSyntax.Expression("list[x => api.Pick(x)]")));

        Assert.Same(list.IndexersList[1], access.Indexer);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnIndexConstructedFromAnEnumTakesTheTypeThatTakesTheEnum(bool positionWantsTheOther)
    {
        var exact = Constructed("Exact", mode);
        var other = Constructed("Other", fragments.Built.Type("Int32"), fragments.Built.Type("String"));
        var list = Indexed(exact, other);

        IndexExpression access;
        using(fragments.Binding.PushTargetType(positionWantsTheOther ? other : null))
        {
            access = Assert.IsType<IndexExpression>(Bind(ParsedSyntax.Expression("list[new(mode)]")));
        }

        Assert.Same(list.IndexersList[0], access.Indexer);
        Assert.Same(exact, access.Index.Type);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnIndexNothingElseAnswersLetsItsLambdaTakeTheUnderlyingValue()
    {
        DeclareNumberAndTextPicks();
        var list = Indexed(Function(mode), Function(fragments.Built.Type("Boolean")));

        var access = Assert.IsType<IndexExpression>(Bind(ParsedSyntax.Expression("list[x => api.Pick(x)]")));

        Assert.Same(list.IndexersList[0], access.Indexer);
        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
    }

    private void DeclareNumberAndTextPicks()
    {
        _ = Declare("Pick", fragments.Built.Type("Int32"));
        _ = Declare("Pick", fragments.Built.Type("String"));
    }

    private ClassType Indexed(params IMistType[] parameters)
    {
        var list = HandBuiltModel.Class("List");
        list.IndexersList.AddRange(parameters.Select(parameter =>
            new Indexer(fragments.Built.Type("String"), [new Parameter("at", parameter)], DeclarationFragments.Public) { DeclaringType = list }));
        _ = fragments.Local("list", list);
        return list;
    }

    private static ClassType Constructed(string name, params IMistType[] parameters)
    {
        var type = HandBuiltModel.Class(name);
        type.ConstructorsList.AddRange(parameters.Select(parameter =>
            new Constructor(name, type, [new Parameter("from", parameter)], DeclarationFragments.Public) { DeclaringType = type }));
        return type;
    }

    private IMistType TypeOf(string name)
    {
        return name == "Mode" ? mode : fragments.Built.Type(name);
    }

    private IMistType Function(IMistType parameter)
    {
        return fragments.Built.Interner.GetOrCreateFunctionType([parameter], fragments.Built.Type("String"));
    }

    private Method Declare(string name, params IMistType[] parameters)
    {
        return BindingFragments.Member(api, name, fragments.Built.Type("String"), parameters);
    }

    private Expression Bind(ExpressionNode expression)
    {
        return ExpressionBinder.BindExpression(expression, fragments.Binding, fragments.Builder);
    }
}