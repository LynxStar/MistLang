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
public sealed class InheritedTrackedPropertyStorageTests
{
    private const string Storage = "ǀAbsorbedSlot(ref System.Runtime.CompilerServices.Unsafe.AsRef(in this))";

    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnInheritedConstructorReplacesATrackedValueInAReadonlyStructsStorage(bool isInit, bool throughThis)
    {
        var property = Inherited(Relevant("Counted"), new PropertyAccessor { IsAuto = true, IsInit = isInit });

        var emitted = EmittedLeaf(isReadonly: true, property, Write(property, throughThis));

        Assert.Contains($"MistConstruction.Assign(MistConstruction.Locate(ref {Storage}, ref MistConstruction.State.Field(ref ", emitted);
        Assert.Contains($", {ConstructionLowering.PropertyKey(property)})), MistConstruction.Read<Probe.Counted>(", emitted);
        Assert.Contains("Name = \"<Slot>k__BackingField\"", emitted);
        Assert.DoesNotContain("ǀstoreProperty_Slot = ", emitted);
        Assert.Matches(@"ǀstoreProperty_Slot\s*\{\s*init\s", emitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInheritedConstructorReleasesTheReferenceItReplacesInAReadonlyStructsStorage(bool tracksOwner)
    {
        var property = Inherited(f.Shared, new PropertyAccessor { IsAuto = true });
        if(!tracksOwner)
        {
            ((StructType)property.DeclaringType!).Modifiers = DeclarationFragments.Public;
        }

        var emitted = EmittedLeaf(isReadonly: true, property, Write(property, throughThis: true, value: f.New(1, f.Shared)));

        Assert.Matches(@"MistExchange\.Assign<Shared>\(ref ǀAbsorbedSlot\(.+\.Drop\(\);", emitted);
        Assert.DoesNotContain("ǀstoreProperty_Slot = ", emitted);
        Assert.Equal(tracksOwner, emitted.Contains("ǀstoreProperty_Slot", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnInheritedConstructorWritesAnOrdinaryPropertyOfATrackedReadonlyStructInItsStorage(bool getOnly)
    {
        var property = Inherited(f.Int32, getOnly ? null : new PropertyAccessor { IsAuto = true });

        var emitted = EmittedLeaf(isReadonly: true, property, Write(property, throughThis: true));

        Assert.Contains($"{Storage} = MistConstruction.Store(", emitted);
        Assert.DoesNotContain("this.Slot = MistConstruction.", emitted);
        Assert.DoesNotContain("ǀstoreProperty_Slot = ", emitted);
    }

    [Fact]
    public void AnInheritedConstructorFillsAnAbsentTrackedValueInAReadonlyStructsStorage()
    {
        var property = Inherited(f.Optional(Relevant("Counted")), new PropertyAccessor { IsAuto = true });

        var emitted = EmittedLeaf(isReadonly: true, property, Write(property, throughThis: true, isCoalescing: true));

        Assert.Matches(@"var (__e\d+) = MistConstruction\.Locate\(ref ǀAbsorbedSlot\([\s\S]+if \(\1\.Value is null\)[\s\S]+MistConstruction\.TakeInto\(__e\d+, \1, ", emitted);
        Assert.DoesNotContain("this.Slot = ", emitted.Split("private Leaf(")[0]);
    }

    [Fact]
    public void AnInheritedConstructorStillCallsTheSetterOfAMutableStruct()
    {
        var property = Inherited(Relevant("Counted"), new PropertyAccessor { IsAuto = true });

        var emitted = EmittedLeaf(isReadonly: false, property, Write(property, throughThis: true));

        Assert.Contains("this.ǀstoreProperty_Slot = MistConstruction.StoreProperty(", emitted);
        Assert.DoesNotContain("ǀAbsorbedSlot", emitted);
        Assert.Matches(@"ǀstoreProperty_Slot\s*\{\s*set\s", emitted);
    }

    private static string EmittedLeaf(bool isReadonly, Property property, AssignmentExpression store)
    {
        var holder = (StructType)property.DeclaringType!;
        holder.ConstructorsList.Add(new Constructor(holder.Name, holder, [], DeclarationFragments.Public)
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(Run(store)),
        });
        var leaf = Relevant("Leaf", isReadonly);
        leaf.BaseType = holder;
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        TypeEmitter.EmitTypeBody(leaf, new ConstraintClosureMap(), new VariadicUseRegistry(), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static AssignmentExpression Write(Property property, bool throughThis, bool isCoalescing = false, Expression? value = null)
    {
        var node = HandBuiltModel.Node();
        var holder = property.DeclaringType!;
        Expression target = throughThis
            ? new MemberAccessExpression(node, new ThisExpression(node, holder), property.Name, property.Type, member: new PropertyResult(property, holder, []))
            : new PropertyReferenceExpression(node, property);
        return new AssignmentExpression(node, target, value ?? new DefaultExpression(node, property.Type), property.Type, isCoalescing: isCoalescing);
    }

    private static Property Inherited(IMistType type, PropertyAccessor? setter)
    {
        var holder = Relevant("Holder");
        var property = new Property("Slot", type, DeclarationFragments.Public)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = setter,
        };
        holder.PropertiesList.Add(property);
        return property;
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