using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CloneCallDecisionTests
{
    private readonly CloneFragments f = new();

    [Fact]
    public void TheIClonableSlotIsTrustedAndIsTheSlot()
    {
        Assert.True(CloneCalls.IsSlot(f.Slot));
        Assert.True(CloneCalls.IsTrusted(f.Slot));
    }

    [Fact]
    public void ADerivedCloneIsTrustedButIsNotTheSlot()
    {
        var point = Class("Point");
        var derived = new Method("Clone", point, [], Public) { DeclaringType = point, IsDerivedClone = true };

        Assert.True(CloneCalls.IsTrusted(derived));
        Assert.False(CloneCalls.IsSlot(derived));
    }

    [Fact]
    public void AnOrdinaryTypesCloneWithABodyIsTrustedBecauseItIsVerified()
    {
        var cache = Class("Cache");

        Assert.True(CloneCalls.IsTrusted(Clone(cache, Return(New(cache)))));
    }

    [Fact]
    public void AnExtensionBlockCloneOfAnOrdinaryTypeIsTrustedBecauseItIsVerified()
    {
        var cache = Class("Cache");

        Assert.True(CloneCalls.IsTrusted(ExtensionClone(cache, HandBuiltModel.Block(Return(New(cache))))));
    }

    [Theory]
    [InlineData("bodiless")]
    [InlineData("owned-type")]
    [InlineData("linear-type")]
    [InlineData("subclass-of-an-owned-type")]
    [InlineData("clr-projected")]
    [InlineData("async")]
    [InlineData("static")]
    [InlineData("parameterised")]
    [InlineData("misnamed")]
    [InlineData("extension-block-of-an-owned-type")]
    [InlineData("extension-block-with-no-receiver")]
    public void ACloneNothingVerifiesIsNotTrusted(string shape)
    {
        var cache = Class("Cache");
        var body = HandBuiltModel.Block(Return(New(cache)));
        var method = shape switch
        {
            "bodiless" => Method(cache, "Clone", cache, null),
            "owned-type" => Clone(Class("Engine", owned: true), Return(New(cache))),
            "linear-type" => Clone(Class("Ticket", discipline: SubstructuralDiscipline.Linear), Return(New(cache))),
            "subclass-of-an-owned-type" => Clone(Subclass(Class("Engine", owned: true)), Return(New(cache))),
            "clr-projected" => Method(cache, "Clone", cache, body, Public with { IsClrProjected = true }),
            "async" => Method(cache, "Clone", cache, body, Public with { IsAsync = true }),
            "static" => Method(cache, "Clone", cache, body, Public with { IsStatic = true }),
            "parameterised" => Method(cache, "Clone", cache, body, null, new Parameter("depth", f.Int)),
            "misnamed" => Method(cache, "Copy", cache, body),
            "extension-block-of-an-owned-type" => ExtensionClone(Class("Engine", owned: true), body),
            _ => ExtensionClone(null, body),
        };

        Assert.False(CloneCalls.IsTrusted(method));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, false)]
    public void AWrittenCloneIsVerifiedExactlyWhereItsPublishedSignatureSaysEveryReturnIsFresh(bool? returnsFresh, bool verified)
    {
        var cache = Class("Cache");
        var clone = Clone(cache, Return(New(cache)));

        Assert.Equal(verified, CloneCalls.IsVerified(clone, returnsFresh is { } fresh ? Published(clone, fresh) : null));
    }

    [Fact]
    public void ADerivedCloneIsVerifiedWithNothingPublished()
    {
        var point = Class("Point");
        var derived = new Method("Clone", point, [], Public) { DeclaringType = point, IsDerivedClone = true };

        Assert.True(CloneCalls.IsVerified(derived, null));
    }

    [Fact]
    public void NeitherTheIClonableSlotNorAnOwnedTypesCloneIsVerifiedByAFreshSignature()
    {
        var engine = Class("Engine", owned: true);
        var owned = Method(engine, "Clone", engine, HandBuiltModel.Block(Return(New(engine))), Public with { IsOwned = true });

        Assert.False(CloneCalls.IsVerified(f.Slot, Published(f.Slot, true)));
        Assert.False(CloneCalls.IsVerified(owned, Published(owned, true)));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Owned, true)]
    [InlineData(TypeParameterConstraintKind.Linear, true)]
    [InlineData(TypeParameterConstraintKind.Affine, true)]
    [InlineData(null, false)]
    public void ASlotCallThroughAParameterYieldsOwnedOnlyWhenTheParameterIsConstrainedOwned(TypeParameterConstraintKind? constraint, bool owned)
    {
        var t = new TypeParameter("T", 0, f.Probe.Scope, null);
        t.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(t)));

        if(constraint is { } kind)
        {
            t.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        Assert.Equal(owned, CloneCalls.YieldsOwned(Call(f.Slot, Ref(new LocalVariable("source", t)), 0)));
    }

    [Fact]
    public void ACloneOnAConcreteReceiverOrANonSlotCloneIsLeftToItsSignature()
    {
        var engine = Class("Engine", owned: true);
        var own = Method(engine, "Clone", engine, HandBuiltModel.Block(Return(New(engine))), Public with { IsOwned = true });
        var t = new TypeParameter("T", 0, f.Probe.Scope, null);
        t.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));

        Assert.False(CloneCalls.YieldsOwned(Call(f.Slot, Ref(new LocalVariable("engine", engine)), 0)));
        Assert.False(CloneCalls.YieldsOwned(Call(own, Ref(new LocalVariable("source", t)), 0)));
    }

    private static Signatures Published(Method member, bool returnsFresh)
    {
        return new Signatures(
            new Dictionary<object, MemberSignature> { [member] = MemberSignature.Nothing with { ReturnsFresh = returnsFresh } },
            new Dictionary<object, MemberSignature>(),
            new Dictionary<object, MemberSignature>());
    }

    private static Method ExtensionClone(ClassType? receiver, Block body)
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = receiver };
        return new Method("Clone", receiver ?? Class("Cache"), [], Public) { DeclaringBlock = block, Body = body };
    }

    private static ClassType Subclass(ClassType parent)
    {
        var child = Class("Turbo");
        child.BaseType = parent;
        return child;
    }
}