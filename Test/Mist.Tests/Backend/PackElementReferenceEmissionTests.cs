using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// Tier 2: C# gives no reference to a property, and an element of a pack is one under its own name.
[Trait("Tier", "2")]
public sealed class PackElementReferenceEmissionTests
{
    private readonly StructType number = HandBuiltModel.Struct("Number");
    private readonly StructType bag = HandBuiltModel.Struct("Bag");
    private readonly Dictionary<string, LocalReferenceExpression> locals = new(StringComparer.Ordinal);
    private readonly Field pack;

    public PackElementReferenceEmissionTests()
    {
        pack = new Field("Item", new TupleType([number, number]), default, default) { DeclaringType = bag };
        bag.FieldsList.Add(pack);
    }

    [Theory]
    [InlineData("swap")]
    [InlineData("replace")]
    [InlineData("take")]
    public void AnExchangeRefersToTheTupleThatStoresTheElement(string operation)
    {
        var other = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("other", number));

        Assert.Contains("ref a.Item.Item2", Emit(Exchange(operation, Through("a", 1), other)), StringComparison.Ordinal);
        Assert.Contains("ref this.Item.Item1", Emit(Exchange(operation, Named(0), other)), StringComparison.Ordinal);
    }

    [Fact]
    public void AnElementIsOneLocationHoweverItIsNamed()
    {
        var whole = Access(Local("a"), pack);
        var positional = Access(whole, ((TupleType)pack.Type).PositionalFields[0]);

        Assert.True(ExchangeDecision.SameLocation(Through("a", 0), positional));
        Assert.True(ExchangeDecision.SameLocation(Through("a", 0), Through("a", 0)));
        Assert.True(ExchangeDecision.SameLocation(Named(1), Named(1)));
        Assert.False(ExchangeDecision.SameLocation(Through("a", 1), positional));
        Assert.False(ExchangeDecision.SameLocation(Through("b", 0), Through("a", 0)));
        Assert.False(ExchangeDecision.SameLocation(Named(0), Named(1)));
    }

    private static Expression Exchange(string operation, Expression target, Expression other)
    {
        return operation == "swap" ? new SwapExpression(HandBuiltModel.Node(), target, other, target.Type)
            : new ReplaceExpression(HandBuiltModel.Node(), target, other, target.Type, isTake: operation == "take");
    }

    private LocalReferenceExpression Local(string name)
    {
        var local = new LocalVariable(name, bag);
        return locals.TryGetValue(name, out var known) ? known : locals[name] = new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }

    private MemberAccessExpression Through(string local, int index)
    {
        return Access(Local(local), Element(index));
    }

    private FieldReferenceExpression Named(int index)
    {
        return new FieldReferenceExpression(HandBuiltModel.Node(), Element(index));
    }

    private Field Element(int index)
    {
        return new Field($"Item{index + 1}", number, default, default) { StorageSource = pack, StorageElementIndex = index };
    }

    private static MemberAccessExpression Access(Expression receiver, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, receiver.Type, []));
    }

    private static string Emit(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }
}