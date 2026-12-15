using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class FieldEffectLiftedReturnTests
{
    // Flow-sensitive refinement Requirement 3.6: a value the callee cannot reach is untouched. A
    // readonly callee handed a ref argument may write that argument, so field facts end, but it reaches
    // nothing else, so a by-ref parameter it is not handed keeps its facts. An impure function argument
    // may write anything.
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("declared-readonly-call-given-a-ref-argument", true, false)]
    [InlineData("declared-readonly-call-given-an-impure-function", true, true)]
    public void OnlyARefArgumentIsAWriteTheCalleeIsHanded(string form, bool writesFields, bool writesBeyondWhatItIsHanded)
    {
        var f = new FieldEffectFragments();
        var readonlyModifiers = new MemberModifiers { IsReadonly = true };
        var pick = new FunctionType([], f.H.Int, isPure: false);
        var call = form == "declared-readonly-call-given-a-ref-argument"
            ? f.Call(f.Method("Peek", null, readonlyModifiers, parameters: FieldEffectFragments.ByRef(f.H.Int)), HandBuiltRefinements.Local(f.H.Int, "slot"))
            : f.Call(f.Method("Peek", null, readonlyModifiers, parameters: new Parameter("pick", pick)), HandBuiltRefinements.Local(pick, "pick"));
        var effects = new FieldEffects();

        Assert.Equal((writesFields, writesBeyondWhatItIsHanded), (effects.MayWrite(call), effects.MayWriteUnhanded(call)));
    }

    // Requirement 3.6, "unless the callee declares that it does not write it": an initializer entry
    // runs the property's setter, and a setter declared readonly keeps field facts whatever its body.
    [Theory]
    [Trait("Tier", "1")]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AnInitializerEntryKeepsFieldFactsThroughADeclaredReadonlySetter(bool declaredReadonly, bool writes)
    {
        var f = new FieldEffectFragments();
        var setter = new PropertyAccessor
        {
            Body = HandBuiltModel.Block(Counted(f)),
            OwnModifiers = declaredReadonly ? new MemberModifiers { IsReadonly = true } : null,
        };
        var property = f.Property(null, setter);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), property.Name, f.H.Literal(1L), f.H.Int,
            member: new PropertyResult(property, f.Owner, []));

        Assert.Equal(writes, new FieldEffects().MayWrite(entry));
    }

    // Refinement-types Requirements 18.1 and 18.3: a member's lift is the union of what its returns
    // admit, and a built-in integral conversion preserves the value and is looked through. A user
    // conversion runs its own body, which may produce any value, so it lifts nothing.
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("built-in-widening", 0L, 100L)]
    [InlineData("user-conversion", null, null)]
    public void AGetterReturningAWidenedRefinedFieldLiftsTheFieldsRefinementOnlyThroughABuiltInConversion(string conversion, long? low, long? high)
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Gauge");
        var wide = h.Built.Type("Int64");
        var percentage = h.Between(h.Int, 0L, 100L, "Percentage");
        var percent = new Field("percent", percentage, default, new MemberModifiers()) { DeclaringType = owner };
        var converter = new CastOperator(wide, new Parameter("value", percentage), true, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        IReadOnlyList<ConversionFunction> chosen = conversion == "user-conversion" ? [new ConversionFunction(converter, percentage, wide)] : [];
        var getter = new PropertyAccessor
        {
            ExpressionBody = new ImplicitConversionExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), percent), wide, chosen),
        };
        var property = new Property("Wide", wide, new MemberModifiers()) { Getter = getter, DeclaringType = owner };

        Assert.Equal(low is { } from && high is { } to ? Admitted.Between(from, to) : null, new LiftedReturns().Of(property));
    }

    // Requirement 18.1: a use reads the lift of the member it names. Two getters sharing a name on
    // different types each lift their own expression-bodied return, through either form of read.
    [Fact]
    [Trait("Tier", "1")]
    public void EachPropertyReadLiftsTheReturnOfTheGetterItNames()
    {
        var h = new HandBuiltRefinements();
        var (three, threeOwner) = Counted(h, "Three", 3L);
        var (seven, sevenOwner) = Counted(h, "Seven", 7L);
        var (forty, fortyOwner) = Counted(h, "Forty", 40L);
        var lifted = new LiftedReturns();

        Assert.Equal(Admitted.Exactly(3), lifted.Of(new MemberAccessExpression(HandBuiltModel.Node(), new ThisExpression(HandBuiltModel.Node(), threeOwner),
            three.Name, three.Type, member: new PropertyResult(three, threeOwner, []))));
        Assert.Equal(Admitted.Exactly(7), lifted.Of(new PropertyReferenceExpression(HandBuiltModel.Node(), seven)));
        Assert.Equal(Admitted.Exactly(40), lifted.Of(new ExtensionPropertyAccessExpression(HandBuiltModel.Node(),
            HandBuiltRefinements.Local(fortyOwner), forty, "Extensions", forty.Type)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AnExtensionGetterWithABlockLiftsOnlyWhenEveryReturnSuppliesFacts(bool allConstant)
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Crock");
        var other = allConstant ? (Expression)h.Literal(40L) : HandBuiltRefinements.Local(h.Int);
        var body = HandBuiltModel.Block(new IfStatement(HandBuiltRefinements.Local(h.Bool),
            HandBuiltModel.Block(new ReturnStatement(h.Literal(17L), h.Int)),
            HandBuiltModel.Block(new ReturnStatement(other, h.Int))));
        var property = new Property("Age", h.Int, new MemberModifiers()) { Getter = new PropertyAccessor { Body = body } };
        var value = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner), property, "Extensions", property.Type);

        Assert.Equal(allConstant ? Admitted.Exactly(17).Or(Admitted.Exactly(40)) : null, new LiftedReturns().Of(value));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(17L, null)]
    [InlineData(40L, 40L)]
    public void AContradictoryGetterResultDoesNotLift(long returned, long? expected)
    {
        var h = new HandBuiltRefinements();
        var owner = HandBuiltModel.Class("Crock");
        var adult = h.Refine(h.Int, ComparisonKind.GreaterThanOrEqual, 18L, "AdultAge");
        var property = new Property("Age", adult, new MemberModifiers())
        {
            Getter = new PropertyAccessor { ExpressionBody = h.Literal(returned) },
        };
        var value = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(owner), property, "Extensions", adult);

        Assert.Equal(expected is { } exact ? Admitted.Exactly(exact) : null, new LiftedReturns().Of(value));
    }

    // Requirement 18.5: an async member lifts nothing, whether its use is a call or the member itself.
    // The same body on a member that is not async lifts its constant, so the refusal is the async one.
    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, null)]
    [InlineData(false, 5L)]
    public void AnAsyncMemberLiftsNothing(bool isAsync, long? produced)
    {
        var f = new FieldEffectFragments();
        var method = f.Method("Five", HandBuiltModel.Block(new ReturnStatement(f.H.Literal(5L), f.H.Int)), new MemberModifiers { IsAsync = isAsync });
        var expected = produced is { } value ? Admitted.Exactly(value) : null;

        Assert.Equal((expected, expected), (new LiftedReturns().Of(f.Call(method)), new LiftedReturns().Of(method)));
    }

    private static ExpressionStatement Counted(FieldEffectFragments f)
    {
        return HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), f.Count), f.H.Literal(2L)));
    }

    private static (Property Count, ClassType Owner) Counted(HandBuiltRefinements h, string ownerName, long returned)
    {
        var owner = HandBuiltModel.Class(ownerName);
        var count = new Property("Count", h.Int, new MemberModifiers())
        {
            Getter = new PropertyAccessor { ExpressionBody = h.Literal(returned) },
            DeclaringType = owner,
        };
        owner.PropertiesList.Add(count);
        return (count, owner);
    }
}