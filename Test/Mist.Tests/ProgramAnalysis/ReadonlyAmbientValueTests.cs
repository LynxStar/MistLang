using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
    [InlineData("changed by a lambda handed to a method that runs it", "MIST0711")]
    [InlineData("changed by a method group taken outside the block", "MIST0711")]
    [InlineData("changed by a lambda called by its second name", "MIST0711")]
    [InlineData("changed by a function a local function runs", "MIST0711")]
    [InlineData("changed by a function one method hands to another", "MIST0711")]
    [InlineData("changed by a function a lambda is given", "MIST0711")]
    [InlineData("changed by a function a local function runs when it calls itself in the block", "MIST0711")]
    [InlineData("changed by a function a local function gives the name", "MIST0711")]
    [InlineData("changed by a function a named lambda gives the name", "MIST0711")]
    [InlineData("changed by a function a local function is given and gives the name", "MIST0711")]
    [InlineData("changed by a function that one kept through a local function runs", "MIST0711")]
    [InlineData("changed by a function a lambda offers what it takes from context", "MIST0711")]
    [InlineData("changed by a drop", "MIST0711")]
    [InlineData("changed by an inherited drop", "MIST0711")]
    [InlineData("changed by a drop in a method with no clause", "MIST0711")]
    [InlineData("changed by the drop of a local", "MIST0711")]
    public void CalleeMayNotMisuseAReadonlyValueAWithBlockOffers(string shape, string expected)
    {
        var refusal = Assert.Single(f.Refusals(f.Box, box => Offered(shape, box), also: guard));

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
    [InlineData("method group called in a nearer block")]
    [InlineData("method group that never runs")]
    [InlineData("function handed to a method that runs it in its own block")]
    [InlineData("function handed to a method that never runs it")]
    [InlineData("function kept in a field")]
    [InlineData("function given to the name after the block")]
    [InlineData("function given to the name between two runs of a lambda")]
    [InlineData("function a local function runs when it calls itself in a nearer block")]
    [InlineData("function a local function gives the name, run in a nearer block")]
    [InlineData("function a local function gives the name after the block")]
    [InlineData("name a local function gives another function")]
    [InlineData("name a function handed to a method gives another function")]
    [InlineData("name a local function handed to a method gives another function")]
    [InlineData("function given to the name of an earlier round")]
    [InlineData("name of an earlier round a kept function runs")]
    [InlineData("name of an earlier call a kept function runs")]
    [InlineData("name of an earlier round one kept through a local function runs")]
    [InlineData("name of an earlier call one kept through a local function runs")]
    [InlineData("name given another function before the block offers the value")]
    [InlineData("name given another function before a local function offers what it is given")]
    [InlineData("function a lambda offers what it takes from context, before one kept offers the value to another")]
    [InlineData("name a local function gave many functions")]
    [InlineData("function an async function gives the name")]
    [InlineData("function a call that is not awaited gives the name")]
    [InlineData("only read by a drop")]
    [InlineData("changed by a drop outside the block")]
    public void ReadonlyValueAWithBlockOffersMayBeRead(string shape)
    {
        Assert.Empty(f.Refusals(f.Box, box => Offered(shape, box), also: guard));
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
        var again = Named("again", runs);
        var lambda = Let(go, Lambda(Do(Calling(change))));
        var called = Run(Use(go));
        var take = f.Define(f.Host, "Take", f.Void, isStatic: true, [runs], _ => []);
        var run = f.Define(f.Host, "Run", f.Void, isStatic: true, [runs], p => [Run(p[0])]);
        var under = f.Define(f.Host, "Under", f.Void, isStatic: true, [runs], p => [With(New(f.Box), Run(p[0]))]);
        var field = new Field("Go", runs, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { DeclaringType = f.Host };
        var runner = new Method("Runner", f.Void, [], default) { Body = Block(called) };
        var repeat = new Method("Repeat", f.Void, [], default) { Body = Block() };
        var repeated = With(box, shape.EndsWith("nearer block", StringComparison.Ordinal) ? With(New(f.Box), Do(Calling(repeat))) : Do(Calling(repeat)));
        repeat.Body.Statements = Block(new IfStatement(f.Number(1), Block(repeated), Block(called))).Statements;
        var takes = new LocalVariable("takes", runs);
        var naming = new Method("Naming", f.Void, [], default) { Body = Block(Set(Use(go), Group(change))) };
        var namingLater = new Method("NamingLater", f.Void, [], new MemberModifiers { IsAsync = true }) { Body = Block(Set(Use(go), Group(change))) };
        var clearing = new Method("Clearing", f.Void, [], default) { Body = Block(Set(Use(go), Group(show))) };
        var taken = new Parameter("taken", runs, default);
        var earlier = new Parameter("earlier", runs, default);
        var each = new Method("Each", f.Void, [earlier], default) { Body = Block() };
        var earlierRound = new[] { Let(go, Group(show)), new LocalFunctionStatement(naming, []), Do(Calling(naming)), With(box, Run(Use(new LocalVariable("earlier", runs) { Parameter = earlier }))), Set(Use(go), Group(show)) };
        each.Body.Statements = [.. earlierRound, new IfStatement(f.Number(1), Block(Do(Calling(each, Lambda(called)))), null)];
        var namingTaken = new Method("NamingTaken", f.Void, [taken], default) { Body = Block(Set(Use(go), Use(new LocalVariable("taken", runs) { Parameter = taken }))) };
        var keeps = new Method("Keeps", f.Void, [taken], default) { Body = Block(Set(Use(again), Use(new LocalVariable("taken", runs) { Parameter = taken }))) };
        var keepsRound = new[] { Let(go, Group(change)), With(box, Run(Use(again))), Set(Use(go), Group(show)), Do(Calling(keeps, Lambda(called))) };
        var eachKept = new Method("EachKept", f.Void, [], default) { Body = Block() };
        eachKept.Body.Statements = [.. keepsRound, new IfStatement(f.Number(1), Block(Do(Calling(eachKept))), null)];
        var offersContext = new LambdaExpression(Node(), [takes], null, Block(With(Calling(fetch), Run(Use(takes)))), isStatic: false, runs);
        var offered = new Parameter("offered", f.Box, default);
        var offers = new Method("Offers", f.Void, [], default) { Body = Block(With(Use(second), called)) };
        var offersGiven = new Method("OffersGiven", f.Void, [offered], default) { Body = Block(With(Use(new LocalVariable("offered", f.Box) { Parameter = offered }), called)) };
        var dropping = f.Define(guard, "Drop", f.Void, isStatic: false, [], _ => [Do(Calling(shape == "only read by a drop" ? show : change))]);
        var derived = OwnedSlotFragments.Class("Derived", default);
        derived.BaseType = guard;
        guard.Modifiers = guard.Modifiers with { Discipline = shape == "changed by the drop of a local" ? SubstructuralDiscipline.Linear : guard.Modifiers.Discipline };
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
            "changed through a method group with no clause" => [With(box, Let(go, Group(between)), called)],
            "changed through a local function declared outside" => [new LocalFunctionStatement(function, []), With(box, Do(Calling(function)))],
            "handed back through a method with no clause and changed" => [With(box, Do(f.Clearing(Calling(f.Define(f.Host, "Hand", f.Box, isStatic: true, [], _ => [Give(Calling(fetch))])))))],
            "kept by a chained constructor and changed" => [With(box, Let(built, New(Chained(f.Shelf, keeping))), Do(f.Clearing(Field(Use(built), f.Kept))))],
            "changed by a lambda called in the block" => [lambda, With(box, called)],
            "changed by a lambda handed to a method that runs it" => [With(box, lambda, Do(Calling(run, Use(go))), With(New(f.Box), called))],
            "changed by a method group taken outside the block" => [With(New(f.Box), Let(go, Group(change)), With(box, called))],
            "changed by a lambda called by its second name" => [With(New(f.Box), lambda, Let(again, Use(go)), With(box, Run(Use(again))))],
            "changed by a function a local function runs" => [Let(go, Group(change)), new LocalFunctionStatement(runner, []), With(box, Do(Calling(runner)))],
            "changed by a function a local function runs when it calls itself in the block" or "function a local function runs when it calls itself in a nearer block"
                => [With(New(f.Box), Let(go, Group(change)), new LocalFunctionStatement(repeat, []), Do(Calling(repeat)))],
            "changed by a function one method hands to another" => [With(box, Do(Calling(f.Define(f.Host, "Hands", f.Void, isStatic: true, [runs], p => [Do(Calling(under, p[0])), Do(Calling(run, p[0]))]), Group(change))))],
            "changed by a function a lambda is given" => [Let(again, new LambdaExpression(Node(), [takes], null, Block(Run(Use(takes))), isStatic: false, runs)), With(box, Run(Use(again), Group(change)))],
            "changed by a function a local function gives the name" => [Let(go, Group(show)), new LocalFunctionStatement(naming, []), Do(Calling(naming)), With(box, called)],
            "changed by a function a named lambda gives the name" => [Let(go, Group(show)), Let(again, Lambda(Set(Use(go), Group(change)))), Run(Use(again)), With(box, called)],
            "changed by a function a local function is given and gives the name" => [Let(go, Group(show)), new LocalFunctionStatement(namingTaken, []), Do(Calling(namingTaken, Group(change))), With(box, called)],
            "function a local function gives the name, run in a nearer block" => [Let(go, Group(show)), new LocalFunctionStatement(naming, []), Do(Calling(naming)), With(box, With(New(f.Box), called))],
            "function a local function gives the name after the block" => [Let(go, Group(show)), new LocalFunctionStatement(naming, []), With(box, called), Do(Calling(naming)), With(New(f.Box), called)],
            "name a local function gives another function" => [Let(go, Group(change)), new LocalFunctionStatement(clearing, []), Do(Calling(clearing)), With(box, called)],
            "name a function handed to a method gives another function" => [Let(go, Group(change)), Do(Calling(run, Lambda(Set(Use(go), Group(show))))), With(box, called)],
            "name a local function handed to a method gives another function" => [Let(go, Group(change)), new LocalFunctionStatement(clearing, []), Do(Calling(run, Group(clearing))), With(box, called)],
            "name of an earlier round a kept function runs" => [Let(again, Lambda()), new WhileStatement(f.Number(1), Block(Let(go, Group(show)), new LocalFunctionStatement(naming, []), Do(Calling(naming)), With(box, Run(Use(again))), Set(Use(go), Group(show)), Set(Use(again), Lambda(called))))],
            "name of an earlier call a kept function runs" => [new LocalFunctionStatement(each, []), Do(Calling(each, Lambda()))],
            "changed by a function that one kept through a local function runs" => [Let(again, Lambda()), new LocalFunctionStatement(keeps, []), Let(go, Group(change)), Do(Calling(keeps, Lambda(called))), With(box, Run(Use(again)))],
            "name of an earlier round one kept through a local function runs" => [Let(again, Lambda()), new LocalFunctionStatement(keeps, []), new WhileStatement(f.Number(1), Block(keepsRound))],
            "name of an earlier call one kept through a local function runs" => [Let(again, Lambda()), new LocalFunctionStatement(keeps, []), new LocalFunctionStatement(eachKept, []), Do(Calling(eachKept))],
            "name given another function before the block offers the value" => [Let(second, New(f.Box)), Let(go, Group(show)), new LocalFunctionStatement(namingTaken, []), new LocalFunctionStatement(offers, []), Do(Calling(namingTaken, Group(change))), Do(Calling(offers)), Set(Use(second), box), Do(Calling(namingTaken, Group(show))), Do(Calling(offers))],
            "name given another function before a local function offers what it is given" => [Let(go, Group(show)), new LocalFunctionStatement(namingTaken, []), new LocalFunctionStatement(offersGiven, []), Do(Calling(namingTaken, Group(change))), Do(Calling(offersGiven, New(f.Box))), Do(Calling(namingTaken, Group(show))), Do(Calling(offersGiven, box))],
            "changed by a function a lambda offers what it takes from context" => keptOffer(show, change),
            "function a lambda offers what it takes from context, before one kept offers the value to another" => keptOffer(change, show),
            "name a local function gave many functions" => [Let(go, Group(show)), new LocalFunctionStatement(namingTaken, []), .. Enumerable.Range(0, 70).Select(_ => Do(Calling(namingTaken, Lambda()))), Do(Calling(namingTaken, Group(change))), Do(Calling(namingTaken, Group(show))), With(box, called)],
            "function an async function gives the name" => [Let(go, Group(show)), new LocalFunctionStatement(namingLater, []), Do(Calling(namingLater)), With(box, called)],
            "function a call that is not awaited gives the name" => [Let(go, Group(show)), new LocalFunctionStatement(naming, []), Do(new AsyncExpression(Node(), Calling(naming), f.Void, isLift: true)), With(box, called)],
            "function given to the name of an earlier round" => [Let(again, Lambda()), new WhileStatement(f.Number(1), Block(Let(go, Group(show)), Run(Use(again)), With(box, called), Set(Use(again), Lambda(Set(Use(go), Group(change))))))],
            "changed by a drop" or "only read by a drop" => [With(box, With(New(guard)))],
            "changed by an inherited drop" => [With(box, With(New(derived)))],
            "changed by a drop in a method with no clause" => [With(box, Do(Calling(f.Define(f.Host, "Ends", f.Void, isStatic: true, [], _ => [With(New(guard))]))))],
            "changed by the drop of a local" => [With(box, Let(Named("held", guard), New(guard)))],
            "changed by a drop outside the block" => [With(New(f.Box), With(box, Do(Calling(show))), With(New(guard)))],
            "method group called in a nearer block" => [With(box, Let(go, Group(change)), With(New(f.Box), called))],
            "method group that never runs" => [With(box, Let(go, Group(change)))],
            "function handed to a method that runs it in its own block" => [With(box, Do(Calling(under, Group(change))), Do(Calling(under, Lambda(Do(Calling(change))))))],
            "function handed to a method that never runs it" => [With(box, Do(Calling(take, Group(change))))],
            "function kept in a field" => [With(box, Set(Static(field), Lambda(Do(Calling(change))))), With(New(f.Box), Run(Static(field)))],
            "function given to the name after the block" => [Let(go, Group(show)), With(box, called), Set(Use(go), Group(change)), With(New(f.Box), called)],
            "function given to the name between two runs of a lambda" => [Let(go, Group(show)), Let(again, Lambda(called)), With(box, Run(Use(again))), Set(Use(go), Group(change)), With(New(f.Box), Run(Use(again)))],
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

        Statement[] keptOffer(Method first, Method later)
        {
            return [Let(again, Lambda()), new LocalFunctionStatement(keeps, []), With(New(f.Box), Let(go, offersContext), Run(Use(go), Group(first)), Do(Calling(keeps, Lambda(With(box, Run(Use(go), Group(later)))))), Run(Use(again)))];
        }
    }

    private Expression Lambda(params Statement[] body)
    {
        return new LambdaExpression(Node(), [], null, Block(body), isStatic: false, new FunctionType([], f.Void));
    }

    private Expression Group(Method method)
    {
        return new FunctionReferenceExpression(Node(), null, method, new FunctionType([], f.Void));
    }

    private Statement Run(Expression function, params Expression[] arguments)
    {
        return Do(new InvocationExpression(Node(), function, arguments, f.Void, null, []));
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