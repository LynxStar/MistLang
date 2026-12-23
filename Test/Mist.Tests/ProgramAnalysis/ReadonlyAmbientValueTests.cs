using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.HandlingFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyAmbientValueTests
{
    private readonly HandlingFragments f = new();
    private readonly LocalVariable given;
    private readonly Method change;
    private readonly Method pass;
    private readonly Method save;
    private readonly Method fetch;
    private readonly Method show;
    private readonly Method keep;
    private readonly Constructor changing;
    private readonly ClassType guard = OwnedSlotFragments.Class("Guard", default);
    private readonly Field from;
    private readonly Field log;
    private readonly Constructor hold;

    public ReadonlyAmbientValueTests()
    {
        given = new LocalVariable("given", f.Box) { IsContextBound = true, IsClauseBound = true };
        change = Taking(f.Define(f.Host, "Change", f.Void, isStatic: true, [], _ => [Do(f.Clearing(Use(given)))]));
        pass = Taking(f.Define(f.Host, "Pass", f.Void, isStatic: true, [], _ => [Do(Calling(change))]));
        save = Taking(f.Define(f.Host, "Save", f.Void, isStatic: true, [], _ => [Set(Static(f.Saved), Use(given))]));
        fetch = Taking(f.Define(f.Host, "Fetch", f.Box, isStatic: true, [], _ => [Give(Use(given))]));
        show = Taking(f.Define(f.Host, "Look", f.Int32, isStatic: true, [], _ => [Give(Field(Use(given), f.Items))]));
        keep = Taking(f.Define(f.Holder, "Take", f.Void, isStatic: false, [], _ => [Set(Static(f.Kept), Use(given))]));
        changing = Taking(f.Building(f.Holder, [], _ => [Do(f.Clearing(Use(given)))]));
        from = OwnedSlotFragments.Hold(guard, "From", f.Box);
        log = OwnedSlotFragments.Hold(guard, "Log", f.Box);
        hold = f.Building(guard, [f.Box], p => [Set(Static(from), p[0]), Set(Static(log), New(f.Box))]);
    }

    [Theory]
    [InlineData("changed by the callee", "MIST0711")]
    [InlineData("changed by a method the callee calls", "MIST0711")]
    [InlineData("changed by a constructor", "MIST0711")]
    [InlineData("stored in a static by the callee", "MIST0711")]
    [InlineData("handed back and changed", "MIST0710")]
    [InlineData("named by a local first", "MIST0711")]
    [InlineData("offered around another block", "MIST0711")]
    [InlineData("changed through a method with no clause", "MIST0711")]
    [InlineData("changed through two methods with no clause", "MIST0711")]
    [InlineData("changed through a method with another clause", "MIST0711")]
    [InlineData("changed through a constructor with no clause", "MIST0711")]
    [InlineData("changed through a chained constructor", "MIST0711")]
    [InlineData("changed through a getter", "MIST0711")]
    [InlineData("changed through a setter", "MIST0711")]
    [InlineData("changed through a method group with no clause", "MIST0711")]
    [InlineData("changed through a local function declared outside", "MIST0711")]
    [InlineData("handed back through a method with no clause and changed", "MIST0710")]
    [InlineData("kept by a chained constructor and changed", "MIST0710")]
    [InlineData("changed by a lambda called in the block", "MIST0711")]
    [InlineData("changed by a lambda handed on", "MIST0711")]
    public void CalleeMayNotMisuseAReadonlyValueAWithBlockOffers(string shape, string expected)
    {
        var refusal = Assert.Single(f.Refusals(f.Box, box => Offered(shape, box)));

        Assert.Equal(expected, refusal.Number.Value);
        Assert.Contains("readonly parameter 'p0'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("changed by the callee")]
    [InlineData("changed by a method the callee calls")]
    [InlineData("changed by a constructor")]
    [InlineData("stored in a static by the callee")]
    [InlineData("handed back and changed")]
    [InlineData("named by a local first")]
    [InlineData("offered around another block")]
    [InlineData("changed through a method with no clause")]
    [InlineData("changed through a local function declared outside")]
    public void OrdinaryValueAWithBlockOffersMayBeMisused(string shape)
    {
        Assert.Empty(f.Refusals(f.Box, box => Offered(shape, box), isReadonly: false));
    }

    [Theory]
    [InlineData("only read by the callee")]
    [InlineData("hidden by a nearer block")]
    [InlineData("local given another value")]
    [InlineData("called after the block")]
    [InlineData("only read through a method with no clause")]
    [InlineData("hidden by a block in the method between")]
    [InlineData("hidden by a block around the local function's call")]
    [InlineData("changed outside the block, beside a local function")]
    [InlineData("hidden by a block around the lambda's call")]
    [InlineData("kept by a chained constructor beside what is changed")]
    public void ReadonlyValueAWithBlockOffersMayBeRead(string shape)
    {
        Assert.Empty(f.Refusals(f.Box, box => Offered(shape, box)));
    }

    [Theory]
    [InlineData("field offered after the store", true)]
    [InlineData("field offered by its own method", true)]
    [InlineData("kept by its own method, then changed", true)]
    [InlineData("kept by its own method, then changed by another", true)]
    [InlineData("field offered before the store", false)]
    [InlineData("changed by another method, then kept", false)]
    [InlineData("other field offered", false)]
    public void ConstructorFollowsWhatItsWithBlocksOffer(string shape, bool refused)
    {
        var other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var clear = f.Define(f.Holder, "ClearKept", f.Void, isStatic: false, [], _ => [Do(f.Clearing(Static(f.Kept)))]);
        var offer = f.Define(f.Holder, "Offer", f.Void, isStatic: false, [], _ => [With(Static(f.Kept), Do(Calling(change)))]);

        _ = f.Building(f.Holder, [f.Box], p => shape switch
        {
            "field offered after the store" => [Set(Static(f.Kept), p[0]), With(Static(f.Kept), Do(Calling(change)))],
            "field offered by its own method" => [Set(Static(f.Kept), p[0]), Do(OnThis(offer))],
            "kept by its own method, then changed" => [With(p[0], Do(OnThis(keep))), Do(f.Clearing(Static(f.Kept)))],
            "kept by its own method, then changed by another" => [With(p[0], Do(OnThis(keep))), Do(OnThis(clear))],
            "field offered before the store" => [Set(Static(f.Kept), New(f.Box)), With(Static(f.Kept), Do(Calling(change))), Set(Static(f.Kept), p[0])],
            "changed by another method, then kept" => [Set(Static(f.Kept), New(f.Box)), Do(OnThis(clear)), With(p[0], Do(OnThis(keep)))],
            "other field offered" => [Set(Static(f.Kept), p[0]), Set(Static(other), New(f.Box)), With(Static(other), Do(Calling(change)))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        }, isReadonly: true);

        Assert.Equal(refused ? 1 : 0, f.Analyze().Count);
    }

    [Theory]
    [InlineData("changes what it was given", true)]
    [InlineData("changes what it was given, through a local", true)]
    [InlineData("stores what it was given", true)]
    [InlineData("changes what is its own", false)]
    [InlineData("only reads", false)]
    [InlineData("changes another value", false)]
    public void DropAtTheEndOfAWithBlockKeepsTheRule(string shape, bool refused)
    {
        _ = f.Define(guard, "Drop", f.Void, isStatic: false, [], _ => shape switch
        {
            "stores what it was given" => [Set(Static(f.Saved), Static(from))],
            "changes what is its own" => [Do(f.Clearing(Static(log)))],
            "only reads" => [Do(Calling(f.Show, Static(from)))],
            _ => [Do(f.Clearing(Static(from)))],
        });
        var held = Named("held", guard);

        var refusals = f.Refusals(f.Box, box => shape switch
        {
            "changes what it was given, through a local" => [Let(held, New(hold, box)), With(Use(held))],
            "changes another value" => [With(New(hold, New(f.Box)))],
            _ => [With(New(hold, box))],
        }, also: guard);

        Assert.Equal(refused ? ["MIST0710"] : [], refusals.Select(refusal => refusal.Number.Value));
    }

    [Theory]
    [InlineData("readonly parameter", true)]
    [InlineData("readonly local", true)]
    [InlineData("another name of a readonly local", true)]
    [InlineData("ordinary local", false)]
    public void DropAtTheEndOfAWithBlockMayNotWriteAReadonlyValueItself(string shape, bool refused)
    {
        _ = f.Define(guard, "Drop", f.Void, isStatic: false, [], _ => [Set(Static(log), New(f.Box))]);
        var held = Named("held", guard, isReadonly: shape != "ordinary local");
        var alias = Named("alias", guard);

        var refusals = shape is "readonly parameter"
            ? f.Refusals(guard, given => [With(given)], also: guard)
            : f.Refusals(f.Int32, _ => shape is "another name of a readonly local"
                ? [Let(held, New(hold, New(f.Box))), Let(alias, Use(held)), With(Use(alias))]
                : [Let(held, New(hold, New(f.Box))), With(Use(held))], also: guard);

        Assert.Equal(refused ? ["MIST0710"] : [], refusals.Select(refusal => refusal.Number.Value));
    }

    [Theory]
    [InlineData("changes what it was given", false, true)]
    [InlineData("changes what it was given", true, true)]
    [InlineData("changes what is its own", false, false)]
    public void InheritedDropAtTheEndOfAWithBlockKeepsTheRule(string shape, bool isParameter, bool refused)
    {
        _ = f.Define(guard, "Drop", f.Void, isStatic: false, [], _ => [Do(f.Clearing(Static(shape == "changes what is its own" ? log : from)))]);
        var derived = OwnedSlotFragments.Class("Derived", default);
        derived.BaseType = guard;
        var build = Chained(derived, hold, takes: true);

        var refusals = isParameter ? f.Refusals(derived, held => [With(held)], also: [guard, derived]) : f.Refusals(f.Box, box => [With(New(build, box))], also: [guard, derived]);

        Assert.Equal(refused ? ["MIST0710"] : [], refusals.Select(refusal => refusal.Number.Value));
    }

    private Statement[] Offered(string shape, Expression box)
    {
        var second = Named("second", f.Box);
        var between = f.Define(f.Host, "Between", f.Void, isStatic: true, [], _ => [Do(Calling(change))]);
        var function = new Method("Inner", f.Void, [], default) { Body = Block(Do(Calling(change))) };
        var quiet = new Method("Quiet", f.Void, [], default) { Body = Block() };
        var size = new Property("Size", f.Int32, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Host,
            Getter = new PropertyAccessor { Body = Block(Do(Calling(change)), Give(f.Number(1))) },
            Setter = new PropertyAccessor { Body = Block(Do(Calling(change))) },
        };
        var built = Named("built", f.Shelf);
        var runs = new FunctionType([], f.Void);
        var go = Named("go", runs);
        var lambda = Let(go, new LambdaExpression(Node(), [], null, Block(Do(Calling(change))), isStatic: false, runs));
        var called = Do(new InvocationExpression(Node(), Use(go), [], f.Void, null, []));
        var take = f.Define(f.Host, "Take", f.Void, isStatic: true, [runs], _ => []);
        var keptByBase = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        var keeping = Taking(f.Building(f.Holder, [], _ => [Set(Static(f.Kept), Use(given)), Set(Static(keptByBase), New(f.Box))]));

        return shape switch
        {
            "changed through a method with no clause" => [With(box, Do(Calling(between)))],
            "changed through two methods with no clause" => [With(box, Do(Calling(f.Define(f.Host, "Outer", f.Void, isStatic: true, [], _ => [Do(Calling(between))]))))],
            "changed through a method with another clause" => [With(f.Number(1), With(box, Do(Calling(Numbered(between)))))],
            "changed through a constructor with no clause" => [With(box, Do(New(f.Building(f.Shelf, [], _ => [Do(Calling(change))]))))],
            "changed through a chained constructor" => [With(box, Do(New(Chained(f.Shelf, changing))))],
            "changed through a getter" => [With(box, Do(new PropertyReferenceExpression(Node(), size)))],
            "changed through a setter" => [With(box, Set(new PropertyReferenceExpression(Node(), size), f.Number(1)))],
            "changed through a method group with no clause" => [With(box, Do(new FunctionReferenceExpression(Node(), null, between, new FunctionType([], f.Void))))],
            "changed through a local function declared outside" => [new LocalFunctionStatement(function, []), With(box, Do(Calling(function)))],
            "handed back through a method with no clause and changed" => [With(box, Do(f.Clearing(Calling(f.Define(f.Host, "Hand", f.Box, isStatic: true, [], _ => [Give(Calling(fetch))])))))],
            "kept by a chained constructor and changed" => [With(box, Let(built, New(Chained(f.Shelf, keeping))), Do(f.Clearing(Field(Use(built), f.Kept))))],
            "changed by a lambda called in the block" => [lambda, With(box, called)],
            "changed by a lambda handed on" => [With(box, lambda, Do(Calling(take, Use(go))), With(New(f.Box), called))],
            "hidden by a block around the lambda's call" => [With(box, lambda, With(New(f.Box), called))],
            "only read through a method with no clause" => [With(box, Do(Calling(f.Define(f.Host, "Reads", f.Void, isStatic: true, [], _ => [Do(Calling(show))]))))],
            "hidden by a block in the method between" => [With(box, Do(Calling(f.Define(f.Host, "Hides", f.Void, isStatic: true, [], _ => [With(New(f.Box), Do(Calling(change)))]))))],
            "hidden by a block around the local function's call" => [With(box, new LocalFunctionStatement(function, []), With(New(f.Box), Do(Calling(function))))],
            "changed outside the block, beside a local function" => [With(New(f.Box), Do(Calling(change))), Do(Calling(between)), new LocalFunctionStatement(quiet, []), With(box, Do(Calling(quiet)))],
            "kept by a chained constructor beside what is changed" => [With(box, Do(New(Chained(f.Shelf, keeping, takes: false, Do(f.Clearing(Static(keptByBase)))))))],
            "changed by the callee" => [With(box, Do(Calling(change)))],
            "changed by a method the callee calls" => [With(box, Do(Calling(pass)))],
            "changed by a constructor" => [With(box, Do(New(changing)))],
            "stored in a static by the callee" => [With(box, Do(Calling(save)))],
            "handed back and changed" => [With(box, Do(f.Clearing(Calling(fetch))))],
            "named by a local first" => [Let(second, box), With(Use(second), Do(Calling(change)))],
            "offered around another block" => [With(box, With(f.Number(1), Do(Calling(change))))],
            "only read by the callee" => [With(box, Do(Calling(show)))],
            "hidden by a nearer block" => [With(box, With(New(f.Box), Do(Calling(change))))],
            "local given another value" => [Let(second, box), Set(Use(second), New(f.Box)), With(Use(second), Do(Calling(change)))],
            "called after the block" => [With(New(f.Box), With(box, Do(Calling(show))), Do(Calling(change)))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private Constructor Chained(ClassType type, Constructor chained, bool takes = false, params Statement[] body)
    {
        IReadOnlyList<Expression> passed = [];
        var constructor = f.Building(type, takes ? [f.Box] : [], p =>
        {
            passed = p;
            return body;
        });
        type.BaseType = chained.DeclaringType as ClassType;
        constructor.ChainedConstructor = chained;
        constructor.ChainArgumentsList.AddRange(passed);

        return constructor;
    }

    private Method Numbered(Method method)
    {
        method.ContextBindingsList.Add(new ContextBinding(f.Int32, "number"));

        return method;
    }

    private T Taking<T>(T method)
        where T : Method
    {
        method.ContextBindingsList.Add(new ContextBinding(given.Type, given.Name));

        return method;
    }

    private static Expression OnThis(Method method)
    {
        return On(new ThisExpression(Node(), method.DeclaringType!), method);
    }

    private static Statement With(Expression value, params Statement[] body)
    {
        return new WithBlockStatement(value, Block(body));
    }
}