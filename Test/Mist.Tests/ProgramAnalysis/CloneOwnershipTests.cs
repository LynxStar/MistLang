using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class CloneOwnershipTests
{
    private static readonly MemberModifiers Pure = Public with { IsPure = true, IsReadonly = true };
    private readonly CloneFragments f = new();

    [Fact]
    public void AnOwnedReturnOfASlotCloneIsAdmitted()
    {
        var t = Parameter(TypeParameterConstraintKind.Owned);
        var source = Input("source", t, isRef: true, isReadonly: true);
        var fresh = Method(f.Probe, "Fresh", t, HandBuiltModel.Block(Return(Call(f.Slot, Ref(source), 37))), Public with { IsStatic = true, IsOwned = true }, source.Parameter!);

        Assert.Empty(f.Analyze(new OwnershipAnalyzer(), fresh));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Owned, ThisTier.Owned)]
    [InlineData(TypeParameterConstraintKind.Linear, ThisTier.Owned)]
    [InlineData(null, ThisTier.None)]
    public void ALocalHoldingASlotCloneIsOwnedOnlyThroughAnOwnedConstraint(TypeParameterConstraintKind? constraint, ThisTier expected)
    {
        var t = Parameter(constraint);
        var source = Input("source", t, isRef: true, isReadonly: true);
        var c = new LocalVariable("c", t) { InfersOwnership = true };
        var take = Method(f.Probe, "Take", f.Unit, HandBuiltModel.Block(), Public with { IsStatic = true }, Input("value", t, OwnershipKind.Owned).Parameter!);
        var body = HandBuiltModel.Block(Declare(c, Call(f.Slot, Ref(source), 0)), Run(Call(take, null, 0, Ref(c))));

        Assert.Equal(expected, LocalOwnership.For(body).Of(c));
    }

    [Theory]
    [InlineData("declared")]
    [InlineData("derived")]
    [InlineData("extension")]
    public void APureScopeOwnsAVerifiedCloneOfAnOrdinaryType(string clone)
    {
        Assert.Empty(WriteTheClone(clone));
    }

    [Theory]
    [InlineData(false, new string[0])]
    [InlineData(true, new[] { "MIST0139" })]
    public void APureScopeCallsASynthesizedCloneAsItWouldADeclaredOneWithItsBody(bool slotCloneUnmarked, string[] expected)
    {
        var engine = Class("Engine", owned: true);
        _ = Field(engine, "N", f.Int);
        if(slotCloneUnmarked)
        {
            var part = Class("Part", owned: true);
            _ = Field(part, "M", f.Int);
            part.MethodsList.Add(new Method("Clone", part, [], Public) { DeclaringType = part });
            _ = Field(engine, "P", part);
        }

        var copy = new Method("Clone", engine, [], Public with { IsReadonly = true, IsOwned = true }) { DeclaringType = engine, IsDerivedClone = true };
        engine.DerivedClone = copy;
        var x = new LocalVariable("x", engine);
        var c = new LocalVariable("c", engine);
        var read = Method(f.Probe, "Read", f.Int, HandBuiltModel.Block(Declare(x, New(engine)), Declare(c, Call(copy, Ref(x), 37)), Return(HandBuiltModel.Literal(f.Int, 0L))),
            Pure with { IsStatic = true });

        Assert.Equal(expected, f.Analyze(new PurityAnalyzer(), read).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("a tuple holding a part with an unmarked Clone", new[] { "MIST0139" })]
    [InlineData("a tuple of copyable values", new string[0])]
    [InlineData("an optional of the type itself", new string[0])]
    public void ASynthesizedCloneKeepsWhatTheCloneOfEachValueItsSlotsHoldKeeps(string held, string[] expected)
    {
        var engine = Class("Engine", owned: true);
        _ = Field(engine, "N", f.Int);
        var part = Class("Part", owned: true);
        _ = Field(part, "M", f.Int);
        part.MethodsList.Add(new Method("Clone", part, [], Public) { DeclaringType = part });
        _ = Field(engine, "P", held switch
        {
            "a tuple holding a part with an unmarked Clone" => new TupleType([part, f.Int]),
            "a tuple of copyable values" => new TupleType([f.Int, f.Int]),
            _ => new UnionType([engine, f.Unit]),
        });

        var copy = new Method("Clone", engine, [], Public with { IsReadonly = true, IsOwned = true }) { DeclaringType = engine, IsDerivedClone = true };
        engine.DerivedClone = copy;
        var x = new LocalVariable("x", engine);
        var c = new LocalVariable("c", engine);
        var read = Method(f.Probe, "Read", f.Int, HandBuiltModel.Block(Declare(x, New(engine)), Declare(c, Call(copy, Ref(x), 37)), Return(HandBuiltModel.Literal(f.Int, 0L))),
            Pure with { IsStatic = true });

        Assert.Equal(expected, f.Analyze(new PurityAnalyzer(), read).Select(diagnostic => diagnostic.Number.Value));
    }

    private IReadOnlyList<Diagnostic> WriteTheClone(string clone)
    {
        var cache = new ClassType("Cache", "Probe", new Scope(null), null, null) { Modifiers = Public };
        cache.ConstructorsList.Add(new Constructor("Cache", cache, [], Pure) { DeclaringType = cache, Body = HandBuiltModel.Block() });
        var n = Field(cache, "N", f.Int);
        var copy = clone switch
        {
            "derived" => new Method("Clone", cache, [], Pure) { DeclaringType = cache, IsDerivedClone = true },
            "extension" => new Method("Clone", cache, [], Pure)
            {
                DeclaringBlock = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = cache },
                Body = HandBuiltModel.Block(Return(New(cache))),
            },
            _ => Method(cache, "Clone", cache, HandBuiltModel.Block(Return(New(cache))), Pure),
        };
        var x = new LocalVariable("x", cache);
        var c = new LocalVariable("c", cache);
        var write = Method(f.Probe, "Write", f.Int, HandBuiltModel.Block(
            Declare(x, New(cache)),
            Declare(c, Call(copy, Ref(x), 0)),
            Run(Assign(Get(Ref(c), n, 37), HandBuiltModel.Literal(f.Int, 1L))),
            Return(Get(Ref(c), n))), Pure with { IsStatic = true });
        return f.Analyze(new PurityAnalyzer(), write);
    }

    private TypeParameter Parameter(TypeParameterConstraintKind? constraint)
    {
        var t = new TypeParameter("T", 0, f.Probe.Scope, null);
        t.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(t)));

        if(constraint is { } kind)
        {
            t.ConstraintsList.Add(new KeywordConstraint(kind));
        }

        return t;
    }
}