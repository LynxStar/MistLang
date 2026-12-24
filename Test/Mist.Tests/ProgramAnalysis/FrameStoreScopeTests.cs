using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FrameFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class FrameStoreScopeTests
{
    private static readonly ParameterModifier In = new(true, true, OwnershipKind.Unrestricted, ByRefDirection.In);

    private readonly FrameFragments f = new();

    [Theory]
    [InlineData("if condition", false)]
    [InlineData("else-if condition", false)]
    [InlineData("foreach collection", false)]
    [InlineData("foreach collection beside an arm that binds", false)]
    [InlineData("if condition that binds", true)]
    [InlineData("foreach collection that binds", true)]
    [InlineData("while condition", true)]
    [InlineData("for iterator", true)]
    [InlineData("switch arm", true)]
    public void AViewOfATemporaryIsStoredOnlyWhereTheTemporaryLastsAsLongAsTheTarget(string site, bool refused)
    {
        var (c, s) = (Local("c", f.Point), Local("s", f.Span));
        var store = Assign(Ref(s), ViewIn(Make()));
        var condition = Test(store);
        var empty = HandBuiltModel.Block();
        var binding = new IsPatternExpression(HandBuiltModel.Node(), Make(), Bind(Local("e", f.Point)), f.Model.Type("Boolean"));
        Statement statement = site switch
        {
            "if condition" => new IfStatement(condition, empty, null),
            "else-if condition" => new IfStatement(Ref(Parameter("b", f.Model.Type("Boolean"))), empty, new IfStatement(condition, empty, null)),
            "foreach collection" => Loop(store),
            "foreach collection beside an arm that binds" => Loop(Arm(store, Local("q", f.Span), Ref(s))),
            "if condition that binds" => new IfStatement(Both(binding, condition), empty, null, conditionBinds: true),
            "foreach collection that binds" => Loop(Arm(binding, null, store)),
            "while condition" => new WhileStatement(condition, empty),
            "for iterator" => new ForStatement(null, null, store, empty),
            _ => Run(Arm(Make(), null, store)),
        };

        AssertStored(HandBuiltModel.Block(Declare(c, HandBuiltModel.Literal(f.Point)), Declare(s, ViewIn(Ref(c))), statement), refused);
    }

    [Theory]
    [InlineData("constructor lent this", false)]
    [InlineData("operator lent this", false)]
    [InlineData("operator lent a temporary", false)]
    [InlineData("indexer lent a temporary", false)]
    [InlineData("view of an arm's binding", false)]
    [InlineData("operator lent an outer local", true)]
    public void ALocalTakesTheScopeOfWhatItsInitializerIsLent(string lent, bool refused)
    {
        var owner = HandBuiltModel.Struct("Owner");
        var own = Member(new ThisExpression(HandBuiltModel.Node(), owner), new Field("C", f.Point, OwnershipKind.Unrestricted, default) { DeclaringType = owner });
        var (c, x, e, h) = (Local("c", f.Point), Local("x", f.Point), Local("e", f.Point), Local("h", f.Holder));
        var ofThis = lent.EndsWith("this", StringComparison.Ordinal);
        Expression initializer = lent switch
        {
            "constructor lent this" => Built(own),
            "operator lent this" => Plus(Built(own), own),
            "operator lent a temporary" => Plus(Built(Ref(c)), Make()),
            "indexer lent a temporary" => Indexed(Built(Ref(c)), Make()),
            "view of an arm's binding" => Arm(Make(), e, Built(Ref(e))),
            _ => Plus(Built(Ref(c)), Ref(c)),
        };
        Statement[] stored = [Declare(x, HandBuiltModel.Literal(f.Point)), Declare(h, initializer), Run(Assign(Ref(h), Built(Ref(x))))];

        AssertStored(HandBuiltModel.Block([Declare(c, HandBuiltModel.Literal(f.Point)), .. ofThis ? stored : [HandBuiltModel.Block(stored)]]), refused);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ATemporaryLentToAnOperatorEndsWithTheBlockThatEvaluatesIt(bool nested)
    {
        var (c, h) = (Local("c", f.Point), Local("h", f.Holder));
        Statement store = Run(Assign(Ref(h), Plus(Ref(h), Make())));

        AssertStored(HandBuiltModel.Block(Declare(c, HandBuiltModel.Literal(f.Point)), Declare(h, Built(Ref(c))), nested ? HandBuiltModel.Block(store) : store), nested);
    }

    [Theory]
    [InlineData("class", false)]
    [InlineData("abstract", true)]
    [InlineData("type", true)]
    [InlineData("literal", true)]
    public void OnlyASlotReadThroughAClassLentToAnIndexerLastsPastTheBlock(string lent, bool refused)
    {
        var (c, h) = (Local("c", f.Point), Local("h", f.Holder));
        var owner = HandBuiltModel.Class("Owner");
        MemberType declaring = lent == "abstract" ? new AbstractType("IOwner", "Probe", new Scope(null), null, null) : owner;
        var slot = new TypeResult(new TypeParameter("N", 0, new Scope(null), declaring) { IsDependent = true, Domain = (MistType)f.Integer });
        Expression index = lent switch
        {
            "literal" => HandBuiltModel.Literal(f.Integer, 5L),
            "type" => new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), owner), "N", f.Integer, member: slot),
            _ => new MemberAccessExpression(HandBuiltModel.Node(), Ref(Local("k", declaring)), "N", f.Integer, member: slot),
        };
        var view = new IndexExpression(HandBuiltModel.Node(), Ref(h), index, f.Holder)
        {
            Indexer = new Indexer(f.Holder, [new Parameter("i", f.Integer, In)], default) { DeclaringType = f.Holder },
            ParameterType = f.Integer,
        };

        AssertStored(HandBuiltModel.Block(Declare(c, HandBuiltModel.Literal(f.Point)), Declare(h, Built(Ref(c))), HandBuiltModel.Block(Run(Assign(Ref(h), view)))), refused);
    }

    private void AssertStored(Block body, bool refused)
    {
        var findings = f.Model.Analyze(new EscapeAnalyzer(), body);

        Assert.Equal(refused ? ["MIST0266"] : [], findings.Select(finding => finding.Number.Value));
    }

    private InvocationExpression Make()
    {
        return Call(new Method("Make", f.Point, [], new MemberModifiers { IsStatic = true }), null, 0);
    }

    private InvocationExpression ViewIn(Expression receiver)
    {
        return Call(new Method("ViewIn", f.Span, [], new MemberModifiers { IsClrProjected = true }) { ClrReceiver = In }, receiver, 0);
    }

    private NewExpression Built(Expression place)
    {
        var parameter = new Parameter("p", f.Point, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        return new NewExpression(HandBuiltModel.Node(), f.Holder, [place], new Constructor("Holder", f.Holder, [parameter], default) { DeclaringType = f.Holder }, [], [f.Point]);
    }

    private BinaryExpression Plus(Expression holder, Expression lent)
    {
        var op = new Operator(OperatorKind.Plus, f.Holder, [new Parameter("a", f.Holder), new Parameter("b", f.Point, In)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = f.Holder,
        };
        return new BinaryExpression(HandBuiltModel.Node(), holder, BinaryOperatorKind.Add, lent, f.Holder) { Operator = op };
    }

    private IndexExpression Indexed(Expression holder, Expression lent)
    {
        return new IndexExpression(HandBuiltModel.Node(), holder, lent, f.Holder)
        {
            Indexer = new Indexer(f.Holder, [new Parameter("i", f.Point, In)], default) { DeclaringType = f.Holder },
        };
    }

    private static Pattern Bind(LocalVariable binding)
    {
        return new TypeTestPattern(HandBuiltModel.Node(), binding.Type, binding);
    }

    private static SwitchExpression Arm(Expression scrutinee, LocalVariable? binding, Expression result)
    {
        var pattern = binding is null ? new CatchAllPattern(HandBuiltModel.Node(), scrutinee.Type, null) : Bind(binding);
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, [new SwitchArm(HandBuiltModel.Node(), pattern, null, result)], result.Type);
    }

    private ForEachStatement Loop(Expression collection)
    {
        return new ForEachStatement(Local("n", f.Integer), collection, HandBuiltModel.Block());
    }

    private Expression Test(Expression value)
    {
        return new IsPatternExpression(HandBuiltModel.Node(), value, new CatchAllPattern(HandBuiltModel.Node(), value.Type, null), f.Model.Type("Boolean"));
    }

    private Expression Both(Expression left, Expression right)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.LogicalAnd, right, f.Model.Type("Boolean"));
    }
}