using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyContextOperatorRefusalTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType counter = HandBuiltModel.Class("Counter");
    private readonly ClassType wrapped = HandBuiltModel.Class("Wrapped");
    private readonly ClassType integer;
    private readonly ClassType boolean;
    private readonly Field count;
    private readonly List<MistType> declared = [];

    public ReadonlyContextOperatorRefusalTests()
    {
        integer = model.Type("Int32");
        boolean = model.Type("Boolean");
        count = new Field("Count", integer, default, default) { DeclaringType = counter };
        counter.FieldsList.Add(count);
    }

    [Theory]
    [InlineData("binary", "operator +")]
    [InlineData("comparison", "Equals")]
    [InlineData("unary", "operator -")]
    [InlineData("cast", "operator Wrapped")]
    [InlineData("implicit conversion", "operator Wrapped")]
    [InlineData("clone", "Clone")]
    [InlineData("indexer read", "this[]")]
    public void AMutableCalleeIsRefusedAtTheExpressionThatCallsIt(string form, string member)
    {
        var refused = Assert.Single(Peek(form, readonlyCallee: false));

        Assert.Equal("MIST0257", refused.Number.Value);
        Assert.Equal(("hand-built.mist", 38), (refused.Location.Path, refused.Position().Start.Column));
        Assert.Equal(
            $"Cannot call '{member}' from readonly method 'Peek': it is not readonly. A non-readonly call requires a local member on an owned receiver.",
            refused.Message);
    }

    [Theory]
    [InlineData("binary")]
    [InlineData("indexer read")]
    public void AReadonlyCalleeIsAdmitted(string form)
    {
        Assert.Empty(Peek(form, readonlyCallee: true));
    }

    [Theory]
    [InlineData("binary")]
    [InlineData("comparison")]
    [InlineData("unary")]
    [InlineData("cast")]
    [InlineData("implicit conversion")]
    [InlineData("clone")]
    [InlineData("indexer read")]
    public void AMutableCalleeOutsideAReadonlyContextIsNotJudged(string form)
    {
        Assert.Empty(Peek(form, readonlyCallee: false, readonlyContext: false));
    }

    private IReadOnlyList<Diagnostic> Peek(string form, bool readonlyCallee, bool readonlyContext = true)
    {
        var called = new MemberModifiers { IsStatic = true, IsReadonly = readonlyCallee };
        Expression expression = form switch
        {
            "binary" => new BinaryExpression(HandBuiltModel.Node(37), Handed(), BinaryOperatorKind.Add, Handed(), counter)
            {
                Operator = new Operator(OperatorKind.Plus, counter, [new Parameter("a", counter), new Parameter("b", counter)], called) { Body = Mutates(), DeclaringType = counter },
            },
            "comparison" => Comparison(),
            "unary" => new UnaryExpression(HandBuiltModel.Node(37), UnaryOperatorKind.Negate, Handed(), counter)
            {
                Operator = new Operator(OperatorKind.Minus, counter, [new Parameter("a", counter)], called) { Body = Mutates(), DeclaringType = counter },
            },
            "cast" => new CastExpression(HandBuiltModel.Node(37), Handed(), wrapped, [Conversion(isImplicit: false, called)], wrapped),
            "implicit conversion" => new ImplicitConversionExpression(HandBuiltModel.Node(37), Handed(), wrapped, [Conversion(isImplicit: true, called)]),
            "clone" => Clone(),
            "indexer read" => new IndexExpression(HandBuiltModel.Node(37), Handed(), HandBuiltModel.Literal(integer, 0L), integer)
            {
                Indexer = new Indexer(integer, [new Parameter("index", integer)], new MemberModifiers { IsReadonly = readonlyCallee })
                {
                    Getter = new PropertyAccessor { Body = Mutates() },
                    DeclaringType = counter,
                },
            },
            _ => throw new ArgumentOutOfRangeException(nameof(form)),
        };
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("result", expression.Type), expression));
        var peek = new Method("Peek", integer, [], new MemberModifiers { IsReadonly = readonlyContext }) { Body = body, DeclaringType = counter };

        return model.Analyze(new ReadonlyAnalyzer(), body, [.. declared], counter, peek);
    }

    private BinaryExpression Comparison()
    {
        var item = new ClassType("Item", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>(40));
        declared.Add(item);
        item.BaseAbstractTypes.Add(new AbstractType("IEquatable<>", "System", new Scope(null), null, null));
        var hits = new Field("Hits", integer, default, default) { DeclaringType = item };
        item.FieldsList.Add(hits);
        var other = new Parameter("other", item);
        item.MethodsList.Add(new Method("Equals", boolean, [other], default)
        {
            DeclaringType = item,
            Body = HandBuiltModel.Block(
                new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), hits), HandBuiltModel.Literal(integer, 1L), integer)),
                new ReturnStatement(HandBuiltModel.Literal(boolean, true), boolean)),
        });
        var shape = new AnonymousType(["A"], [item]);

        return new BinaryExpression(HandBuiltModel.Node(37), Input("a", shape), BinaryOperatorKind.Equal, Input("b", shape), boolean);
    }

    private ConversionFunction Conversion(bool isImplicit, MemberModifiers modifiers)
    {
        var conversion = new CastOperator(wrapped, new Parameter("c", counter), isImplicit, modifiers) { Body = Mutates(), DeclaringType = wrapped };
        wrapped.CastOperatorsList.Add(conversion);
        return new ConversionFunction(conversion, counter, wrapped);
    }

    private CloneExpression Clone()
    {
        counter.MethodsList.Add(new Method("Clone", counter, [], default) { Body = Mutates(), DeclaringType = counter });
        return new CloneExpression(HandBuiltModel.Node(37), Handed());
    }

    private LocalReferenceExpression Handed()
    {
        return Input("c", counter);
    }

    private static LocalReferenceExpression Input(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type) { Parameter = new Parameter(name, type) });
    }

    private Block Mutates()
    {
        return HandBuiltModel.Block(new ExpressionStatement(new AssignmentExpression(
            HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), count), HandBuiltModel.Literal(integer, 1L), integer)));
    }
}