using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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
        foreach(var kind in new[] { "linear", "relevant", "linear T", "relevant T" })
        {
            var relevant = kind.StartsWith("relevant", StringComparison.Ordinal);
            rows.Add("a built-in operator's operand", kind, true);
            rows.Add("a negation's operand", kind, true);
            rows.Add("an interpolation hole", kind, true);
            rows.Add("a pattern's scrutinee", kind, true);
            rows.Add("a switch's scrutinee", kind, true);
            rows.Add("a discarded statement", kind, true);
            rows.Add("a compound assignment's value", kind, true);
            rows.Add("a .NET argument", kind, relevant);
            rows.Add("a delegate argument", kind, relevant);
            rows.Add("a Mist argument", kind, false);
            rows.Add("a declaration", kind, false);
            rows.Add("a return", kind, false);
            rows.Add("an assignment", kind, false);
            rows.Add("an array element", kind, false);
            if(kind.EndsWith(" T", StringComparison.Ordinal))
            {
                continue;
            }

            rows.Add("an index's receiver", kind, true);
            rows.Add("a call's receiver", kind, true);
            rows.Add("a conditional call's receiver", kind, true);
            rows.Add("a property read's receiver", kind, true);
            rows.Add("a conditional property read's receiver", kind, true);
            rows.Add("an extension property's receiver", kind, true);
            rows.Add("an extension method's receiver", kind, true);
            rows.Add("a field read's receiver", kind, true);
            rows.Add("a ?? fallback under a field read", kind, true);
            rows.Add("an if condition", kind, true);
            rows.Add("a foreach collection", kind, true);
            rows.Add("a .NET constructor argument", kind, relevant);
        }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Slots))]
    public void AFreshValueNothingTakesIsHeldByItsStatement(string slot, string kind, bool held)
    {
        var (fresh, type) = Fresh(kind);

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
    [InlineData("linear T", false)]
    [InlineData("relevant T", true)]
    public void ARelevantValueGivenToADelegateStaysWithTheCaller(string kind, bool stays)
    {
        var type = kind switch
        {
            "linear" => f.Token,
            "relevant" => f.Shared,
            "a relevant task" => f.Task,
            _ => Fresh(kind).Type,
        };

        Assert.Equal(stays, LocalLifetimes.StaysWithCaller(type, callee: null));
    }

    private (Expression Value, IMistType Type) Fresh(string kind)
    {
        if(kind is "linear" or "relevant")
        {
            var type = kind == "linear" ? f.Token : f.Shared;
            return (f.New(1, type), type);
        }

        var parameter = DeclarationFragments.Parameter(f.Sink, new Scope(null), "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(kind == "linear T" ? TypeParameterConstraintKind.Linear : TypeParameterConstraintKind.Relevant));
        return (f.Call(f.Making("Make", parameter)), parameter);
    }

    private Statement Statement(string slot, Expression fresh, IMistType type)
    {
        var local = f.Local("x", type);
        return slot switch
        {
            "a built-in operator's operand" => Run(new BinaryExpression(HandBuiltModel.Node(), fresh, BinaryOperatorKind.Equal, Ref(local), f.Boolean)),
            "a negation's operand" => Run(new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, fresh, f.Boolean)),
            "an interpolation hole" => Run(new InterpolatedStringExpression(HandBuiltModel.Node(), [new InterpolatedStringHole(fresh)], f.Text)),
            "an index's receiver" => Run(new IndexExpression(HandBuiltModel.Node(), fresh, HandBuiltModel.Literal(f.Int32, 0), f.Int32)),
            "a call's receiver" => Run(Called(fresh, (ClassType)type)),
            "a conditional call's receiver" => Run(Called(fresh, (ClassType)type, conditional: true)),
            "a property read's receiver" => Run(Read(fresh, (ClassType)type, field: false)),
            "a conditional property read's receiver" => Run(Read(fresh, (ClassType)type, field: false, conditional: true)),
            "an extension property's receiver" => Run(Extended(fresh, property: true)),
            "an extension method's receiver" => Run(Extended(fresh, property: false)),
            "a field read's receiver" => Run(Read(fresh, (ClassType)type, field: true)),
            "a ?? fallback under a field read" => Run(Read(new CoalesceExpression(HandBuiltModel.Node(), Ref(local), fresh, type), (ClassType)type, field: true)),
            "an if condition" => When(new BinaryExpression(HandBuiltModel.Node(), Read(fresh, (ClassType)type, field: true), BinaryOperatorKind.Equal,
                HandBuiltModel.Literal(f.Int32, 0), f.Boolean), HandBuiltModel.Block()),
            "a compound assignment's value" => Run(new CompoundAssignmentExpression(HandBuiltModel.Node(), Ref(f.Local("s", f.Text)), BinaryOperatorKind.Add, fresh, f.Text, null, IncrementForm.None)),
            "a .NET constructor argument" => Run(new NewExpression(HandBuiltModel.Node(), Foreign("Show", type).DeclaringType!, [fresh], ForeignConstructor(type), [], [type])),
            "a pattern's scrutinee" => Run(f.Lending(fresh, f.Local("p", type))),
            "a switch's scrutinee" => Run(new SwitchExpression(HandBuiltModel.Node(), fresh,
                [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, HandBuiltModel.Literal(f.Int32, 1))], f.Int32)),
            "a discarded statement" => Run(fresh),
            "a foreach collection" => new ForEachStatement(f.Local("e", f.Int32), fresh, HandBuiltModel.Block()),
            "a .NET argument" => Run(f.Call(Foreign("Show", type), fresh)),
            "a delegate argument" => Run(new InvocationExpression(HandBuiltModel.Node(), Ref(f.Local("d", new FunctionType([type], f.Void))), [fresh], f.Void, null, [type])),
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

    private static Constructor ForeignConstructor(IMistType type)
    {
        var dotnet = HandBuiltModel.Class("Pen");
        dotnet.Modifiers = new MemberModifiers { IsClrProjected = true };
        var constructor = new Constructor("Pen", dotnet, [new Parameter("value", type)], new MemberModifiers { IsClrProjected = true }) { DeclaringType = dotnet };
        dotnet.ConstructorsList.Add(constructor);
        return constructor;
    }

    private InvocationExpression Called(Expression receiver, ClassType type, bool conditional = false)
    {
        var get = new Method("Get", f.Int32, [], default) { DeclaringType = type };
        type.MethodsList.Add(get);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Get", f.Int32, isConditional: conditional);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Int32, get, []);
    }

    private Expression Extended(Expression receiver, bool property)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null);
        if(property)
        {
            var size = new Property("Size", f.Int32, default) { DeclaringBlock = block, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
            return new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, size, "ProbeExtensions", f.Int32);
        }

        var get = new Method("Measure", f.Int32, [], default) { DeclaringBlock = block, Body = HandBuiltModel.Block() };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Measure", f.Int32);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], f.Int32, get, []);
    }

    private MemberAccessExpression Read(Expression receiver, ClassType type, bool field, bool conditional = false)
    {
        if(field)
        {
            var id = new Field("Id", f.Int32, OwnershipKind.Unrestricted, default) { DeclaringType = type };
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Id", f.Int32, isConditional: conditional, member: new FieldResult(id, type, []));
        }

        var count = new Property("Count", f.Int32, default) { DeclaringType = type, Getter = new PropertyAccessor { Body = HandBuiltModel.Block() } };
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Count", f.Int32, isConditional: conditional, member: new PropertyResult(count, type, []));
    }
}