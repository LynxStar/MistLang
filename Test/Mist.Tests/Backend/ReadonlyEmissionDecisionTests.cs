// The emitter builds its own oracle-less instance of the analysis phase's readonly inference, which has to agree with
// the analysis.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "3")]
public sealed class ReadonlyEmissionDecisionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    [Fact]
    public void AStructMethodSettingAnAutoPropertyOnAFreshLocal_KeepsCSharpReadonly()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        var cell = HandBuiltModel.Class("Cell");
        var level = new Property("Level", integer, Public) { DeclaringType = cell, Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true } };
        cell.PropertiesList.Add(level);
        var vec = HandBuiltModel.Struct("Vec");
        var x = new Field("X", integer, OwnershipKind.Unrestricted, Public) { DeclaringType = vec };
        vec.FieldsList.Add(x);
        var setting = Peek(vec, "PeekProperty", level, x, sets: true);
        var reading = Peek(vec, "PeekField", level, x, sets: false);
        using var graphs = EmissionFlow.Enter(new FlowGraphs(model.Model));
        EmissionFlow.Graphs.PublishConstructors([cell, vec], []);
        var emission = ReadonlyEmission.For(vec);

        Assert.True(emission.OnMethod(reading));
        Assert.True(emission.OnMethod(setting));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AStructDropThatOwesAnAutomaticPropertyIsNotReadonly(bool owes, bool isReadonly)
    {
        var f = new LifetimeFragments();
        var keeper = HandBuiltModel.Struct("Keeper");
        keeper.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        keeper.PropertiesList.Add(new Property("Note", owes ? f.Shared : f.Int32, Public)
        {
            DeclaringType = keeper,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        });
        var drop = new Method("Drop", f.Void, [], Public with { IsReadonly = true }) { DeclaringType = keeper, Body = HandBuiltModel.Block(), DeclarationNode = HandBuiltModel.Node() };
        keeper.MethodsList.Add(drop);

        var derived = HandBuiltModel.Struct("Derived");
        derived.Modifiers = keeper.Modifiers;
        derived.BaseType = keeper;

        Assert.Equal(isReadonly, ReadonlyEmission.For(keeper).OnMethod(drop));
        Assert.Equal(isReadonly, ReadonlyEmission.For(derived).OnMethod(drop));
    }

    [Theory]
    [InlineData(ThisTier.ReadonlyRef, false, true)]
    [InlineData(ThisTier.Borrowed, false, false)]
    [InlineData(ThisTier.Borrowed, true, true)]
    public void AMemberThatBorrowsThisIsReadonlyOnlyWhereItSaysSo(ThisTier level, bool written, bool isReadonly)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var modifiers = new MemberModifiers { IsReadonly = written };
        var body = HandBuiltModel.Block(LifetimeFragments.Return(HandBuiltModel.Literal(integer, 1)));
        var method = new Method("Read", integer, [], modifiers) { DeclaringType = gauge, Body = body };
        var property = new Property("Value", integer, modifiers) { DeclaringType = gauge, Getter = new PropertyAccessor { Body = body } };
        gauge.MethodsList.Add(method);
        gauge.PropertiesList.Add(property);
        var signature = MemberSignature.Nothing with { Level = level };
        using var signatures = StructReceivers.Enter(new Signatures(new Dictionary<object, MemberSignature> { [method] = signature },
            new Dictionary<object, MemberSignature> { [property] = signature }, new Dictionary<object, MemberSignature>()));

        Assert.Equal(isReadonly, ReadonlyEmission.For(gauge).OnMethod(method));
        Assert.Equal(isReadonly, ReadonlyEmission.For(gauge).OnProperty(property));
    }

    private static Method Peek(StructType owner, string name, Property level, Field x, bool sets)
    {
        var cell = level.DeclaringType!;
        var c = new LocalVariable("c", cell);
        var statements = new List<Statement> { new LocalDeclarationStatement(c, new NewExpression(HandBuiltModel.Node(), cell, [], null, [], null)) };

        if(sets)
        {
            statements.Add(new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), Access(c, level), HandBuiltModel.Literal(x.Type, 3L), x.Type)));
        }

        var sum = new BinaryExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), x), BinaryOperatorKind.Add, Access(c, level), x.Type);
        statements.Add(new ReturnStatement(sum, x.Type));
        var method = new Method(name, x.Type, [], Public) { DeclaringType = owner, Body = HandBuiltModel.Block([.. statements]) };
        owner.MethodsList.Add(method);
        return method;
    }

    private static MemberAccessExpression Access(LocalVariable receiver, Property property)
    {
        return new MemberAccessExpression(
            HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), receiver), property.Name, property.Type,
            member: new PropertyResult(property, receiver.Type, []));
    }
}