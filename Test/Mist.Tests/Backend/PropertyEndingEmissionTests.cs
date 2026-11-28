using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A store that overwrites a relevant value ends the old one once (ownership-v3 Requirement 19.1) where the location is an
/// automatic property's backing field of a relevant holder, a struct's unguarded, or the field of a generic class closed over
/// the relevant type, as it does for a field.
/// </summary>
[Trait("Tier", "2")]
public sealed class PropertyEndingEmissionTests
{
    private readonly LifetimeFragments f = new();
    private readonly ClassType keeper;

    public PropertyEndingEmissionTests()
    {
        keeper = f.Relevant("Keeper");
    }

    [Fact]
    public void AStoreThroughAnAutomaticSetterEndsTheValueItReplaces()
    {
        var note = Automatic("Note", f.Shared);

        var emitted = Emitted(HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), Through(note), f.New(2, f.Shared), f.Shared))));

        Assert.Contains("var __e1 = h.Note;", emitted, StringComparison.Ordinal);
        Assert.Contains("h.Note = __e2;", emitted, StringComparison.Ordinal);
        Assert.Contains("if (__e1 is not null) { __e1.Drop(); }", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AStoreThroughAStructTypedAutomaticSetterEndsTheValueItReplacesUnguarded()
    {
        var mark = f.RelevantStruct("Mark");
        var held = Automatic("Held", mark);

        var emitted = Emitted(HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), Through(held), f.New(2, mark), mark))));

        Assert.Contains("var __e1 = h.Held;", emitted, StringComparison.Ordinal);
        Assert.Contains("h.Held = __e2;", emitted, StringComparison.Ordinal);
        Assert.Contains("__e1.Drop();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("is not null", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInitializerEntryOfAnAutomaticPropertyEndsWhatTheConstructorStored()
    {
        var note = Automatic("Note", f.Shared);

        var emitted = Emitted(HandBuiltModel.Block(Declare(Made(), Built(note, f.New(5, f.Shared)))));

        Assert.Contains("MistOwnership.Initialized(new Keeper(), new Shared(5), static (ref Keeper", emitted, StringComparison.Ordinal);
        Assert.Contains(".Note = ", emitted, StringComparison.Ordinal);
        Assert.Contains(" is not null) { ", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInitializerEntryOfAStructTypedAutomaticPropertyEndsWhatTheConstructorStoredUnguarded()
    {
        var mark = f.RelevantStruct("Mark");
        var held = Automatic("Held", mark);

        var emitted = Emitted(HandBuiltModel.Block(Declare(Made(), Built(held, f.New(5, mark)))));

        Assert.Contains("MistOwnership.Initialized(new Keeper(), new Mark(5), static (ref Keeper", emitted, StringComparison.Ordinal);
        Assert.Contains(".Held = ", emitted, StringComparison.Ordinal);
        Assert.Contains(".Drop();", emitted, StringComparison.Ordinal);
        Assert.DoesNotContain("is not null", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInitializerEntryOfAGenericClassClosedOverARelevantTypeEndsWhatTheConstructorStored()
    {
        var box = HandBuiltModel.Class("Box<>");
        box.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Relevant));
        var value = new Field("V", item, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(value);
        var constructor = new Constructor("Box", box, [], default) { DeclaringType = box, Body = HandBuiltModel.Block() };
        box.ConstructorsList.Add(constructor);
        var closed = f.Model.Interner.GetOrCreateConstructedType(box, [f.Shared]);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "V", f.New(5, f.Shared), f.Shared, member: new FieldResult(value, closed, []));
        var made = new LocalVariable("b", closed);

        var emitted = Emitted(HandBuiltModel.Block(Declare(made, new NewExpression(HandBuiltModel.Node(), closed, [], constructor, [entry], []))));

        Assert.Contains("static (ref Probe.Box<Shared> __e", emitted, StringComparison.Ordinal);
        Assert.Contains("MistOwnership.Replaced(ref __e", emitted, StringComparison.Ordinal);
    }

    private Property Automatic(string name, IMistType type)
    {
        var property = new Property(name, type, default) { DeclaringType = keeper, Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true } };
        keeper.PropertiesList.Add(property);
        return property;
    }

    private MemberAccessExpression Through(Property property)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Ref(Made()), property.Name, property.Type, member: new PropertyResult(property, keeper, []));
    }

    private LocalVariable Made()
    {
        return new LocalVariable("h", keeper);
    }

    private NewExpression Built(Property property, Expression value)
    {
        keeper.ConstructorsList.Clear();
        var constructor = new Constructor("Keeper", keeper, [], default) { DeclaringType = keeper, Body = HandBuiltModel.Block() };
        keeper.ConstructorsList.Add(constructor);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), property.Name, value, property.Type, member: new PropertyResult(property, keeper, []));
        return new NewExpression(HandBuiltModel.Node(), keeper, [], constructor, [entry], []);
    }
}