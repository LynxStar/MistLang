using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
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
public sealed class ReadonlyFunctionValueTests
{
    private readonly HandlingFragments f = new();
    private readonly Field other;
    private readonly Method link;
    private readonly Method reset;
    private readonly FunctionType runs;

    public ReadonlyFunctionValueTests()
    {
        other = OwnedSlotFragments.Hold(f.Holder, "Other", f.Box);
        link = f.Define(f.Holder, "Link", f.Void, isStatic: false, [], _ => [Set(Static(other), Static(f.Kept))]);
        reset = f.Define(f.Holder, "Reset", f.Void, isStatic: false, [], _ => [Set(Static(other), New(f.Box))]);
        runs = new FunctionType([], f.Void);
    }

    [Theory]
    [InlineData("linked by a lambda")]
    [InlineData("linked by a method group")]
    [InlineData("linked by a local function")]
    [InlineData("linked by a lambda that runs another")]
    [InlineData("linked by one of two functions")]
    [InlineData("linked by a function that calls itself")]
    [InlineData("linked by a method, then handed on")]
    [InlineData("linked, then a function kept in an array that resets nothing runs")]
    [InlineData("linked, then changed before a function kept in an array runs")]
    [InlineData("linked, then changed after a function that never returns")]
    public void ConstructorMayNotChangeAFieldAFunctionItRanLinkedToTheParameter(string shape)
    {
        Assert.Equal("MIST0710", Assert.Single(Judged(shape)).Number.Value);
    }

    [Theory]
    [InlineData("linked by a function that runs later")]
    [InlineData("linked by a function that never runs")]
    [InlineData("another function runs")]
    [InlineData("name given another function")]
    [InlineData("reset by a lambda")]
    [InlineData("reset by a method group")]
    [InlineData("reset by a lambda handed to a method")]
    [InlineData("reset by a lambda that runs itself")]
    [InlineData("reset by a function kept in an array")]
    [InlineData("reset by a function kept in a tuple")]
    [InlineData("reset by a function kept in a new object")]
    [InlineData("reset by a function kept in a field")]
    [InlineData("reset by a function a method returns")]
    [InlineData("reset by a function its own method runs")]
    [InlineData("reset by a function a lambda gave to the name")]
    [InlineData("reset through a reference argument")]
    [InlineData("reset through a reference local")]
    public void ConstructorMayChangeAFieldThatDoesNotHoldTheParameter(string shape)
    {
        Assert.Empty(Judged(shape));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MethodGroupOfAMemberTheTypeOnlyInheritsFromDotNetChangesNothing(bool isForeign)
    {
        var root = OwnedSlotFragments.Class("Root", DeclarationFragments.Public with { IsIntrinsic = isForeign });
        var inherited = new Method("Describe", f.Int32, [], DeclarationFragments.Public with { IsIntrinsic = isForeign })
        {
            DeclaringType = isForeign ? root : f.Holder,
            Body = isForeign ? null : Block(Do(f.Clearing(Static(f.Kept))), Give(f.Number(1))),
        };

        _ = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), Do(new FunctionReferenceExpression(Node(), new ThisExpression(Node(), f.Holder), inherited, new FunctionType([], f.Int32)))], isReadonly: true);

        Assert.Equal(isForeign ? [] : ["MIST0710"], f.Analyze().Select(refusal => refusal.Number.Value));
    }

    private IReadOnlyList<Diagnostic> Judged(string shape)
    {
        var go = Named("go", runs);
        var second = Named("second", runs);
        var alias = Named("alias", f.Box, isRef: true);
        var inner = new Method("Inner", f.Void, [], default) { Body = Block(Do(OnThis(link))) };
        var again = new Method("Again", f.Void, [], default) { Body = Block() };
        again.Body.Statements = Block(new IfStatement(f.Number(1), Block(Do(Calling(again))), Block(Do(OnThis(link))))).Statements;
        var take = f.Define(f.Host, "Take", f.Void, isStatic: true, [runs], _ => []);
        var replaced = new Parameter("slot", f.Box, new ParameterModifier(IsReadonly: false, IsRef: true, OwnershipKind.Unrestricted, ByRefDirection.Ref));
        var replace = new Method("Replace", f.Void, [replaced], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Host,
            Body = Block(Set(Use(new LocalVariable("slot", f.Box) { Parameter = replaced, IsRef = true }), New(f.Box))),
        };
        var clear = Do(f.Clearing(Static(other)));
        var kept = OwnedSlotFragments.Hold(f.Holder, "Go", runs);
        var get = f.Define(f.Holder, "Get", runs, isStatic: false, [], _ => [Give(Group(reset))]);
        var fire = f.Define(f.Holder, "Fire", f.Void, isStatic: false, [], _ => [Run(Static(kept))]);
        var all = Named("all", runs);
        var first = new IndexExpression(Node(), Use(all), f.Number(0), runs);

        Statement[] body = shape switch
        {
            "linked by a lambda" => [Let(go, Lambda(Do(OnThis(link)))), Run(go), clear],
            "linked by a method group" => [Let(go, Group(link)), Run(go), clear],
            "linked by a local function" => [new LocalFunctionStatement(inner, []), Do(Calling(inner)), clear],
            "linked by a lambda that runs another" => [Let(go, Lambda(Do(OnThis(link)))), Let(second, Lambda(Run(go))), Run(second), clear],
            "linked by one of two functions" => [Let(go, f.Either(Group(link), Group(reset))), Run(go), clear],
            "linked by a function that calls itself" => [new LocalFunctionStatement(again, []), Do(Calling(again)), clear],
            "linked by a method, then handed on" => [Do(OnThis(link)), Do(Calling(take, Group(link))), clear],
            "linked by a function that runs later" => [Let(go, Group(link)), clear, Run(go)],
            "linked by a function that never runs" => [Let(go, Lambda(Do(OnThis(link)))), clear],
            "another function runs" => [Let(go, Group(link)), Let(second, Lambda()), Run(second), clear, Run(go)],
            "name given another function" => [Let(go, Group(link)), Set(Use(go), Lambda()), Run(go), clear],
            "reset by a lambda" => [Do(OnThis(link)), Let(go, Lambda(Set(Static(other), New(f.Box)))), Run(go), clear],
            "reset by a lambda that runs itself" => [Do(OnThis(link)), Let(go, Lambda()), Set(Use(go), Lambda(new IfStatement(f.Number(1), Block(Run(go)), Block(Set(Static(other), New(f.Box)))))), Run(go), clear],
            "linked, then changed after a function that never returns" => [Do(OnThis(link)), Let(go, Lambda()), Set(Use(go), Lambda(Run(go))), Run(go), clear],
            "reset by a method group" => [Do(OnThis(link)), Let(go, Group(reset)), Run(go), clear],
            "reset by a lambda handed to a method" => [Do(OnThis(link)), Do(Calling(take, Lambda(Set(Static(other), New(f.Box))))), clear],
            "linked, then a function kept in an array that resets nothing runs" => [Do(OnThis(link)), Let(all, Array(Lambda())), Run(first), clear],
            "linked, then changed before a function kept in an array runs" => [Let(all, Array(Group(reset))), Do(OnThis(link)), clear, Run(first)],
            "reset by a function kept in an array" => [Do(OnThis(link)), Let(all, Array(Lambda(Set(Static(other), New(f.Box))))), Run(first), clear],
            "reset by a function kept in a tuple" => [Do(OnThis(link)), Run(new TupleLiteralExpression(Node(), [Group(reset)], [null], runs)), clear],
            "reset by a function kept in a new object" => [Do(OnThis(link)), Do(new NewExpression(Node(), f.Shelf, [], null, [new ObjectInitializerAssignment(Node(), "Go", Group(reset), runs)], null)), Do(Calling(take, Use(second))), clear],
            "reset by a function kept in a field" => [Set(Static(kept), Group(reset)), Do(OnThis(link)), Run(Static(kept)), clear],
            "reset by a function a method returns" => [Do(OnThis(link)), Run(OnThis(get)), clear],
            "reset by a function its own method runs" => [Set(Static(kept), Group(reset)), Do(OnThis(link)), Do(OnThis(fire)), clear],
            "reset by a function a lambda gave to the name" => [Do(OnThis(link)), Let(go, Lambda()), Let(second, Lambda(Set(Use(go), Group(reset)))), Run(second), Run(go), clear],
            "reset through a reference argument" => [Do(OnThis(link)), Do(Calling(replace, Static(other))), clear],
            "reset through a reference local" => [Do(OnThis(link)), Let(alias, Static(other)), Set(Use(alias), New(f.Box)), clear],
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        _ = f.Building(f.Holder, [f.Box], p => [Set(Static(f.Kept), p[0]), .. body], isReadonly: true);

        return f.Analyze();
    }

    private Expression Lambda(params Statement[] body)
    {
        return new LambdaExpression(Node(), [], null, Block(body), isStatic: false, runs);
    }

    private Expression Group(Method method)
    {
        return new FunctionReferenceExpression(Node(), new ThisExpression(Node(), f.Holder), method, runs);
    }

    private Expression Array(Expression element)
    {
        return new ArrayLiteralExpression(Node(), runs, [element], runs);
    }

    private Statement Run(LocalVariable function)
    {
        return Run(Use(function));
    }

    private Statement Run(Expression function)
    {
        return Do(new InvocationExpression(Node(), function, [], f.Void, null, []));
    }

    private static Expression OnThis(Method method)
    {
        return On(new ThisExpression(Node(), method.DeclaringType!), method);
    }
}