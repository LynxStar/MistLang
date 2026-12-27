using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DefaultValuesTests
{
    [Fact]
    public void AClosedFieldGetsTheDefaultsOfItsOwnArgument()
    {
        var box = HandBuiltModel.Class("Box<>");
        var child = HandBuiltModel.Class("Child");
        box.Assembly = child.Assembly = new MistAssembly("Test", MistAssemblyKind.Self);
        var parameter = new TypeParameter("T", 0, new(null), box);
        box.TypeParametersList.Add(parameter);
        box.FieldsList.Add(new Field("Value", parameter, default, default));
        var text = new HandBuiltModel().Type("String");
        child.FieldsList.Add(new Field("Name", text, default, default));
        var entry = new DefaultValueEntry("Name", HandBuiltModel.Literal(text, "fresh"));
        child.DefaultBlock = new DefaultBlock([entry], new DefaultBlockDeclarationNode());
        child.ConstructorsList.Add(new Constructor("Child", child, [], default));

        var nested = Assert.Single(DefaultValues.Of(new ConstructedType(box, [child])).Fills);
        var inner = new ConstructedType(box, [text]);
        var outer = Assert.Single(DefaultValues.Of(new ConstructedType(box, [inner])).Fills);
        var other = Assert.Single(outer.Value!.Fills);

        Assert.Same(child, nested.Type);
        Assert.True(nested.Value!.BypassConstructor);
        Assert.Same(entry, Assert.Single(nested.Value.Fills).Entry);
        Assert.Equal(DefaultKind.Text, other.Value!.Kind);
    }

    [Fact]
    public void ArrayStampsIncludeTheEnumDefaultOfAClosedField()
    {
        var number = HandBuiltModel.Struct("Number");
        number.Assembly = MistAssembly.Ambient;
        var mode = HandBuiltModel.Enum("Mode", number);
        mode.MembersList.Add(new EnumMember("Active", false, null));
        mode.MembersList.Add(new EnumMember("Idle", true, null));
        var box = HandBuiltModel.Struct("Box<>");
        box.Assembly = new MistAssembly("Test", MistAssemblyKind.Self);
        var slot = new TypeParameter("T", 0, new(null), box);
        box.TypeParametersList.Add(slot);
        box.FieldsList.Add(new Field("Item", slot, default, default));

        var plan = DefaultValues.Of(new ConstructedType(box, [mode]), stamp: true);

        Assert.Equal(DefaultKind.Enumeration, Assert.Single(plan.Fills).Value!.Kind);
        Assert.Equal(DefaultKind.Zero, DefaultValues.Of(new ConstructedType(box, [number]), stamp: true).Kind);
    }

    [Fact]
    public void TupleStoragePreservesNonzeroElementDefaults()
    {
        var text = new HandBuiltModel().Type("String");
        var number = HandBuiltModel.Struct("Number");
        number.Assembly = MistAssembly.Ambient;

        var plan = DefaultValues.Of(new TupleType([number, text]));

        Assert.Equal(DefaultKind.Tuple, plan.Kind);
        Assert.Equal([DefaultKind.Zero, DefaultKind.Text], plan.Fills.Select(fill => fill.Value!.Kind));
    }

    [Fact]
    public void ABindingBuildsTheSelectedClosingWithTheNestedOverride()
    {
        var slot = HandBuiltModel.Class("Slot");
        var cell = HandBuiltModel.Class("Cell<>", slot);
        var holder = HandBuiltModel.Class("Holder");
        holder.Assembly = cell.Assembly = new MistAssembly("Test", MistAssemblyKind.Self);
        var argument = new TypeParameter("T", 0, cell.Scope, cell);
        cell.TypeParametersList.Add(argument);
        cell.FieldsList.Add(new Field("Value", argument, default, default));
        holder.FieldsList.Add(new Field("Item", slot, default, default));
        var text = new HandBuiltModel().Type("String");
        var selected = new ConstructedType(cell, [text]);
        var entry = new DefaultValueEntry("Value", HandBuiltModel.Literal(text, "chosen"));
        var binding = new DefaultBindingEntry("Item", selected, [entry], new DefaultTypeBindingDefaultFieldInitializerNode());
        holder.DefaultBlock = new DefaultBlock([binding], new DefaultBlockDeclarationNode());

        var item = Assert.Single(DefaultValues.Of(holder).Fills);

        Assert.Same(selected, item.Value!.Type);
        var fill = Assert.Single(item.Value.Fills);
        Assert.Same(text, fill.Type);
        Assert.Same(entry, fill.Entry);
    }
}