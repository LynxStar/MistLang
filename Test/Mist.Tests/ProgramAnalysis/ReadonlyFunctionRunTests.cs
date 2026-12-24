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
public sealed class ReadonlyFunctionRunTests
{
    private readonly HandlingFragments f = new();
    private readonly Field other;
    private readonly Field third;
    private readonly Method link;
    private readonly Method fresh;
    private readonly Method reset;
    private readonly Method change;
    private readonly FunctionType runs;

    public ReadonlyFunctionRunTests()
    {
        other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        third = OwnedSlotFragments.Hold(f.Holder, "Third", f.Box);
        link = f.Define(f.Holder, "Link", f.Void, isStatic: false, [], _ => [Set(Static(other), Static(f.Kept))]);
        fresh = f.Define(f.Holder, "Fresh", f.Void, isStatic: false, [], _ => [Set(Static(f.Kept), New(f.Box))]);
        reset = f.Define(f.Holder, "Reset", f.Void, isStatic: false, [], _ => [Set(Static(other), New(f.Box))]);
        runs = new FunctionType([], f.Void);

        var given = new LocalVariable("given", f.Box) { IsContextBound = true, IsClauseBound = true };
        change = f.Define(f.Host, "Change", f.Void, isStatic: true, [], _ => [Do(f.Clearing(Use(given)))]);
        change.ContextBindingsList.Add(new ContextBinding(f.Box, given.Name));
    }

    [Theory]
    [InlineData("ab", false, false)]
    [InlineData("ba", true, false)]
    [InlineData("ab", false, true)]
    [InlineData("ba", true, true)]
    public void ConstructorMayChangeAFieldTwoFunctionsOfOneCallTookTheParameterFrom(string order, bool swapped, bool areGroups)
    {
        var both = f.Define(f.Holder, "Both", f.Void, isStatic: false, [runs, runs], p => order == "ab" ? [Run(p[0]), Run(p[1])] : [Run(p[1]), Run(p[0])]);
        var first = areGroups ? Group(fresh) : Lambda(Do(OnThis(fresh)));
        var second = areGroups ? Group(link) : Lambda(Do(OnThis(link)));

        Assert.Empty(Judged([Do(OnThis(link)), Do(swapped ? OnThis(both, second, first) : OnThis(both, first, second)), Clear(other)]));
    }

    [Theory]
    [InlineData("lambda")]
    [InlineData("handed on by a function handed on")]
    public void ConstructorMayChangeAFieldAFunctionRunTwiceTookTheParameterFrom(string shape)
    {
        var kept = OwnedSlotFragments.Hold(f.Holder, "Go", runs);
        var save = f.Define(f.Holder, "Save", f.Void, isStatic: false, [runs], p => [Set(Static(kept), p[0])]);
        var twice = f.Define(f.Holder, "Twice", f.Void, isStatic: false, [runs], p => [Run(p[0]), Run(p[0])]);
        var go = f.Define(f.Holder, "GoTwice", f.Void, isStatic: false, [], _ => [Run(Static(kept)), Run(Static(kept))]);

        Statement[] body = shape == "lambda"
            ? [Do(OnThis(twice, Lambda(Do(OnThis(link)), Do(OnThis(fresh)))))]
            : [Do(OnThis(save, Lambda(Do(OnThis(save, Lambda(Do(OnThis(reset)))))))), Do(OnThis(go))];

        Assert.Empty(Judged([Do(OnThis(link)), .. body, Clear(other)]));
    }

    [Theory]
    [InlineData("changes the field", "MIST0710")]
    [InlineData("offers the field", "MIST0711")]
    [InlineData("moves the field", "MIST0710")]
    [InlineData("moves the field through a local", "MIST0710")]
    [InlineData("puts the field in a local", "MIST0710")]
    [InlineData("changes a local", "MIST0710")]
    [InlineData("returns the field", "MIST0710")]
    [InlineData("runs a function that changes the field", "MIST0710")]
    [InlineData("is a local function that offers the field", "MIST0711")]
    [InlineData("is a local function that offers what it is given", "MIST0711")]
    public void FunctionIsJudgedByWhatTheFieldHoldsWhereItRuns(string shape, string expected)
    {
        Assert.Empty(Judged(shape, isLinkedFirst: false));
        Assert.Equal(expected, Assert.Single(new ReadonlyFunctionRunTests().Judged(shape, isLinkedFirst: true)));
    }

    [Theory]
    [InlineData("runs it", true, true)]
    [InlineData("runs it", false, false)]
    [InlineData("runs it, then links", false, false)]
    [InlineData("links, then runs it", false, true)]
    [InlineData("resets, then runs it", true, false)]
    [InlineData("runs another that resets, then runs it", true, false)]
    [InlineData("runs it, then another that resets", true, true)]
    public void FunctionAMethodRunsIsJudgedWhereTheMethodRunsIt(string shape, bool isLinkedFirst, bool refused)
    {
        var take = f.Define(f.Holder, "Take", f.Void, isStatic: false, [runs, runs], p => shape switch
        {
            "runs it" => [Run(p[0])],
            "runs it, then links" => [Run(p[0]), Set(Static(other), Static(f.Kept))],
            "links, then runs it" => [Set(Static(other), Static(f.Kept)), Run(p[0])],
            "resets, then runs it" => [Set(Static(other), New(f.Box)), Run(p[0])],
            "runs another that resets, then runs it" => [Run(p[1]), Run(p[0])],
            "runs it, then another that resets" => [Run(p[0]), Run(p[1])],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        });
        var handed = Do(OnThis(take, Lambda(Clear(other)), shape.Contains("another") ? Group(reset) : Lambda()));

        Assert.Equal(refused ? ["MIST0710"] : [], Judged(isLinkedFirst ? [Do(OnThis(link)), handed, Do(OnThis(reset))] : [handed, Do(OnThis(link))]));
    }

    [Theory]
    [InlineData("handed on before the link", false)]
    [InlineData("handed on after the link", true)]
    [InlineData("handed on between the link and a reset", false)]
    [InlineData("created before the link and handed on after it", true)]
    public void FunctionNoKnownRunReachesIsJudgedByWhatTheFieldAlwaysHoldsOnceItIsHandedOn(string shape, bool refused)
    {
        var take = f.Define(f.Host, "Take", f.Void, isStatic: true, [runs], _ => []);
        var go = Named("go", runs);
        var handed = Do(Calling(take, Lambda(Clear(other))));

        Assert.Equal(refused ? ["MIST0710"] : [], Judged(shape switch
        {
            "handed on before the link" => [handed, Do(OnThis(link))],
            "handed on after the link" => [Do(OnThis(link)), handed],
            "handed on between the link and a reset" => [Do(OnThis(link)), handed, Do(OnThis(reset))],
            "created before the link and handed on after it" => [Let(go, Lambda(Clear(other))), Do(OnThis(link)), Do(Calling(take, Use(go)))],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        }));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FunctionThatRanWithTheParameterDoesNotKeepItForItsNextRun(bool isReset)
    {
        var go = Named("go", runs);

        Assert.Equal(isReset ? [] : ["MIST0710"], Judged(
            [Let(go, Lambda(Set(Static(third), Static(other)))), Do(OnThis(link)), Run(Use(go)), .. isReset ? [Do(OnThis(reset))] : Array.Empty<Statement>(), Run(Use(go)), Clear(third)]));
    }

    [Theory]
    [InlineData("saved by a lambda", "MIST0710")]
    [InlineData("saved by a lambda another runs", "MIST0710")]
    [InlineData("saved by a lambda a method runs", "MIST0710")]
    [InlineData("saved by a local function", "MIST0710")]
    [InlineData("named, then saved by a lambda", "MIST0710")]
    [InlineData("saved by a saved lambda", "MIST0710")]
    [InlineData("offers the field", "MIST0711")]
    [InlineData("returned", "MIST0710")]
    [InlineData("changes a local", "MIST0710")]
    public void FunctionHandedOnInsideARunIsJudgedByWhatFollowsThatRunToo(string shape, string expected)
    {
        Assert.Empty(HandedOnInside(shape, isReset: true));
        Assert.Equal(expected, Assert.Single(new ReadonlyFunctionRunTests().HandedOnInside(shape, isReset: false)));
    }

    [Fact]
    public void FunctionHandedOnInsideARunKeepsWhatThatRunsOwnLocalHolds()
    {
        var own = Named("own", f.Box);
        var go = Named("go", runs);

        Assert.Equal(["MIST0710"], Judged(
            [Do(OnThis(link)), Let(go, Lambda(Let(own, Static(other)), Do(OnThis(Saving().Save, Lambda(Do(f.Clearing(Use(own)))))))), Run(Use(go)), Do(OnThis(reset))]));
    }

    [Theory]
    [InlineData("resets, runs it, then links", false, false)]
    [InlineData("resets, runs it, then links", true, false)]
    [InlineData("resets, links, then runs it", false, true)]
    [InlineData("resets, links, then runs it", true, true)]
    public void FunctionHandedOnIsJudgedByWhatTheFieldHoldsWhereALaterCallMayRunIt(string shape, bool isLambda, bool refused)
    {
        var (save, kept) = Saving();
        var run = Run(Static(kept));
        Statement[] body = shape == "resets, runs it, then links"
            ? [Do(OnThis(reset)), run, Do(OnThis(link))]
            : [Do(OnThis(reset)), Do(OnThis(link)), run];
        var later = f.Define(f.Holder, "Later", f.Void, isStatic: false, [], _ => isLambda ? [] : body);
        var go = Named("go", runs);

        Assert.Equal(refused ? ["MIST0710"] : [], Judged(
            [Do(OnThis(link)), Do(OnThis(save, Lambda(Clear(other)))), .. isLambda ? [Let(go, Lambda(body)), Run(Use(go))] : new[] { Do(OnThis(later)) }]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FunctionHandedOnDoesNotRunWhatALocalStopsNaming(bool isRenamed)
    {
        var go = Named("go", runs);

        Assert.Equal(isRenamed ? [] : ["MIST0710"], Judged(
            [Let(go, Lambda(Clear(other))), Run(Use(go)), Do(OnThis(link)), Do(OnThis(Saving().Save, Lambda(Run(Use(go))))), .. isRenamed ? [Set(Use(go), Lambda())] : Array.Empty<Statement>()]));
    }

    [Theory]
    [InlineData("links, then runs it", true)]
    [InlineData("links, then runs what offers the field", true, "MIST0711")]
    [InlineData("links, then a method runs it for another", true)]
    [InlineData("a method links, then runs it", true)]
    [InlineData("a method saves, links and runs it", true)]
    [InlineData("links, then runs one that runs it", true)]
    [InlineData("links, then runs it from another field", true)]
    [InlineData("links, then runs what puts the field in a local", true)]
    [InlineData("links, calls a method that calls itself, then runs it", true)]
    [InlineData("a method links, then runs what puts the field in a local", true)]
    [InlineData("links, runs what puts the field in a local, then what resets the local", false)]
    [InlineData("links, runs what puts the field in a local, resets the field, then runs it again", false)]
    [InlineData("a method runs what puts the field in a local, resets the field, then runs it again", false)]
    [InlineData("links, then a method resets the local it changes and runs it", false)]
    [InlineData("links, then a method that calls itself resets the field", false)]
    [InlineData("links, then methods that call each other reset the field", false)]
    [InlineData("links, then a method that calls itself saves another", false)]
    [InlineData("links, then runs another whose method that calls itself resets the field", false)]
    [InlineData("a method that calls itself resets the field, then runs it", false)]
    [InlineData("a method stores what another may return, then runs it", false)]
    [InlineData("links, then a function run for many functions resets the field", false)]
    [InlineData("links, runs what stores the field through a method, then changes another field", false)]
    [InlineData("changes another field, links, then runs what stores the field through a method", false)]
    [InlineData("links, runs what offers the field to a function, resets the field, then runs it for another function", false)]
    [InlineData("links, then runs what a function given to its local later resets the field for", false)]
    [InlineData("links, then runs another whose function given later resets the field", false)]
    [InlineData("runs it, then links", false)]
    [InlineData("links, then a method resets and runs it", false)]
    [InlineData("saves another, links, then runs that", false)]
    [InlineData("another function saves another, then links and runs that", false)]
    [InlineData("links, then runs another field", false)]
    [InlineData("links, then runs one that saves it", false)]
    [InlineData("links in a call that is not awaited, then runs it", false)]
    [InlineData("a base that hands the object on, then links and runs it", false)]
    public void FunctionKeptInAFieldIsJudgedWhereAMethodRunsIt(string shape, bool refused, string expected = "MIST0710")
    {
        var (save, kept) = Saving();
        var second = OwnedSlotFragments.Hold(f.Holder, "Second", runs);
        var saveSecond = f.Define(f.Holder, "SaveSecond", f.Void, isStatic: false, [runs], p => [Set(Static(second), p[0])]);
        var go = f.Define(f.Holder, "RunKept", f.Void, isStatic: false, [], _ => [Run(Static(kept))]);
        var goSecond = f.Define(f.Holder, "RunSecond", f.Void, isStatic: false, [], _ => [Run(Static(second))]);
        var again = f.Define(f.Holder, "Again", f.Void, isStatic: false, [], _ => []);
        again.Body!.Statements = [Do(OnThis(again))];
        var changes = Lambda(Clear(other));
        var local = Named("local", f.Box);
        var puts = Lambda(Set(Use(local), Static(other)));
        var recursive = f.Define(f.Holder, "Recursive", f.Void, isStatic: false, [], _ => []);
        var mutual = f.Define(f.Holder, "Mutual", f.Void, isStatic: false, [], _ => [new IfStatement(f.Number(1), Block(Do(OnThis(recursive))), Block(Set(Static(other), New(f.Box))))]);
        recursive.Body!.Statements = [new IfStatement(f.Number(1), Block(Do(OnThis(shape.Contains("each other", StringComparison.Ordinal) ? mutual : recursive))), Block(shape.Contains("saves another", StringComparison.Ordinal) ? Set(Static(kept), Lambda()) : Set(Static(other), New(f.Box)))),
            .. shape.StartsWith("a method that calls itself", StringComparison.Ordinal) ? [Run(Static(kept))] : Array.Empty<Statement>()];
        var free = OwnedSlotFragments.Hold(f.Holder, "Free", f.Box);
        var keeps = Do(OnThis(save, Lambda(Do(OnThis(f.Define(f.Holder, "Keep", f.Void, isStatic: false, [f.Box], p => [Set(Static(third), p[0])]), Static(other))))));
        var named = Named("named", runs);
        var resets = Set(Use(named), Lambda(Do(OnThis(reset))));
        var either = f.Define(f.Host, "Either", f.Box, isStatic: true, [f.Box], p => [new IfStatement(f.Number(1), Block(new ReturnStatement(p[0], f.Box)), null), new ReturnStatement(New(f.Box), f.Box)]);
        var taken = new Parameter("taken", runs, default);
        var runsTaken = new Method("RunsTaken", f.Void, [taken], default) { Body = Block(Run(Use(new LocalVariable("taken", runs) { Parameter = taken }))) };

        if(shape.StartsWith("a base", StringComparison.Ordinal))
        {
            var root = OwnedSlotFragments.Class("Root", default);
            var last = new Field("Last", root, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { DeclaringType = f.Host };
            _ = f.Building(root, [], _ => [Set(Static(last), new ThisExpression(Node(), root))]);
            f.Holder.BaseType = root;
        }

        Statement[] body = shape switch
        {
            "links, then runs what offers the field" => [Do(OnThis(save, Lambda(With(Static(other), Do(Calling(change)))))), Do(OnThis(link)), Do(OnThis(go))],
            "links, then a method runs it for another" => [Do(OnThis(save, changes)), Do(OnThis(link)), Do(OnThis(f.Define(f.Holder, "Outer", f.Void, isStatic: false, [], _ => [Do(OnThis(go))])))],
            "a method links, then runs it" => [Do(OnThis(save, changes)), Do(OnThis(f.Define(f.Holder, "LinkAndRun", f.Void, isStatic: false, [], _ => [Set(Static(other), Static(f.Kept)), Run(Static(kept))])))],
            "a method saves, links and runs it" => [Do(OnThis(f.Define(f.Holder, "All", f.Void, isStatic: false, [runs], p => [Do(OnThis(save, p[0])), Do(OnThis(link)), Do(OnThis(go))]), changes))],
            "links, then runs one that runs it" => [Do(OnThis(saveSecond, changes)), Do(OnThis(save, Lambda(Do(OnThis(goSecond))))), Do(OnThis(link)), Do(OnThis(go))],
            "links, then runs it from another field" => [Set(Static(kept), changes), Set(Static(second), Static(kept)), Do(OnThis(link)), Run(Static(second))],
            "links, then runs what puts the field in a local" => [Let(local, New(f.Box)), Do(OnThis(save, Lambda(Set(Use(local), Static(other))))), Do(OnThis(link)), Do(OnThis(go)), Do(f.Clearing(Use(local)))],
            "links, calls a method that calls itself, then runs it" => [Do(OnThis(save, changes)), Do(OnThis(link)), Do(OnThis(again)), Do(OnThis(go))],
            "a method links, then runs what puts the field in a local" => [Let(local, New(f.Box)), Do(OnThis(save, puts)), Do(OnThis(f.Define(f.Holder, "LinkAndRun", f.Void, isStatic: false, [], _ => [Do(OnThis(link)), Run(Static(kept))]))), Do(f.Clearing(Use(local)))],
            "links, runs what puts the field in a local, then what resets the local" => [Let(local, New(f.Box)), Do(OnThis(save, puts)), Do(OnThis(saveSecond, Lambda(Set(Use(local), New(f.Box))))), Do(OnThis(link)), Do(OnThis(go)), Do(OnThis(goSecond)), Do(f.Clearing(Use(local)))],
            "links, runs what puts the field in a local, resets the field, then runs it again" => [Let(local, New(f.Box)), Do(OnThis(save, puts)), Do(OnThis(link)), Do(OnThis(go)), Do(OnThis(reset)), Do(OnThis(go)), Do(f.Clearing(Use(local)))],
            "a method runs what puts the field in a local, resets the field, then runs it again" => [Let(local, New(f.Box)), Do(OnThis(save, puts)), Do(OnThis(link)), Do(OnThis(f.Define(f.Holder, "RunTwice", f.Void, isStatic: false, [], _ => [Run(Static(kept)), Set(Static(other), New(f.Box)), Run(Static(kept))]))), Do(f.Clearing(Use(local)))],
            "links, then a method resets the local it changes and runs it" => [Let(local, New(f.Box)), Do(OnThis(save, Lambda(Do(f.Clearing(Use(local)))))), Do(OnThis(link)), Set(Use(local), Static(other)), Do(OnThis(f.Define(f.Holder, "RunBoth", f.Void, isStatic: false, [runs], p => [Run(p[0]), Run(Static(kept))]), Lambda(Set(Use(local), New(f.Box))))), Set(Use(local), New(f.Box))],
            "links, then a method that calls itself resets the field" or "links, then methods that call each other reset the field" or "links, then a method that calls itself saves another" => [Do(OnThis(save, changes)), Do(OnThis(link)), Do(OnThis(recursive)), Do(OnThis(go))],
            "links, then runs another whose method that calls itself resets the field" => [Do(OnThis(save, changes)), Do(OnThis(saveSecond, Lambda(Do(OnThis(recursive))))), Do(OnThis(link)), Do(OnThis(goSecond)), Do(OnThis(go))],
            "a method that calls itself resets the field, then runs it" => [Do(OnThis(save, changes)), Do(OnThis(link)), Do(OnThis(recursive))],
            "a method stores what another may return, then runs it" => [Do(OnThis(save, changes)), Do(OnThis(f.Define(f.Holder, "Takes", f.Void, isStatic: false, [], _ => [Set(Static(other), Calling(either, Static(f.Kept)))]))), Do(OnThis(go))],
            "links, then a function run for many functions resets the field" => [Do(OnThis(save, changes)), new LocalFunctionStatement(runsTaken, []), .. Enumerable.Range(0, 70).Select(_ => Do(Calling(runsTaken, Lambda()))), Do(OnThis(link)), Do(Calling(runsTaken, Lambda(Do(OnThis(reset))))), Do(OnThis(go))],
            "links, runs what stores the field through a method, then changes another field" => [keeps, Do(OnThis(link)), Do(OnThis(go)), Clear(free)],
            "changes another field, links, then runs what stores the field through a method" => [Clear(free), keeps, Do(OnThis(link)), Do(OnThis(go))],
            "links, runs what offers the field to a function, resets the field, then runs it for another function" => [Let(named, Lambda()), Do(OnThis(save, Lambda(With(Static(other), Run(Use(named)))))), Do(OnThis(link)), Do(OnThis(go)), Do(OnThis(reset)), Set(Use(named), Group(change)), Do(OnThis(go))],
            "links, then runs what a function given to its local later resets the field for" => [Let(named, Lambda()), new WhileStatement(f.Number(1), Block(Do(OnThis(link)), Run(Static(kept)), resets, Set(Static(kept), Lambda(Run(Use(named)), Clear(other)))))],
            "links, then runs another whose function given later resets the field" => [Let(named, Lambda()), Do(OnThis(saveSecond, Lambda(Run(Use(named))))), Do(OnThis(save, changes)), resets, Do(OnThis(link)), Do(OnThis(goSecond)), Do(OnThis(go))],
            "runs it, then links" => [Do(OnThis(save, changes)), Do(OnThis(go)), Do(OnThis(link))],
            "links in a call that is not awaited, then runs it" => [Do(OnThis(save, changes)), Do(new AsyncExpression(Node(), OnThis(link), f.Void, isLift: true)), Do(OnThis(go))],
            "links, then a method resets and runs it" => [Do(OnThis(save, changes)), Do(OnThis(link)), Do(OnThis(f.Define(f.Holder, "ResetAndRun", f.Void, isStatic: false, [], _ => [Set(Static(other), New(f.Box)), Run(Static(kept))])))],
            "saves another, links, then runs that" => [Do(OnThis(save, changes)), Do(OnThis(save, Lambda())), Do(OnThis(link)), Do(OnThis(go))],
            "another function saves another, then links and runs that" => [Do(OnThis(save, changes)), Do(OnThis(saveSecond, Lambda(Set(Static(kept), Lambda())))), Do(OnThis(goSecond)), Do(OnThis(link)), Do(OnThis(go))],
            "links, then runs another field" => [Do(OnThis(save, changes)), Do(OnThis(link)), Do(OnThis(goSecond))],
            "links, then runs one that saves it" => [Do(OnThis(save, Lambda(Do(OnThis(saveSecond, changes))))), Do(OnThis(link)), Do(OnThis(go))],
            _ => [Do(OnThis(save, changes)), Do(OnThis(link)), Do(OnThis(go))],
        };

        Assert.Equal(refused ? [expected] : [], Judged(body));
    }

    [Theory]
    [InlineData("a field, from a local declared once", true)]
    [InlineData("a field, in a loop", false)]
    [InlineData("a field, in a function that calls itself", false)]
    [InlineData("a field, from a function local, in a loop", false)]
    [InlineData("a local a function assigns, in a loop", false)]
    [InlineData("a local a function assigns, through another local", false)]
    [InlineData("a local a function assigns, given to that function", false)]
    [InlineData("a local another function assigns", false)]
    public void FunctionKeptInAnEarlierRoundIsNotJudgedByTheLocalsOfTheNext(string shape, bool refused)
    {
        var kept = Saving().Kept;
        var own = Named("own", f.Box);
        var go = Named("go", runs);
        var through = Named("through", runs);
        var taken = new Parameter("taken", runs, default);
        var changes = Lambda(Do(f.Clearing(Use(own))));
        var repeat = new Method("Repeat", f.Void, [], default) { Body = Block() };
        var names = new Method("Names", f.Void, [], default) { Body = Block() };
        var namesTaken = new Method("NamesTaken", f.Void, [taken], default) { Body = Block(Set(Use(go), Use(new LocalVariable("taken", runs) { Parameter = taken }))) };
        Statement[] throughField = [Let(own, Static(other)), Run(Static(kept)), Set(Use(own), New(f.Box)), Set(Static(kept), changes)];
        repeat.Body.Statements = [.. throughField, new IfStatement(f.Number(1), Block(Do(Calling(repeat))), null)];
        names.Body.Statements = [Set(Use(go), shape switch
        {
            "a local a function assigns, through another local" => Lambda(Run(Use(through))),
            "a local another function assigns" => Lambda(),
            _ => changes,
        })];

        Statement[] body = shape switch
        {
            "a field, from a local declared once" => [Let(own, New(f.Box)), Set(Static(kept), changes), Set(Use(own), Static(other)), Run(Static(kept))],
            "a field, in a loop" => [loop(throughField)],
            "a field, from a function local, in a loop" => [loop([Let(go, Group(change)), Run(Static(kept)), Set(Use(go), Lambda()), Set(Static(kept), Lambda(With(Static(other), Run(Use(go)))))])],
            "a field, in a function that calls itself" => [new LocalFunctionStatement(repeat, []), Do(Calling(repeat))],
            _ => [Let(go, Lambda()), Let(through, Lambda()), loop([Let(own, Static(other)), Run(Use(go)), Set(Use(own), New(f.Box)), .. named()])],
        };

        Assert.Equal(refused ? ["MIST0710"] : [], Judged([Do(OnThis(link)), .. body]));

        Statement loop(params Statement[] round)
        {
            return new WhileStatement(f.Number(1), Block(round));
        }

        Statement[] named()
        {
            return shape switch
            {
                "a local a function assigns, through another local" => [Set(Use(through), changes), new LocalFunctionStatement(names, []), Do(Calling(names))],
                "a local a function assigns, given to that function" => [new LocalFunctionStatement(namesTaken, []), Do(Calling(namesTaken, changes))],
                "a local another function assigns" => [new LocalFunctionStatement(names, []), Do(Calling(names)), Set(Use(go), changes)],
                _ => [new LocalFunctionStatement(names, []), Do(Calling(names))],
            };
        }
    }

    [Theory]
    [InlineData("context", false)]
    [InlineData("the field or context", false)]
    [InlineData("context or the field", false)]
    [InlineData("context", true)]
    [InlineData("the field or context", true)]
    [InlineData("context or the field", true)]
    public void ContextValueALambdaOffersIsJudgedInTheRunThatTakesIt(string offered, bool isChangedByTheKept)
    {
        var (save, kept) = Saving();
        var given = new LocalVariable("given", f.Box) { IsContextBound = true, IsClauseBound = true };
        var fetch = f.Define(f.Host, "Fetch", f.Box, isStatic: true, [], _ => [new ReturnStatement(Use(given), f.Box)]);
        fetch.ContextBindingsList.Add(new ContextBinding(f.Box, given.Name));
        var either = f.Define(f.Host, "Either", f.Box, isStatic: true, [f.Box, f.Box], p => [new IfStatement(f.Number(1), Block(new ReturnStatement(p[0], f.Box)), null), new ReturnStatement(p[1], f.Box)]);
        var takes = new LocalVariable("takes", runs);
        var offers = Named("offers", runs);
        var value = offered switch
        {
            "context" => Calling(fetch),
            "the field or context" => Calling(either, Static(other), Calling(fetch)),
            _ => Calling(either, Calling(fetch), Static(other)),
        };
        var lambda = new LambdaExpression(Node(), [takes], null, Block(With(value, Run(Use(takes)))), isStatic: false, runs);
        var later = offersTo(isChangedByTheKept);

        Assert.Equal(isChangedByTheKept ? ["MIST0711"] : [], Judged([With(New(f.Box), Let(offers, lambda), offersTo(!isChangedByTheKept),
            Do(OnThis(save, Lambda(offered == "context" ? With(Static(other), later) : later))), Do(OnThis(link)), Run(Static(kept)))]));

        Statement offersTo(bool isChanging)
        {
            return Do(new InvocationExpression(Node(), Use(offers), [isChanging ? Group(change) : Lambda()], f.Void, null, []));
        }
    }

    private (Method Save, Field Kept) Saving()
    {
        var kept = OwnedSlotFragments.Hold(f.Holder, "Go", runs);

        return (f.Define(f.Holder, "Save", f.Void, isStatic: false, [runs], p => [Set(Static(kept), p[0])]), kept);
    }

    private IReadOnlyList<string> HandedOnInside(string shape, bool isReset)
    {
        var (save, _) = Saving();
        var run = f.Define(f.Holder, "Run", f.Void, isStatic: false, [runs], p => [Run(p[0])]);
        var go = Named("go", runs);
        var second = Named("second", runs);
        var held = Named("held", f.Box);
        var makes = new FunctionType([], runs);
        var make = Named("make", makes);
        var saving = Do(OnThis(save, Lambda(Clear(other))));
        var local = new Method("Local", f.Void, [], default) { Body = Block(saving) };
        var returning = new LambdaExpression(Node(), [], Lambda(shape == "changes a local" ? Do(f.Clearing(Use(held))) : Clear(other)), null, isStatic: false, makes);
        var returned = new[] { Let(make, returning), Let(go, new InvocationExpression(Node(), Use(make), [], runs, null, [])) };

        Statement[] body = shape switch
        {
            "saved by a lambda" => [Let(go, Lambda(saving)), Run(Use(go))],
            "saved by a lambda another runs" => [Let(go, Lambda(saving)), Let(second, Lambda(Run(Use(go)))), Run(Use(second))],
            "saved by a lambda a method runs" => [Do(OnThis(run, Lambda(saving)))],
            "saved by a local function" => [new LocalFunctionStatement(local, []), Do(Calling(local))],
            "named, then saved by a lambda" => [Let(go, Lambda(Let(second, Lambda(Clear(other))), Do(OnThis(save, Use(second))))), Run(Use(go))],
            "saved by a saved lambda" => [Do(OnThis(save, Lambda(saving)))],
            "offers the field" => [Let(go, Lambda(Do(OnThis(save, Lambda(With(Static(other), Do(Calling(change)))))))), Run(Use(go))],
            "returned" => [.. returned],
            "changes a local" => [Let(held, Static(other)), .. returned],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        return Judged([Do(OnThis(link)), .. body, .. !isReset ? Array.Empty<Statement>() : shape == "changes a local" ? [Set(Use(held), New(f.Box))] : [Do(OnThis(reset))]]);
    }

    private IReadOnlyList<string> Judged(string shape, bool isLinkedFirst)
    {
        var go = Named("go", runs);
        var second = Named("second", runs);
        var local = Named("local", f.Box);
        var gives = new FunctionType([], f.Box);
        var get = Named("get", gives);
        var taken = new Parameter("taken", f.Box, default);
        var offering = new Method("Offering", f.Void, [], default) { Body = Block(With(Static(other), Do(Calling(change)))) };
        var offeringGiven = new Method("OfferingGiven", f.Void, [taken], default)
        {
            Body = Block(With(Use(new LocalVariable("taken", f.Box) { Parameter = taken }), Do(Calling(change)))),
        };

        var (before, run, after) = shape switch
        {
            "changes the field" => ([Let(go, Lambda(Clear(other)))], [Run(Use(go))], []),
            "offers the field" => ([Let(go, Lambda(With(Static(other), Do(Calling(change)))))], [Run(Use(go))], []),
            "moves the field" => ([Let(go, Lambda(Set(Static(third), Static(other))))], [Run(Use(go))], [Clear(third)]),
            "moves the field through a local" => ([Let(go, Lambda(Let(local, Static(other)), Set(Static(third), Use(local))))], [Run(Use(go))], [Clear(third)]),
            "puts the field in a local" => ([Let(local, New(f.Box)), Let(go, Lambda(Set(Use(local), Static(other))))], [Run(Use(go)), Do(f.Clearing(Use(local)))], isLinkedFirst ? [] : [Run(Use(go))]),
            "changes a local" => ([Let(local, New(f.Box)), Let(go, Lambda(Do(f.Clearing(Use(local)))))], isLinkedFirst ? [Set(Use(local), Static(other)), Run(Use(go))] : [Run(Use(go))], [Set(Use(local), Static(other))]),
            "returns the field" => ([Let(get, new LambdaExpression(Node(), [], Static(other), null, isStatic: false, gives))], [Do(f.Clearing(Give(get)))], [Let(local, Give(get))]),
            "runs a function that changes the field" => ([Let(go, Lambda(Clear(other))), Let(second, Lambda(Run(Use(go))))], [Run(Use(second))], []),
            "is a local function that offers the field" => ([new LocalFunctionStatement(offering, [])], [Do(Calling(offering))], []),
            "is a local function that offers what it is given" => ([new LocalFunctionStatement(offeringGiven, [])], [Do(Calling(offeringGiven, Static(other)))], []),
            _ => default((Statement[], Statement[], Statement[])),
        };

        return Judged(isLinkedFirst ? [.. before, Do(OnThis(link)), .. run, .. after] : [.. before, .. run, Do(OnThis(link)), .. after]);
    }

    private IReadOnlyList<string> Judged(IReadOnlyList<Statement> body)
    {
        _ = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), .. body], isReadonly: true);

        return [.. f.Analyze().Select(refusal => refusal.Number.Value)];
    }

    private Expression Give(LocalVariable function)
    {
        return new InvocationExpression(Node(), Use(function), [], f.Box, null, []);
    }

    private Statement Run(Expression function)
    {
        return Do(new InvocationExpression(Node(), function, [], f.Void, null, []));
    }

    private Statement Clear(Field field)
    {
        return Do(f.Clearing(Static(field)));
    }

    private Expression Lambda(params Statement[] body)
    {
        return new LambdaExpression(Node(), [], null, Block(body), isStatic: false, runs);
    }

    private Expression Group(Method method)
    {
        return new FunctionReferenceExpression(Node(), new ThisExpression(Node(), f.Holder), method, runs);
    }

    private static Statement With(Expression value, params Statement[] body)
    {
        return new WithBlockStatement(value, Block(body));
    }

    private static Expression OnThis(Method method, params Expression[] arguments)
    {
        return On(new ThisExpression(Node(), method.DeclaringType!), method, arguments);
    }
}