using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FreshReceiverTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("made", true)]
    [InlineData("returned", true)]
    [InlineData("propagated", true)]
    [InlineData("array", true)]
    [InlineData("viewed as an interface", true)]
    [InlineData("named", false)]
    [InlineData("linear", false)]
    [InlineData("unrestricted", false)]
    public void OnlyAFreshRelevantReceiverIsOwedToItsScope(string made, bool owed)
    {
        var shapes = new ResultModel();
        var fresh = f.New(1, f.Shared);
        Expression receiver = made switch
        {
            "returned" => f.Call(new Method("Share", f.Shared, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink }),
            "propagated" => shapes.Propagate(f.Call(new Method("Try", shapes.Result(f.Shared, shapes.Text), [], new MemberModifiers { IsStatic = true })
            { DeclaringType = f.Sink }), shapes.Result(shapes.Integer, shapes.Text)),
            "array" => new ArrayLiteralExpression(HandBuiltModel.Node(), f.Shared, [fresh], new ConstructedType(f.Model.Type("Array<,>"), [f.Shared])),
            "viewed as an interface" => new ImplicitConversionExpression(HandBuiltModel.Node(), fresh, new AbstractType("ILook", "Probe", null, null, null), []),
            "named" => Ref(f.Local("shared", f.Shared)),
            "linear" => f.New(1),
            "unrestricted" => f.New(1, f.Plain),
            _ => fresh,
        };

        var found = FreshReceivers.In(new FlowGraphs(), Run(Count(receiver)));

        Assert.Equal(!owed ? [] : made == "viewed as an interface" ? [fresh] : [receiver], found);
    }

    [Fact]
    public void ReceiversAreFoundInTheOrderTheyAreMadeAndOnlyInTheirOwnScope()
    {
        var first = f.New(1, f.Shared);
        var second = f.New(2, f.Shared);
        var deferred = f.New(3, f.Shared);
        var nested = f.New(4, f.Shared);
        var sum = new BinaryExpression(HandBuiltModel.Node(), Count(first, Count(second)), BinaryOperatorKind.Add, HandBuiltModel.Literal(f.Int32, 1), f.Int32);

        Assert.Equal([first, second], FreshReceivers.In(new FlowGraphs(), Run(sum)));
        Assert.Empty(FreshReceivers.In(new FlowGraphs(), Run(f.Lambda(HandBuiltModel.Block(Run(Count(deferred)))))));
        Assert.Equal([first], FreshReceivers.In(new FlowGraphs(), new IfStatement(Count(first), HandBuiltModel.Block(Run(Count(nested))), null)));
    }

    [Fact]
    public void AnIndexersReceiverIsOwedBeforeWhatItsIndexMakes()
    {
        var inner = f.New(1, f.Shared);
        var argument = f.New(2, f.Shared);
        var receiver = Call(inner, new Method("Self", f.Shared, [], default) { DeclaringType = f.Shared });
        var outer = f.New(3, f.Shared);
        var last = f.New(4, f.Shared);

        Assert.Equal([inner, receiver, argument], FreshReceivers.In(new FlowGraphs(), Run(At(receiver, Count(argument)))));
        Assert.Equal([outer, inner, last], FreshReceivers.In(new FlowGraphs(), Run(At(outer, At(inner, Count(last))))));
    }

    [Theory]
    [InlineData("scope")]
    [InlineData("while")]
    [InlineData("for")]
    public void AnIndexersReceiverIsReleasedAfterWhatItsIndexMade(string kind)
    {
        var read = At(f.New(1, f.Shared), Count(f.New(2, f.Shared)));
        var condition = new BinaryExpression(HandBuiltModel.Node(), read, BinaryOperatorKind.LessThan, HandBuiltModel.Literal(f.Int32, 3), f.Boolean);
        var body = HandBuiltModel.Block(Run(f.Call(f.Risky)));
        Statement statement = kind switch
        {
            "while" => new WhileStatement(condition, body),
            "for" => new ForStatement(null, condition, null, body),
            _ => Declare(f.Local("x", f.Int32), read),
        };

        var emitted = Emitted(HandBuiltModel.Block(statement));

        var outer = Assert.Single(Regex.Matches(emitted, @"(?<temp>__e\d+) = new Shared\(1\)"));
        var inner = Assert.Single(Regex.Matches(emitted, @"(?<temp>__e\d+) = new Shared\(2\)"));
        Assert.True(outer.Index < inner.Index, emitted);
        string[] released = [inner.Groups["temp"].Value, outer.Groups["temp"].Value];
        var drops = Regex.Matches(emitted, @"(?<temp>__e\d+)\.Drop\(\)").Select(drop => drop.Groups["temp"].Value);
        Assert.Equal(kind == "scope" ? released : [.. released, .. released], drops);
    }

    [Fact]
    public void ThePayloadAPatternReadsIsNoReceiverButAWrittenValueIs()
    {
        var shapes = new ResultModel();
        var type = shapes.Result(f.Shared, shapes.Text);
        var made = f.Call(new Method("Try", type, [], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink });
        var property = ResultTypes.Of(type)!.ValueProperty;
        var matched = new MemberAccessExpression(made.Node, made, property.Name, f.Shared, member: new PropertyResult(property, type, []));

        Assert.Empty(FreshReceivers.At(new FlowGraphs(), matched));
        Assert.Equal(LocalLifetimes.IsRelevant(new FlowGraphs(), type) ? [made] : [], FreshReceivers.At(new FlowGraphs(), shapes.Value(made)));
    }

    [Theory]
    [InlineData("nothing")]
    [InlineData("itself")]
    [InlineData("interface")]
    [InlineData("array")]
    [InlineData("tuple")]
    [InlineData("optional")]
    [InlineData("result")]
    public void AReceiverIsReleasedOnceAtScopeExitWhateverItsCallReturns(string returned)
    {
        var shapes = new ResultModel();
        var contract = new AbstractType("ILook", "Probe", null, null, null);
        IMistType type = returned switch
        {
            "itself" => f.Shared,
            "interface" => contract,
            "array" => new ConstructedType(f.Model.Type("Array<,>"), [contract]),
            "tuple" => new TupleType([f.Int32, contract]),
            "optional" => new UnionType([contract, f.Void]),
            "result" => shapes.Result(contract, shapes.Text),
            _ => f.Int32,
        };
        var view = Call(f.New(1, f.Shared), new Method("View", type, [], default) { DeclaringType = f.Shared });

        var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("view", type), view), Run(f.Call(f.Risky))));

        var held = Assert.Single(Regex.Matches(emitted, @"MistOwnership\.Taken\((?<temp>__e\d+) = new Shared\(1\), ref (?<flag>__e\d+)\)")).Groups;
        var release = Assert.Single(Regex.Matches(emitted, $@"finally\s*\{{\s*if \({held["flag"].Value}\)\s*\{{\s*{held["temp"].Value}\.Drop\(\);"));
        Assert.True(emitted.IndexOf("Sink.Risky()", StringComparison.Ordinal) < release.Index, emitted);
    }

    [Fact]
    public void AReceiverIsMadeBeforeAnArgumentThatPropagatesAndReleasedByTheSameScope()
    {
        var shapes = new ResultModel();
        var outcome = shapes.Result(shapes.Integer, shapes.Text);
        var emitted = Emitted(HandBuiltModel.Block(Run(Count(f.New(1, f.Shared), shapes.Propagate(Ref(f.Local("outcome", outcome)), outcome)))));

        var made = emitted.IndexOf("new Shared(1)", StringComparison.Ordinal);
        Assert.True(made >= 0 && emitted.IndexOf("try", StringComparison.Ordinal) < made, emitted);
        Assert.True(made < emitted.IndexOf("return", StringComparison.Ordinal), emitted);
        Assert.True(emitted.IndexOf("return", StringComparison.Ordinal) < emitted.IndexOf("finally", StringComparison.Ordinal), emitted);
        _ = Assert.Single(Regex.Matches(emitted, @"\.Drop\(\)"));
    }

    [Theory]
    [InlineData("while")]
    [InlineData("for")]
    public void EachConditionEndsItsReceiversBeforeTheBodyAndOnTheWayOut(string kind)
    {
        var condition = new BinaryExpression(HandBuiltModel.Node(), Count(f.New(1, f.Shared)), BinaryOperatorKind.LessThan, HandBuiltModel.Literal(f.Int32, 3), f.Boolean);
        var body = HandBuiltModel.Block(Run(f.Call(f.Risky)));
        var emitted = Emitted(HandBuiltModel.Block(kind == "while" ? new WhileStatement(condition, body) : new ForStatement(null, condition, null, body)));

        var loop = emitted.IndexOf("while (true)", StringComparison.Ordinal);
        var held = Assert.Single(Regex.Matches(emitted, @"var (?<flag>__e\d+) = false;"));
        var flag = held.Groups["flag"].Value;
        Assert.True(loop >= 0 && loop < held.Index, emitted);
        Assert.Matches($@"break;\s*\}}\s*\{{?\s*if \({flag}\)\s*\{{\s*{flag} = false;\s*__e\d+\.Drop\(\);\s*\}}\s*Sink\.Risky\(\);", emitted);
        Assert.Matches($@"finally\s*\{{\s*if \({flag}\)\s*\{{\s*__e\d+\.Drop\(\);", emitted);
    }

    [Fact]
    public void EachIncrementEndsItsReceiversItself()
    {
        var body = HandBuiltModel.Block(Run(f.Call(f.Risky)));
        var emitted = Emitted(HandBuiltModel.Block(new ForStatement(null, f.Condition(), Count(f.New(1, f.Shared)), body)));

        var held = Assert.Single(Regex.Matches(emitted, @"var (?<flag>__e\d+) = false;"));
        var release = Assert.Single(Regex.Matches(emitted, @"\.Drop\(\)"));
        Assert.True(emitted.IndexOf("for (", StringComparison.Ordinal) < held.Index && held.Index < release.Index, emitted);
        Assert.Matches(@"finally\s*\{\s*if \(__e\d+\)\s*\{\s*__e\d+\.Drop\(\);", emitted);
    }

    [Fact]
    public void AReceiverInALoopHeaderInitializerEndsAfterTheWholeLoopAndBeforeWhatFollows()
    {
        var loop = f.For(Declare(f.Local("i", f.Int32), Count(f.New(1, f.Shared))), HandBuiltModel.Block());
        var emitted = Emitted(HandBuiltModel.Block(loop, Run(f.Call(f.Risky))));

        var release = Assert.Single(Regex.Matches(emitted, @"\.Drop\(\)")).Index;
        Assert.True(emitted.IndexOf("for (", StringComparison.Ordinal) < release && release < emitted.IndexOf("Sink.Risky()", StringComparison.Ordinal), emitted);
    }

    [Fact]
    public void AReceiverInAChainArgumentEndsWithTheConstructorAndWhereALaterArgumentThrows()
    {
        var parent = HandBuiltModel.Class("Parent");
        var chained = new Constructor("Parent", parent, [new Parameter("a", f.Int32), new Parameter("b", f.Int32)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = parent,
            Body = HandBuiltModel.Block(),
        };
        var derived = HandBuiltModel.Class("Derived", parent);
        var source = new Constructor("Derived", derived, [], new MemberModifiers())
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = chained,
            ChainParameterTypes = [f.Int32, f.Int32],
            Body = HandBuiltModel.Block(Run(f.Call(f.Take, f.New(2)))),
        };
        source.ChainArgumentsList.AddRange([Count(f.New(1, f.Shared)), f.Call(f.Risky)]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        ConstructorEmitter.Emit(source, derived, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var emitted = writer.ToString();
        var held = Assert.Single(Regex.Matches(emitted, @" : base\(__ChainArgument\d+\(out var (?<temp>__e\d+), out var (?<flag>__e\d+)\), __ChainArgument\d+\(\k<temp>, \k<flag>\)\)")).Groups;
        var release = $@"\s*\{{\s*if \({held["flag"].Value}\)\s*\{{\s*{held["temp"].Value}\.Drop\(\);";
        Assert.Matches($@"try\s*\{{\s*Sink\.Take\(new Token\(2\)\);\s*\}}\s*finally{release}", emitted);
        Assert.Equal(2, Regex.Count(emitted, $"catch{release}"));
    }

    [Fact]
    public void ExitAnalysisSeesTheReleaseOfAFreshReceiverOnce()
    {
        var made = f.New(1, f.Shared);

        var exit = Assert.Single(PurityJudge.ExitDrops(new FlowGraphs(), HandBuiltModel.Block(Run(Count(made))), member: null));

        Assert.Same(f.Shared.MethodsList.Single(method => method.Name == "Drop"), exit.Drop);
        Assert.Same(made.Node, exit.At);
        Assert.Empty(PurityJudge.ExitDrops(new FlowGraphs(), HandBuiltModel.Block(Run(Count(Ref(f.Local("shared", f.Shared))))), member: null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFreshArrayOfLinearElementsReadForItsLengthEndsWithItsFullExpression(bool fresh)
    {
        var type = new ConstructedType(f.Model.Type("Array<,>"), [f.Token]);
        Expression array = fresh ? new ArrayLiteralExpression(HandBuiltModel.Node(), f.Token, [f.New(1), f.New(2)], type) : Ref(f.Local("items", type));
        var property = new Property("Length", f.Int32, default) { Getter = new PropertyAccessor() };
        var length = new MemberAccessExpression(HandBuiltModel.Node(), array, property.Name, f.Int32, member: new PropertyResult(property, type, []));

        Assert.Equal(fresh ? [array] : [], LentValues.HeldReceiver(new FlowGraphs(), length));
        Assert.Empty(FreshReceivers.At(new FlowGraphs(), length));
        if(fresh)
        {
            var emitted = Emitted(HandBuiltModel.Block(Declare(f.Local("n", f.Int32), length), Run(f.Call(f.Risky))));
            Assert.True(emitted.IndexOf("finally", StringComparison.Ordinal) < emitted.IndexOf("Sink.Risky()", StringComparison.Ordinal), emitted);
        }
    }

    private InvocationExpression Count(Expression receiver, params Expression[] arguments)
    {
        var count = new Method("Count", f.Int32, [.. arguments.Select((_, index) => new Parameter($"n{index}", f.Int32))], default) { DeclaringType = f.Shared };
        return Call(receiver, count, arguments);
    }

    private IndexExpression At(Expression receiver, Expression index)
    {
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default) { DeclaringType = f.Shared, Getter = new PropertyAccessor() };
        return new IndexExpression(HandBuiltModel.Node(), receiver, index, f.Int32) { Indexer = indexer };
    }

    private static InvocationExpression Call(Expression receiver, Method method, params Expression[] arguments)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, method.ReturnType, method, [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static string Emitted(Block body)
    {
        using var lifetimes = LifetimeLowering.Enter(LocalLifetimes.Plan(new FlowGraphs(), body));
        return LifetimeFragments.Emitted(body);
    }
}