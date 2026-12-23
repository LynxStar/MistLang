using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A member that may write its receiver runs on the storage of the struct a selection chose
/// (ownership-v3 Requirements 7.2, 7.9 and 7.10).
/// </summary>
[Trait("Tier", "2")]
public sealed class SelectedReceiverEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("linear type parameter")]
    [InlineData("linear struct")]
    public void AMemberOfATemporaryRunsWhereTheTemporaryIsStored(string shape)
    {
        var made = Fresh(LendingConventionTests.Type(shape));
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(made, "held", "owed");

        Assert.Matches(@"^return MistOwnership\.Lent\(ref held, new \w+\(\), ref owed\)\.Add\(7\);$", Emit(Add(made, Seven)));
    }

    [Theory]
    [InlineData("linear type parameter")]
    [InlineData("linear struct")]
    public void AMemberOfATemporaryRunsWhereTheTemporaryIsStoredAfterAnArgumentAwaits(string shape)
    {
        var made = Fresh(LendingConventionTests.Type(shape));
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(made, "held", "owed");

        Assert.Matches(@"(?s)held = new \w+\(\).*int (\w+) = await pending;\s*return held\.Add\(\1\);$", Emit(Add(made, Drop(f.Local("pending", f.ValueTaskOf(f.Int32))))));
    }

    [Theory]
    [InlineData("linear struct", "[7]")]
    [InlineData("linear struct", ".Up")]
    [InlineData("owned struct", "[7]")]
    [InlineData("owned struct", ".Up")]
    public void AnAccessorThatMayWriteRunsOnTheSelectedLocal(string shape, string accessor)
    {
        var selected = Selected(LendingConventionTests.Type(shape), out var lent);

        Assert.EndsWith($"{lent}{accessor};", Emit(Access(selected, accessor, default)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[7]")]
    [InlineData(".Up")]
    public void AReadonlyAccessorReadsTheSelectionByValue(string accessor)
    {
        var selected = Selected(LendingConventionTests.Type("owned struct"), out _);

        Assert.DoesNotContain("ref first", Emit(Access(selected, accessor, new MemberModifiers { IsReadonly = true })), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("linear struct")]
    [InlineData("owned struct")]
    public void ACallThatRunsAheadLeavesTheMemberOnTheSelectedLocal(string shape)
    {
        var selected = Selected(LendingConventionTests.Type(shape), out _);

        var emitted = Emit(Add(selected, f.Call(f.Pair, f.New(1), Seven)));

        Assert.Matches(@"^scoped ref \w+ (__e\d+) = ref .*ref first\b.*ref second\b.*;\nSink\.Pair\(.*\);\nreturn \(?\1\)?\.Add\(", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMemberOfAFieldRunsInsideTheSelectedLocal(bool runsAhead)
    {
        var emitted = Emit(Add(FieldOf(Selected(LendingConventionTests.Type("linear struct"), out _)), runsAhead ? f.Call(f.Pair, f.New(1), Seven) : Seven));

        Assert.Matches(runsAhead
            ? @"^scoped ref \w+ (__e\d+) = ref .*ref first\b.*ref second\b.*\)\.In;\nSink\.Pair\(.*\);\nreturn \(?\1\)?\.Add\("
            : @"^return .*ref first\b.*ref second\b.*\)\.In\)?\.Add\(", emitted);
    }

    [Theory]
    [InlineData("linear struct", "[]", true)]
    [InlineData("linear struct", ".Add", true)]
    [InlineData("linear struct", "[]", false)]
    [InlineData("owned struct", "[]", false)]
    public void AMemberWhoseArgumentAwaitsRunsOnTheLocalSelectedBeforeIt(string shape, string member, bool ofField)
    {
        var selected = Selected(LendingConventionTests.Type(shape), out _);
        var receiver = ofField ? FieldOf(selected) : selected;
        var argument = Drop(f.Local("pending", f.ValueTaskOf(f.Int32)));

        var emitted = Emit(member == ".Add" ? Add(receiver, argument) : Access(receiver, member, default, argument));

        var called = (ofField ? @"\.In\)*" : "") + (member == ".Add" ? @"\.Add\(\2\)" : @"\[\2\]");
        Assert.Matches($@"(?s)^int (\w+) = 0;.*\1 = 1;.*int (\w+) = await pending;\s*return \(+\1 == 0 \? ref first : ref second\)+{called};$", emitted);
    }

    [Theory]
    [InlineData("linear struct")]
    [InlineData("owned struct")]
    public void AnAwaitThatChoosesTheReceiverLeavesTheMemberOnTheSelectedLocal(string shape)
    {
        var type = LendingConventionTests.Type(shape);
        var chosen = Drop(f.Local("pending", f.ValueTaskOf(f.Int32)));
        var selected = new SwitchExpression(HandBuiltModel.Node(), chosen,
            [Arm(Ref(f.Local("first", type, OwnershipKind.Owned)), f.Condition()), Arm(Ref(f.Local("second", type, OwnershipKind.Owned)), null)], type);

        Assert.Matches(@"(?s)await pending.*ref first\b.*ref second\b.*\.Add\(7\);$", Emit(Add(selected, Seven)));
    }

    private LiteralExpression Seven => HandBuiltModel.Literal(f.Int32, 7L);

    private Expression Selected(IMistType type, out string lent)
    {
        lent = "(flag is var __e1 && __e1 is var _ && flag ? ref first : ref (__e1 is var _ ? ref second : ref MistOwnership.NoMatchingLocation<" + type.Name + ">())))";
        return f.Selected("switch", Ref(f.Local("first", type, OwnershipKind.Owned)), Ref(f.Local("second", type, OwnershipKind.Owned)));
    }

    private static MemberAccessExpression FieldOf(Expression selected)
    {
        var owner = (StructType)selected.Type;
        var field = new Field("In", LendingConventionTests.Type("linear struct"), OwnershipKind.Unrestricted, default) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return new MemberAccessExpression(HandBuiltModel.Node(), selected, field.Name, field.Type, member: new FieldResult(field, owner, []));
    }

    private SwitchArm Arm(Expression result, Expression? guard)
    {
        return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), guard, result);
    }

    private InvocationExpression Add(Expression receiver, Expression argument)
    {
        var add = new Method("Add", f.Int32, [new Parameter("n", argument.Type)], default) { DeclaringType = receiver.Type as MemberType };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, add.Name, f.Int32);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [argument], f.Int32, add, [argument.Type]);
    }

    private Expression Access(Expression receiver, string accessor, MemberModifiers modifiers, Expression? argument = null)
    {
        var owner = (MemberType)receiver.Type;
        if(accessor == ".Up")
        {
            var property = new Property("Up", f.Int32, modifiers) { DeclaringType = owner };
            return new MemberAccessExpression(HandBuiltModel.Node(), receiver, property.Name, f.Int32, member: new PropertyResult(property, owner, []));
        }

        return new IndexExpression(HandBuiltModel.Node(), receiver, argument ?? Seven, f.Int32)
        {
            Indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], modifiers) { DeclaringType = owner },
        };
    }

    private static string Emit(Expression value)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(value, "return ", writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n").Trim();
    }
}