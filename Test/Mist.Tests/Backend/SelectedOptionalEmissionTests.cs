using System.Text.RegularExpressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A selection of an optional linear struct lends the struct itself where a leaf stores one, so the binding and the parameter
/// it is lent to name the leaf's own storage (ownership-v3 Requirements 7.2 and 10.1).
/// </summary>
[Trait("Tier", "2")]
public sealed class SelectedOptionalEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly IMistType type;
    private readonly LocalVariable source;

    public SelectedOptionalEmissionTests()
    {
        type = f.DisciplinedValue("struct", SubstructuralDiscipline.Linear);
        source = f.Local("source", type, OwnershipKind.Owned);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGuardedSelectionOnTheLeftOfACoalesceLendsTheLeafItChose(bool fresh)
    {
        var emitted = Emitted(Lending(new CoalesceExpression(HandBuiltModel.Node(), Yielded(fresh), Ref(source), type), type));

        Assert.Matches(@"new MistOptionalLoan<Value>\(ref (source|\(__e\d+ == 0 \? ref __e\d+ : ref source\))\)", emitted);
        Assert.Matches(@"(__e\d+)\.Value is not null \? (ref )?\1\b.* : .*source\)", emitted);
        Copied(emitted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APatternOverASelectionThatMixesTheStructAndItsOptionalBindsTheLeaf(bool guarded)
    {
        var bound = f.Local("bound", type, OwnershipKind.Borrowed);
        var optional = f.Optional(type);
        var scrutinee = guarded ? Yielded(fresh: true) : Selected(f.Call(Make(type)), Ref(source));
        var choice = new SwitchExpression(HandBuiltModel.Node(), scrutinee,
        [
            new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), type, bound), null, f.Call(Touch(type, f.Int32), Ref(bound))),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), optional, null), null, HandBuiltModel.Literal(f.Int32, 0L)),
        ], f.Int32);

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Declare(f.Local("picked", f.Int32), choice)));

        Assert.Matches(@"Sink\.Touch\(ref \(__e\d+ == 0 \? new MistOptionalLoan<Value>\(ref .*\.Member\)", emitted);
        Copied(emitted);
    }

    [Fact]
    public void ASelectionLentBeforeALaterAwaitIsLentTheLeafAfterIt()
    {
        var optional = f.Optional(type);
        var lent = new Method("Touch", f.Void, [Borrowed(optional), new Parameter("n", f.Int32)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
        var call = f.Call(lent, Selected(f.Call(Make(type)), Ref(source)), Drop(f.Local("pending", f.ValueTaskOf(f.Int32))));

        var emitted = Emitted(HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Run(call)));

        Assert.Matches(@"(?s)= await pending;\s+Sink\.Touch\(\(__e\d+ == 0 \? new MistOptionalLoan<Value>\(ref __e\d+\) : new MistOptionalLoan<Value>\(ref source\)\), ", emitted);
        Copied(emitted);
    }

    [Fact]
    public void ATemporaryLentAsAnOptionalIsLentWhereItsReleaseReadsIt()
    {
        var emitted = Emitted(Lending(Selected(f.Call(Make(type)), Ref(source)), f.Optional(type)));

        Assert.Matches(@"new MistOptionalLoan<Value>\(ref MistOwnership\.Lent\(ref __e\d+, Sink\.Make\(\), ref __e\d+\)\)", emitted);
        Copied(emitted);
    }

    private static void Copied(string emitted)
    {
        Assert.DoesNotContain("new Value?[] { __e", emitted, StringComparison.Ordinal);
        Assert.False(Regex.IsMatch(emitted, @"(= |\{ )source\b"), emitted);
    }

    private Expression Selected(Expression first, Expression second)
    {
        var optional = f.Optional(type);
        return new SwitchExpression(HandBuiltModel.Node(), f.Condition(), [arm(first, f.Condition()), arm(second, null)], optional);

        SwitchArm arm(Expression result, Expression? guard)
        {
            var converted = new ImplicitConversionExpression(HandBuiltModel.Node(), result, optional, []);
            return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Boolean, null), guard, converted);
        }
    }

    private SwitchExpression Yielded(bool fresh)
    {
        var bound = f.Local("bound", type, OwnershipKind.Borrowed);
        return new SwitchExpression(HandBuiltModel.Node(), fresh ? f.Selected("switch", f.Call(Make(type)), Ref(source)) : Ref(source),
        [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, bound), f.Condition(), Ref(bound)),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, f.Void)),
        ], f.Optional(type));
    }

    private Block Lending(Expression argument, IMistType parameter)
    {
        return HandBuiltModel.Block(Declare(source, f.Call(Make(type))), Run(f.Call(Touch(parameter, f.Void), argument)));
    }

    private Method Make(IMistType made)
    {
        return new Method("Make", made, [], new MemberModifiers { IsStatic = true, IsOwned = true }) { DeclaringType = f.Sink };
    }

    private Method Touch(IMistType parameter, IMistType returns)
    {
        return new Method("Touch", returns, [Borrowed(parameter)], new MemberModifiers { IsStatic = true }) { DeclaringType = f.Sink };
    }

    private static Parameter Borrowed(IMistType type)
    {
        return new Parameter("g", type, new ParameterModifier(IsReadonly: false, IsRef: false, OwnershipKind.Borrowed));
    }
}