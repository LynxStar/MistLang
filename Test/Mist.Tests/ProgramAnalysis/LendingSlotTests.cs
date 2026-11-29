using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A fresh linear or relevant value that nothing takes is held by the statement that makes it and released when it ends,
/// whichever slot of whichever node it sits in; a slot that takes the value leaves it to its new owner. A relevant value
/// given to a delegate or a .NET parameter stays the caller's; a linear one moves there.
/// </summary>
[Trait("Tier", "1")]
public sealed class LendingSlotTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void EveryNodeKindHasALendingRow()
    {
        var missing = BodyWalker.Kinds.Except(LendingSlots.Kinds).Select(kind => kind.Name).Order().ToList();
        var extra = LendingSlots.Kinds.Except(BodyWalker.Kinds).Select(kind => kind.Name).Order().ToList();

        Assert.True(missing.Count == 0, "Node kinds LendingSlots has no row for: " + string.Join(", ", missing));
        Assert.True(extra.Count == 0, "LendingSlots rows for types that are not node kinds: " + string.Join(", ", extra));
    }

    public static TheoryData<string, string, bool> Slots()
    {
        var rows = new TheoryData<string, string, bool>();
        foreach(var discipline in new[] { "linear", "relevant" })
        {
            rows.Add("a built-in operator's operand", discipline, true);
            rows.Add("a negation's operand", discipline, true);
            rows.Add("an interpolation hole", discipline, true);
            rows.Add("an index's receiver", discipline, true);
            rows.Add("a call's receiver", discipline, true);
            rows.Add("a property read's receiver", discipline, true);
            rows.Add("a field read's receiver", discipline, true);
            rows.Add("a pattern's scrutinee", discipline, true);
            rows.Add("a switch's scrutinee", discipline, true);
            rows.Add("a discarded statement", discipline, true);
            rows.Add("a foreach collection", discipline, true);
            rows.Add("a .NET argument", discipline, discipline == "relevant");
            rows.Add("a delegate argument", discipline, discipline == "relevant");
            rows.Add("a Mist argument", discipline, false);
            rows.Add("a declaration", discipline, false);
            rows.Add("a return", discipline, false);
            rows.Add("an assignment", discipline, false);
            rows.Add("an array element", discipline, false);
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void AFreshValueNothingTakesIsHeldByItsStatement(string slot, string discipline, bool held)
    {
        var type = discipline == "linear" ? f.Token : f.Shared;
        var fresh = f.New(1, type);

        var lent = LentValues.Once(Statement(slot, fresh, type));

        Assert.Equal(held, lent.Contains(fresh));
    }

    [Theory]
    [InlineData("linear", false)]
    [InlineData("relevant", true)]
    [InlineData("an awaited relevant task", false)]
    public void OnlyARelevantValueStaysWithTheCallerOfADotNetMember(string kind, bool stays)
    {
        var type = kind switch
        {
            "linear" => f.Token,
            "relevant" => f.Shared,
            _ => f.Task,
        };

        Assert.Equal(stays, LocalLifetimes.StaysWithCaller(type, Foreign("Show", type)));
        Assert.False(LocalLifetimes.StaysWithCaller(type, f.Taking("Keep", type)));
    }

    [Theory]
    [InlineData("linear", false)]
    [InlineData("relevant", true)]
    [InlineData("a relevant task", true)]
    public void ARelevantValueGivenToADelegateStaysWithTheCaller(string kind, bool stays)
    {
        var type = kind switch
        {
            "linear" => f.Token,
            "relevant" => f.Shared,
            _ => f.Task,
        };

        Assert.Equal(stays, LocalLifetimes.StaysWithCaller(type, callee: null));
    }

    private Statement Statement(string slot, NewExpression fresh, ClassType type)
    {
        var local = f.Local("x", type);
        return slot switch
        {
            "a built-in operator's operand" => Run(new BinaryExpression(HandBuiltModel.Node(), fresh, BinaryOperatorKind.Equal, Ref(local), f.Boolean)),
            "a negation's operand" => Run(new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, fresh, f.Boolean)),
            "an interpolation hole" => Run(new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(fresh)], f.Text)),
            "an index's receiver" => Run(new IndexExpression(HandBuiltModel.Node(), fresh, HandBuiltModel.Literal(f.Int32, 0), f.Int32)),
            "a call's receiver" => Run(Called(fresh, type)),
            "a property read's receiver" => Run(Read(fresh, type, field: false)),
            "a field read's receiver" => Run(Read(fresh, type, field: true)),
            "a pattern's scrutinee" => Run(f.Lending(fresh, f.Local("p", type))),
            "a switch's scrutinee" => Run(new SwitchExpression(HandBuiltModel.Node(), fresh,
                [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, HandBuiltModel.Literal(f.Int32, 1))], f.Int32)),
            "a discarded statement" => Run(fresh),
            "a foreach collection" => new ForEachStatement(f.Local("e", f.Int32), fresh, HandBuiltModel.Block()),
            "a .NET argument" => Run(f.Call(Foreign("Show", type), fresh)),
            "a delegate argument" => Run(new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("d", f.Int32)), [fresh], f.Void, null, [type])),
            "a Mist argument" => Run(f.Call(f.Taking("Keep", type), fresh)),
            "a declaration" => Declare(local, fresh),
            "a return" => Return(fresh),
            "an assignment" => Run(Assign(local, fresh)),
            _ => Run(new ArrayLiteralExpression(HandBuiltModel.Node(), type, [fresh], type)),
        };
    }

    private Method Foreign(string name, IMistType type)
    {
        var dotnet = HandBuiltModel.Class("Console");
        dotnet.Modifiers = new MemberModifiers { IsClrProjected = true };
        var method = new Method(name, f.Void, [new Parameter("value", type)], new MemberModifiers { IsStatic = true, IsClrProjected = true }) { DeclaringType = dotnet };
        dotnet.MethodsList.Add(method);
        return method;
    }

    private InvocationExpression Called(Expression receiver, ClassType type)
    {
        var get = new Method("Get", f.Int32, [], default) { DeclaringType = type };
        type.MethodsList.Add(get);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Get", f.Int32);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Int32, get, []);
    }

    private MemberAccessExpression Read(Expression receiver, ClassType type, bool field)
    {
        if(field)
        {
            var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = type };
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Id", f.Int32, member: new FieldResult(id, type, []));
        }

        var count = new Property("Count", f.Int32, default) { DeclaringType = type, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Count", f.Int32, member: new PropertyResult(count, type, []));
    }
}