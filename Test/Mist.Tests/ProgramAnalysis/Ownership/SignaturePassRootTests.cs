using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.SignatureFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class SignaturePassRootTests
{
    private readonly SignatureFragments s = new();
    private readonly UsesFragments u;
    private readonly ContextRead[] reading;
    private readonly ContextRead[] changing;

    public SignaturePassRootTests()
    {
        u = s.U;
        reading = [new ContextRead(s.N.Conn, Holder.Frozen)];
        changing = [new ContextRead(s.N.Conn, Holder.Borrowed)];
    }

    // The program's bodies list a chain argument as a root whose member is its constructor, as they list its block.
    [Fact]
    public void AChainArgumentIsARootOfItsConstructorAndNoBodyOfItsOwn()
    {
        var box = s.Owned("Box");
        var made = new Constructor("Box", box, [new Parameter("n", u.F.Int32)], DeclarationFragments.Public) { DeclaringType = box, Body = Block() };
        var argument = UsesFragments.Call(s.Fetch, null);
        var chaining = new Constructor("Box", box, [], DeclarationFragments.Public)
        {
            DeclaringType = box,
            Body = Block(),
            ChainKind = ConstructorChainKind.This,
            ChainedConstructor = made,
        };
        chaining.ChainArgumentsList.Add(argument);
        box.ConstructorsList.AddRange([made, chaining]);
        SourceRoot[] roots =
        [
            new(s.Fetch.Body!, u.Gauge, MistAssembly.Synthetic, s.Fetch),
            new(made.Body, box, MistAssembly.Synthetic, made),
            new(chaining.Body, box, MistAssembly.Synthetic, chaining),
            new(argument, box, MistAssembly.Synthetic, chaining),
        ];

        var pass = SignaturePass.Solve(new AnalysisScope([box], roots, [], []), u.F.Model.Interner, s.Clones(), _ => default);

        Assert.Equal([s.Fetch.Body!, made.Body, chaining.Body], pass.Final.Select(body => body.Root));
        Assert.Same(MemberSignature.Nothing, pass.Signatures.OfRoot(argument));
        Assert.Equal(reading, pass.Signatures.Of(chaining).Reads);
    }

    [Fact]
    public void AnAbstractPropertysGetterAndSetterEachReadWhatTheAccessorOfTheSameKindThatFillsItReads()
    {
        var job = s.Typed(new AbstractType("IJob", "Probe", new Scope(null), null, null));
        var rate = s.Property(job, "Rate", getter: null, setter: "auto");
        var quiet = s.Typed(Class("Quiet"));
        quiet.BaseAbstractTypes.Add(job);
        _ = s.Property(quiet, "Rate", Block(Calls(s.Fetch)), Block(Calls(s.Bump)));

        var signatures = s.Solve().Signatures;

        Assert.Equal(reading, signatures.OfGetter(rate).Reads);
        Assert.Equal(changing, signatures.OfSetter(rate).Reads);
    }

    [Fact]
    public void ADerivedCloneOfAnOrdinaryTypeHasNoLevelWhereOneOfAnOwnedTypeNeedsReadonlyRef()
    {
        var plain = s.Typed(Class("Plain"));
        plain.DerivedClone = new Method("Clone", plain, [], default) { DeclaringType = plain, IsDerivedClone = true };
        u.Gauge.DerivedClone = new Method("Clone", u.Gauge, [], default) { DeclaringType = u.Gauge, IsDerivedClone = true };

        var signatures = s.Solve().Signatures;

        Assert.Equal((ThisTier.None, true), (signatures.Of(plain.DerivedClone).Level, signatures.Of(plain.DerivedClone).ReturnsFresh));
        Assert.Equal(ThisTier.ReadonlyRef, signatures.Of(u.Gauge.DerivedClone).Level);
    }
}