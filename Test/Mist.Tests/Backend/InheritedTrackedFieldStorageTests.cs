using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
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

[Trait("Tier", "2")]
public sealed class InheritedTrackedFieldStorageTests
{
    private const string Storage = "System.Runtime.CompilerServices.Unsafe.AsRef(in this.Slot)";

    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public void AnInheritedConstructorRecordsATrackedValueInReadonlyStorage(bool leafIsReadonly, bool fieldIsReadonly, bool throughThis)
    {
        var field = Field(Relevant("Holder"), "Slot", Relevant("Counted"), fieldIsReadonly);

        var emitted = EmittedLeaf(leafIsReadonly, field, Target(field, throughThis));

        Assert.Contains($"MistConstruction.Assign(MistConstruction.Locate(ref {Storage}, ref MistConstruction.State.Field(ref ", emitted);
        Assert.Contains($", {ConstructionLowering.FieldKey(field)})), MistConstruction.Read<Probe.Counted>(", emitted);
        Assert.DoesNotContain("MistExchange.Assign", emitted);
    }

    [Fact]
    public void AnInheritedConstructorRecordsATrackedValueInsideAReadonlyStructsStorage()
    {
        var inner = Field(Relevant("Middle"), "Inner", Relevant("Counted"));
        var field = Field(Relevant("Holder"), "Slot", inner.DeclaringType!);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Target(field, throughThis: true), inner.Name, inner.Type,
            member: new FieldResult(inner, inner.DeclaringType!, []));

        var emitted = EmittedLeaf(isReadonly: true, field, target);

        Assert.Contains($"(MistConstruction.Locate(ref {Storage}, ref MistConstruction.State.Field(ref ", emitted);
        Assert.Contains($", {ConstructionLowering.FieldKey(field)})), {ConstructionLowering.FieldKey(inner)}, static (ref Probe.Middle value) => ref value.Inner)", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInheritedConstructorReadsATrackedFieldThroughTheCopyItsStateIsReadWith(bool isReadonly)
    {
        var source = Field(Relevant("Holder"), "Source", Relevant("Counted"));
        var field = Field((StructType)source.DeclaringType!, "Slot", source.Type);

        var emitted = EmittedLeaf(isReadonly, field, Target(field, throughThis: true), Target(source, throughThis: true));

        Assert.Matches($@"MistConstruction\.ReadField\(.+, {ConstructionLowering.FieldKey(source)}, (__e\d+) => \1\.Source\)", emitted);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void OnlyAWritableStructDeclaresAnInitializerSetterForAnInheritedField(bool isReadonly, bool holdsStruct)
    {
        var field = Field(Relevant("Holder"), "Slot", holdsStruct ? Relevant("Counted") : f.Shared);

        var emitted = EmittedLeaf(isReadonly, field, Target(field, throughThis: true), holdsStruct ? null : f.New(1, f.Shared));

        Assert.Equal(!isReadonly, emitted.Contains($"{ConstructionLowering.FieldName(field)}ǀinit", StringComparison.Ordinal));
    }

    private static string EmittedLeaf(bool isReadonly, Field field, Expression target, Expression? value = null)
    {
        var holder = (StructType)field.DeclaringType!;
        var node = HandBuiltModel.Node();
        holder.ConstructorsList.Add(new Constructor(holder.Name, holder, [], DeclarationFragments.Public)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(Run(new AssignmentExpression(node, target, value ?? new DefaultExpression(node, target.Type), target.Type))),
        });
        var leaf = Relevant("Leaf", isReadonly);
        leaf.BaseType = holder;
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        TypeEmitter.EmitTypeBody(leaf, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static Expression Target(Field field, bool throughThis)
    {
        var node = HandBuiltModel.Node();
        var holder = field.DeclaringType!;
        return throughThis
            ? new MemberAccessExpression(node, new ThisExpression(node, holder), field.Name, field.Type, member: new FieldResult(field, holder, []))
            : new FieldReferenceExpression(node, field);
    }

    private static Field Field(StructType owner, string name, IMistType type, bool isReadonly = false)
    {
        var field = new Field(name, type, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsReadonly = isReadonly }) { DeclaringType = owner };
        owner.FieldsList.Add(field);
        return field;
    }

    private static StructType Relevant(string name, bool isReadonly = false)
    {
        var type = HandBuiltModel.Struct(name);
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, IsReadonly = isReadonly };
        type.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        type.MethodsList.Add(new Method("Drop", HandBuiltModel.Class("Void"), [], default) { DeclaringType = type });
        return type;
    }
}