using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// A store that overwrites a relevant value ends the old one once (ownership-v3 Requirement 19.1) where the location is an
/// automatic property's backing field, or the field of a generic class closed over the relevant type, as it does for a field.
/// </summary>
[Trait("Tier", "2")]
public sealed class PropertyEndingEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void AStoreThroughAnAutomaticSetterEndsTheValueItReplaces()
    {
        var note = Note();
        var holder = new LocalVariable("h", f.Holder) { Ownership = OwnershipKind.Owned, Parameter = Tiered("h", f.Holder, OwnershipKind.Borrowed) };
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Ref(holder), "Note", f.Shared, member: new PropertyResult(note, f.Holder, []));

        var emitted = Emitted(HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(), target, f.New(2, f.Shared), f.Shared))));

        Assert.Contains("var __e1 = h.Note;", emitted, StringComparison.Ordinal);
        Assert.Contains("h.Note = __e2;", emitted, StringComparison.Ordinal);
        Assert.Contains("__e1.Drop();", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AnInitializerEntryOfAnAutomaticPropertyEndsWhatTheConstructorStored()
    {
        var note = Note();
        f.Holder.ConstructorsList.Clear();
        var constructor = new Constructor("Holder", f.Holder, [], default) { DeclaringType = f.Holder, Body = HandBuiltModel.Block() };
        f.Holder.ConstructorsList.Add(constructor);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Note", f.New(5, f.Shared), f.Shared, member: new PropertyResult(note, f.Holder, []));
        var made = new LocalVariable("h", f.Holder) { Ownership = OwnershipKind.Owned };

        var emitted = Emitted(HandBuiltModel.Block(Declare(made, new NewExpression(HandBuiltModel.Node(), f.Holder, [], constructor, [entry], []))));

        Assert.Contains("MistOwnership.Initialized(new Holder(), new Shared(5), static (ref Holder", emitted, StringComparison.Ordinal);
        Assert.Contains(".Note = ", emitted, StringComparison.Ordinal);
        Assert.Contains(" is not null) { ", emitted, StringComparison.Ordinal);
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
        var made = new LocalVariable("b", closed) { Ownership = OwnershipKind.Owned };

        var emitted = Emitted(HandBuiltModel.Block(Declare(made, new NewExpression(HandBuiltModel.Node(), closed, [], constructor, [entry], []))));

        Assert.Contains("static (ref Probe.Box<Shared> __e", emitted, StringComparison.Ordinal);
        Assert.Contains("MistOwnership.Replaced(ref __e", emitted, StringComparison.Ordinal);
    }

    private Property Note()
    {
        var note = new Property("Note", f.Shared, default) { DeclaringType = f.Holder, Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true } };
        f.Holder.PropertiesList.Add(note);
        return note;
    }
}