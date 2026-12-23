using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class EmittedMentionsDeclarationTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType grow = HandBuiltModel.Class("Grow<>");
    private readonly ConstructedType growing;

    public EmittedMentionsDeclarationTests()
    {
        var parameter = new TypeParameter("T", 0, grow.Scope, grow);
        grow.TypeParametersList.Add(parameter);
        var node = Nested(new ClassType("Node", "Probe", grow.Scope, grow, null));
        _ = built.Model.RegisterType(grow);
        _ = built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]);
        _ = built.Interner.GetOrCreateConstructedType(grow, [built.Type("Int32")]);
        growing = built.Interner.GetOrCreateConstructedType(grow, [node]);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ATypesConstraint_IsWrittenUnlessTheTypeIsCopied(bool copied, bool reported)
    {
        var holder = Nested(new ClassType("In<>", "Probe", grow.Scope, grow, null));
        var parameter = Constrained(new TypeParameter("K", 0, holder.Scope, holder), growing);
        holder.TypeParametersList.Add(parameter);
        if(copied)
        {
            _ = built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]);
            _ = built.Interner.GetOrCreateConstructedType(holder, [built.Type("Int32")]);
        }

        AssertReported(reported);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AMethodsConstraint_IsWrittenUnlessTheMethodIsCopied(bool copied, bool reported)
    {
        var method = Declare(grow, "Go", built.Type("Int32"));
        var parameter = Constrained(new TypeParameter("K", 0, method.Scope, null) { DeclaringMethod = method }, growing);
        method.TypeParametersList.Add(parameter);
        if(copied)
        {
            _ = built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]);
            built.Model.GenericCalls.Record(method, [built.Type("Int32")]);
        }

        AssertReported(reported);
    }

    [Fact]
    public void ASlotsBound_IsWritten()
    {
        _ = Slot(Nested(Abstract("IIn", grow)), "Key", growing);

        AssertReported(expected: true);
    }

    [Theory]
    [InlineData("Key", true)]
    [InlineData("Next", false)]
    public void AnAlias_IsWrittenOnlyWhereItFillsASlot(string alias, bool reported)
    {
        var store = Abstract("IStore", null);
        _ = Slot(store, "Key", bound: null);
        _ = built.Model.RegisterType(store);
        var holder = Nested(new ClassType("In", "Probe", grow.Scope, grow, null));
        holder.BaseAbstractTypes.Add(store);
        holder.NestedTypes.Add(new TypeAlias(alias, "Probe", holder.Scope, holder, null!) { AliasedType = growing });

        AssertReported(reported);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AParameterizedSlotsBound_IsWrittenOnlyWhereASignatureAppliesTheSlot(bool applied)
    {
        var thing = Abstract("IThing<>", null);
        thing.TypeParametersList.Add(new TypeParameter("A", 0, thing.Scope, thing));
        _ = built.Model.RegisterType(thing);
        var holder = Nested(Abstract("IIn", grow));
        var slot = Slot(holder, "Key<>", built.Interner.GetOrCreateConstructedType(thing, [growing]));
        slot.TypeParametersList.Add(new TypeParameter("A", 0, slot.Scope, null));
        IMistType integer = built.Type("Int32");
        _ = Declare(holder, "Go", applied ? built.Interner.GetOrCreateConstructedType(slot, [integer]) : integer);

        AssertReported(applied);
    }

    private void AssertReported(bool expected)
    {
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);

        Assert.Equal(expected ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(error => error.Number));
    }

    private T Nested<T>(T type) where T : MemberType
    {
        grow.NestedTypes.Add(type);
        _ = built.Model.RegisterType(type);
        return type;
    }

    private static AbstractType Abstract(string name, MistType? declaring)
    {
        return new AbstractType(name, "Probe", declaring?.Scope ?? new Scope(null), declaring, null);
    }

    private static TypeSlot Slot(AbstractType owner, string name, IMistType? bound)
    {
        var slot = new TypeSlot(name, owner.TypeSlotsList.Count, owner.Scope, owner);
        owner.TypeSlotsList.Add(bound is null ? slot : Constrained(slot, bound));
        return slot;
    }

    private static T Constrained<T>(T parameter, IMistType bound) where T : TypeParameter
    {
        parameter.ConstraintsList.Add(new TypeConstraint(bound));
        return parameter;
    }

    private static Method Declare(MemberType owner, string name, IMistType returns)
    {
        var method = new Method(name, returns, [], new MemberModifiers()) { DeclaringType = owner, Scope = new Scope(owner.Scope) };
        owner.MethodsList.Add(method);
        return method;
    }
}