using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

public sealed class InheritedDropConstructionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    [Trait("Tier", "1")]
    public void AnInheritedDeclaredDropAcceptsTheConstructionStateOfEachDerivedStruct()
    {
        var (ancestor, derived, _, _) = Hierarchy();
        var leaf = HandBuiltModel.Struct("Leaf");
        leaf.Modifiers = derived.Modifiers;
        leaf.BaseType = derived;

        Assert.True(ConstructionLowering.TracksDeclaredDrop(ancestor));
        Assert.True(ConstructionLowering.TracksDeclaredDrop(derived));
        Assert.True(ConstructionLowering.TracksDeclaredDrop(leaf));
        Assert.False(ConstructionLowering.TracksDeclaredDrop(f.Box));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    public void AnAbsorbedConstructorRecordsOnlyTheBaseStorageItInitializes(bool field, bool property, bool declaredInitializer)
    {
        var (ancestor, derived, first, second) = Hierarchy();
        if(declaredInitializer)
        {
            first.Initializer = Fresh(first.Type);
        }

        var statements = new List<Statement>();
        if(field)
        {
            statements.Add(f.If(HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(),
                new FieldReferenceExpression(HandBuiltModel.Node(), first), Fresh(first.Type), first.Type)))));
        }

        if(property)
        {
            statements.Add(f.If(HandBuiltModel.Block(Run(new AssignmentExpression(HandBuiltModel.Node(),
                new PropertyReferenceExpression(HandBuiltModel.Node(), second), Fresh(second.Type), second.Type)))));
        }

        var target = Constructor(ancestor, HandBuiltModel.Block([.. statements]));
        var outer = Constructor(derived, HandBuiltModel.Block(), ConstructorChainKind.Base);
        outer.ChainedConstructor = target;
        var names = new Dictionary<StructType, string> { [ancestor] = "InitAncestor" };
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        using var construction = ConstructionLowering.Enter();
        BodyEmitter.ResetTemporaries();
        ConstructorEmitter.Emit(outer, derived, writer, diagnostics, names);
        var caller = writer.ToString();
        writer = new CSharpWriter();
        var emitted = false;
        StructInitEmitter.EmitFor(new AbsorbedAncestor(ancestor, ancestor), names, writer, diagnostics, ref emitted, derived);
        var initializer = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("= MistConstruction.State.NewValue();", caller);
        Assert.Equal(declaredInitializer, caller.Contains("\"Probe.Ancestor.First\"", StringComparison.Ordinal));
        Assert.Matches(@"InitAncestor\(MistConstruction.Begin\(out var __e\d+\).WithReceiver\(MistConstruction.State.Share\(ref __e\d+\)\)\)", caller);
        Assert.Contains("= ǀconstructionCall.Receiver;", initializer);
        Assert.Contains("ǀconstructionCall.Returned(", initializer);
        Assert.Equal(field, initializer.Contains("\"Probe.Ancestor.First\"", StringComparison.Ordinal));
        Assert.Equal(property, initializer.Contains("\"property.Second\"", StringComparison.Ordinal));
        Assert.Equal((field ? 1 : 0) + (property ? 1 : 0), initializer.Split("if (flag)").Length - 1);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACopiedDropGuardsBaseAndDerivedSlotsWithTheSuppliedConstructionState()
    {
        var (ancestor, derived, first, _) = Hierarchy();
        derived.FieldsList.Add(new Field("Third", first.Type, OwnershipKind.Unrestricted, default) { DeclaringType = derived });
        using var construction = ConstructionLowering.Enter();
        BodyEmitter.ResetTemporaries();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        MethodEmitter.Emit(ancestor.MethodsList[0], false, writer, diagnostics, derived);
        var emitted = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("ǀconstruction_Drop(MistConstruction.State state)", emitted);
        Assert.Contains(".WithReceiver(state)", emitted);
        Assert.Matches(@"if \((__e\d+).Field\(""Probe.Ancestor.First""\)\) \{ this.First.ǀconstruction_Drop\(\1.Field\(""Probe.Ancestor.First""\)\); \}", emitted);
        Assert.Matches(@"if \((__e\d+).Field\(""Probe.Derived.Third""\)\) \{ this.Third.ǀconstruction_Drop\(\1.Field\(""Probe.Derived.Third""\)\); \}", emitted);
        Assert.Matches(@"if \((__e\d+).Field\(""Probe.Ancestor.property.Second""\)\) \{ this.Second.ǀconstruction_Drop\(\1.Field\(""Probe.Ancestor.property.Second""\)\); \}", emitted);
        Assert.Contains(".ǀconstruction_Drop(state)", DropInsertion.EndChain("value", derived, false, "state"));
    }

    private (StructType Ancestor, StructType Derived, Field First, Property Second) Hierarchy()
    {
        var resource = HandBuiltModel.Struct("Resource");
        var relevant = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant };
        resource.Modifiers = relevant;
        resource.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = resource, Body = HandBuiltModel.Block() });
        var ancestor = HandBuiltModel.Struct("Ancestor");
        ancestor.Modifiers = relevant;
        var first = new Field("First", resource, OwnershipKind.Unrestricted, default) { DeclaringType = ancestor };
        var second = new Property("Second", resource, default)
        {
            DeclaringType = ancestor,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        ancestor.FieldsList.Add(first);
        ancestor.PropertiesList.Add(second);
        ancestor.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = ancestor, Body = HandBuiltModel.Block() });
        var derived = HandBuiltModel.Struct("Derived");
        derived.Modifiers = relevant;
        derived.BaseType = ancestor;
        f.AddSourceTypes(resource, ancestor, derived);
        return (ancestor, derived, first, second);
    }

    private static Constructor Constructor(StructType owner, Block body, ConstructorChainKind chain = ConstructorChainKind.None)
    {
        var constructor = new Constructor(owner.Name, owner, [], default) { DeclaringType = owner, Body = body, ChainKind = chain };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }
}