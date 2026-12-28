using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Facts;

[Trait("Tier", "2")]
public sealed class StorageDutyTests
{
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