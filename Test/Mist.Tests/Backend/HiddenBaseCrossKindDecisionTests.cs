using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class HiddenBaseCrossKindDecisionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly ClassType declaringType = HandBuiltModel.Class("Base");
    private readonly ClassType intermediate;
    private readonly ClassType receiver;
    private readonly Method selected;

    public HiddenBaseCrossKindDecisionTests()
    {
        intermediate = HandBuiltModel.Class("Intermediate", declaringType);
        receiver = HandBuiltModel.Class("Derived", intermediate);
        selected = new Method("Read", HandBuiltModel.Class("Value"), [], Public) { DeclaringType = declaringType };
        declaringType.MethodsList.Add(selected);
    }

    [Fact]
    public void SameNamePropertyRequiresTheSelectedDeclaringType()
    {
        AddProperty("Read");

        Assert.Same(declaringType, HiddenBaseCall.ReceiverType(receiver, selected));
    }

    [Fact]
    public void SameNameFieldRequiresTheSelectedDeclaringType()
    {
        AddField("Read");

        Assert.Same(declaringType, HiddenBaseCall.ReceiverType(receiver, selected));
    }

    [Fact]
    public void DifferentlyNamedPropertyAndFieldRequireNoCast()
    {
        AddProperty("Count");
        AddField("Value");

        Assert.Null(HiddenBaseCall.ReceiverType(receiver, selected));
    }

    [Theory]
    [InlineData(false, Accessibility.Public, true)]
    [InlineData(true, Accessibility.Public, true)]
    [InlineData(false, Accessibility.Protected, false)]
    public void ASameNameOverloadHidesAPublicMemberOfAProjectedOrIntrinsicBase(bool intrinsic, Accessibility access, bool cast)
    {
        var (called, derived) = Foreign(intrinsic, access);

        Assert.Same(cast ? declaringType : null, HiddenBaseCall.ReceiverType(derived, called));
    }

    [Fact]
    public void AnInitializerElementNamesTheBaseItsAddWasBoundOn()
    {
        var (add, derived) = Foreign(intrinsic: true, Accessibility.Public);
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), null, new ThisExpression(HandBuiltModel.Node(), derived), null, add);
        var creation = new NewExpression(HandBuiltModel.Node(), derived, [], null, [entry], null);

        Assert.True(HiddenBaseCall.AddsThroughBase(creation));
        Assert.Equal("((Base)made)", HiddenBaseCall.AddTarget(creation, entry, "made"));
    }

    private (Method Called, ClassType Receiver) Foreign(bool intrinsic, Accessibility access)
    {
        var written = new MistAssembly("Written", MistAssemblyKind.Self);
        var derived = HandBuiltModel.Class("Written", declaringType);
        derived.Assembly = written;
        derived.MethodsList.Add(new Method("Add", selected.ReturnType, [], Public) { DeclaringType = derived });
        var called = new Method("Add", selected.ReturnType, [], Public with { Accessibility = access, IsIntrinsic = intrinsic, IsClrProjected = !intrinsic })
        {
            DeclaringType = declaringType,
        };
        declaringType.MethodsList.Add(called);
        return (called, derived);
    }

    private void AddProperty(string name)
    {
        intermediate.PropertiesList.Add(new Property(name, selected.ReturnType, Public)
        {
            DeclaringType = intermediate,
            Getter = new PropertyAccessor { IsAuto = true },
        });
    }

    private void AddField(string name)
    {
        intermediate.FieldsList.Add(new Field(name, selected.ReturnType, OwnershipKind.Unrestricted, Public)
        {
            DeclaringType = intermediate,
        });
    }
}