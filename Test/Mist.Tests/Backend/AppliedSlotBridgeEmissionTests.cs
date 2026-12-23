using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

// abstract IUse<T> where T : IBoxer { T.Held<int> ... }, whose interface declares the bound however T is closed.
[Trait("Tier", "2")]
public sealed class AppliedSlotBridgeEmissionTests
{
    private static readonly MistAssembly Source = new("Probe", MistAssemblyKind.Self);

    private readonly HandBuiltModel built = new();
    private readonly AbstractType user;
    private readonly ClassType conformer = HandBuiltModel.Class("User");
    private readonly AssociatedType declared;
    private readonly ConstructedType crated;

    public AppliedSlotBridgeEmissionTests()
    {
        var value = Abstract("IValue");
        var boxer = Abstract("IBoxer");
        var slot = new TypeSlot("Held<>", 0, boxer.Scope, boxer);
        slot.TypeParametersList.Add(new TypeParameter("V", 0, slot.Scope, slot));
        slot.ConstraintsList.Add(new TypeConstraint(value));
        boxer.TypeSlotsList.Add(slot);

        user = Abstract("IUse<>");
        var receiver = new TypeParameter("T", 0, user.Scope, user);
        receiver.ConstraintsList.Add(new TypeConstraint(boxer));
        user.TypeParametersList.Add(receiver);
        declared = new AssociatedType(receiver, slot, boxer, [built.Type("Int32")]);

        var box = HandBuiltModel.Class("Box");
        box.Assembly = Source;
        box.BaseAbstractTypes.Add(boxer);
        var held = new ClassType("Held<>", "Probe", new Scope(box.Scope), box, null) { Assembly = Source };
        held.TypeParametersList.Add(new TypeParameter("V", 0, held.Scope, held));
        held.BaseAbstractTypes.Add(value);
        box.NestedTypes.Add(held);
        crated = new ConstructedType(held, [built.Type("Int32")]);
        conformer.Assembly = Source;
        conformer.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(user, [box]));
    }

    [Theory]
    [InlineData(false, "Probe.IValue")]
    [InlineData(true, "Probe.IValue?")]
    public void AResultTypedByAnotherConformersSlotIsBridgedAsTheBoundTheInterfaceDeclares(bool optional, string bound)
    {
        foreach(var (owner, type) in new (MemberType, IMistType)[] { (user, declared), (conformer, crated) })
        {
            var result = optional ? new UnionType([type, built.Type("Void")]) : type;
            _ = DeclarationFragments.Method(owner, "Make", result);
            owner.PropertiesList.Add(new Property("Last", result, DeclarationFragments.Public) { DeclaringType = owner, Getter = new PropertyAccessor() });
            owner.IndexersList.Add(new Indexer(result, [new Parameter("at", built.Type("Int32"))], DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Getter = new PropertyAccessor(),
            });
        }

        var (bridge, diagnostics) = Bridge();

        Assert.Equal(
            [
                $"{bound} Probe.IUse<Probe.Box>.Make() => this.Make();",
                $"{bound} Probe.IUse<Probe.Box>.Last => this.Last;",
                $"{bound} Probe.IUse<Probe.Box>.this[int at] => this[at];",
            ],
            bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void AnInterfaceEmittedForItsClosingDeclaresWhatTheMemberReturnsAndNeedsNoBridge()
    {
        _ = DeclarationFragments.Method(user, "Find", built.Interner.GetOrCreateUnionType([user.TypeParametersList[0], built.Type("Void")]));
        _ = DeclarationFragments.Method(user, "Make", declared);
        _ = DeclarationFragments.Method(user, "Take", built.Type("Int32"), new UnionType([declared, built.Type("Void")]));
        _ = DeclarationFragments.Method(conformer, "Make", crated);
        _ = DeclarationFragments.Method(conformer, "Take", built.Type("Int32"), new UnionType([crated, built.Type("Void")]));
        _ = built.Model.RegisterType(user);
        _ = built.Model.RegisterType(conformer);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        var (bridge, diagnostics) = Bridge();

        Assert.True(UnionSpecialization.Specializes(user));
        Assert.Empty(bridge);
        Assert.Empty(diagnostics.Admitted);
    }

    [Fact]
    public void AnOptionalOfAParameterizedSlotAloneLeavesTheInterfaceShared()
    {
        _ = DeclarationFragments.Method(user, "Make", built.Interner.GetOrCreateUnionType([declared, built.Type("Void")]));
        _ = built.Model.RegisterType(user);
        _ = built.Model.RegisterType(conformer);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.False(UnionSpecialization.Specializes(user));
    }

    [Fact]
    public void AnOptionalParameterTypedByAnotherConformersSlotIsRefusedAtTheAbstract()
    {
        _ = DeclarationFragments.Method(user, "Take", built.Type("Int32"), new UnionType([declared, built.Type("Void")]));
        _ = DeclarationFragments.Method(conformer, "Take", built.Type("Int32"), new UnionType([crated, built.Type("Void")]));

        var (bridge, diagnostics) = Bridge();

        Assert.Empty(bridge);
        Assert.Equal(BackendDiagnostics.ParameterizedTypeSlotInParameter.Number, Assert.Single(diagnostics.Admitted).Number);
    }

    private (string[] Bridge, DiagnosticBag Diagnostics) Bridge()
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        var emitted = false;

        SlotBridgeEmitter.Emit(conformer, writer, diagnostics, ref emitted);

        return (writer.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), diagnostics);
    }

    private static AbstractType Abstract(string name)
    {
        var declaration = new BodyTypeTypeDeclarationNode
        {
            Span = new Storm.Runtime.SourceSpan(7, 5),
            Origin = new ParsedOrigin(new SourceText("uses.mist", new string(' ', 20))),
        };
        return new AbstractType(name, "Probe", new Scope(null), null, declaration) { Assembly = Source };
    }
}