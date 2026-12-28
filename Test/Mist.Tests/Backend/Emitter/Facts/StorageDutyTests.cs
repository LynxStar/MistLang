using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Facts;

[Trait("Tier", "2")]
public sealed class StorageDutyTests
{
    [Fact]
    public void StoringTheSetterInputTransfersItsDutyAndReplacesTheBackingValue()
    {
        var token = HandBuiltModel.Class("Token");
        token.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var type = new UnionType([token, new HandBuiltModel().Type("Void")]);
        var property = new Property("Item", type, default);
        var value = new LocalVariable("value", type);
        var input = new Parameter("value", type);
        var read = new LocalReferenceExpression(HandBuiltModel.Node(), value);
        var field = new BackingFieldReferenceExpression(HandBuiltModel.Node(), property);
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), field, read, type);
        var body = HandBuiltModel.Block(new ExpressionStatement(assignment));
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>());

        ProgramFacts.SetterStorage(plan, body, property, value, input, TypeSubstitution.Empty);

        Assert.True(plan.Replaces(assignment, out _));
        Assert.Equal(ConstructionFact.Constructed, plan.ConstructionBefore(assignment));
        var transfer = Assert.Single(plan.MarksAfter(read));
        Assert.Same(input, transfer.Owner);
        Assert.False(transfer.Owned);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyAnEffectiveInitializerOrdersTheImpliedStaticDefault(bool replaced)
    {
        var owner = HandBuiltModel.Class("Owner");
        var reading = HandBuiltModel.Struct("Reading");
        owner.Assembly = reading.Assembly = new MistAssembly("Project", MistAssemblyKind.Self);
        var integer = new HandBuiltModel().Type("Int32");
        var modifiers = new MemberModifiers { IsStatic = true };
        var first = new Field("First", integer, default, modifiers) { DeclaringType = owner, Initializer = HandBuiltModel.Literal(integer, 6) };
        var limit = new Field("Limit", integer, default, modifiers)
        {
            DeclaringType = owner,
            Initializer = new FieldReferenceExpression(HandBuiltModel.Node(), first),
        };
        var item = new Field("Item", reading, default, modifiers) { DeclaringType = owner };
        var read = new FieldReferenceExpression(HandBuiltModel.Node(), limit);
        var field = new Field("N", integer, default, default) { DeclaringType = reading, Initializer = read };
        reading.FieldsList.Add(field);
        if(replaced)
        {
            reading.DefaultBlock = new DefaultBlock([new DefaultValueEntry("N", HandBuiltModel.Literal(integer, 9))], new DefaultBlockDeclarationNode());
        }

        owner.FieldsList.AddRange([first, item, limit]);

        var fields = MemberTable.Create(owner, owner, null, []).Fields;

        Assert.Equal(replaced ? [item, first, limit] : new[] { first, limit, item }, fields.Select(closed => closed.Declaration));
        Assert.All(fields, closed => Assert.NotNull(closed.Initializer));
        Assert.Same(read, field.Initializer);
    }

    [Fact]
    public void APropertyInitializerSuppliesTheBackingSlotsFirstValue()
    {
        var owner = HandBuiltModel.Class("Meter");
        var number = new HandBuiltModel().Type("Int32");
        var initial = HandBuiltModel.Literal(number, 42);
        var property = new Property("Count", number, default)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
            Initializer = initial,
        };
        owner.PropertiesList.Add(property);

        var storage = Assert.Single(MemberTable.Create(owner, owner, null, []).Fields);

        Assert.Equal(property.Name, storage.Declaration.Name);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(storage.Initializer!.Declaration.Body!.Statements));
        Assert.Same(initial, returned.Value);
    }
}