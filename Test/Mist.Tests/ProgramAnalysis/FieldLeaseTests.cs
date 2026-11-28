using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FieldLeaseFragments;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirements 13.1 and 13.2 with 10.1's rule for a field, over hand-built bodies: a local naming an owned
/// field of <c>this</c>, the extension receiver or a lease is a lease of that field at the tier the field is reached
/// through, capped at borrowed, granted from the holder's state; the holder keeps the field, a use no lease tier serves is
/// refused once at that use, and what leaves the field alone stays usable while the lease is live.
/// </summary>
[Trait("Tier", "2")]
public sealed class FieldLeaseTests
{
    private readonly FieldLeaseFragments g = new();

    [Theory]
    [InlineData("reads", ThisTier.ReadonlyRef)]
    [InlineData("reads a bare field", ThisTier.ReadonlyRef)]
    [InlineData("changes", ThisTier.Borrowed)]
    public void ALocalNamingAFieldOfThisLeasesItAndGivesItsMemberTheTierItsUsesNeed(string use, ThisTier tier)
    {
        var s = Local("s", g.F.Engine, infers: true);
        var clone = Into(s, use == "reads a bare field" ? Read(g.Spare) : Access(This(g.Car), g.Spare));
        var member = g.F.Body(g.Car, "M", null, Declare(s, clone), Run(CallOn(Ref(s), use == "changes" ? g.F.Rev : g.Get)));
        using var entered = g.Entered();

        var locals = LocalOwnership.For(member.Body!);
        Assert.Equal(tier, new ThisTiers().Inferred(member));
        Assert.Equal(tier, locals.Of(s));
        Assert.True(locals.IsLoan(s));
        Assert.False(locals.Applies(clone));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, false, ThisTier.Borrowed)]
    [InlineData(OwnershipKind.Frozen, false, ThisTier.Frozen)]
    [InlineData(OwnershipKind.Unrestricted, true, ThisTier.ReadonlyRef)]
    public void ALocalNamingAFieldOfALeaseLeasesItAtTheLeasesTier(OwnershipKind lease, bool readonlyRef, ThisTier tier)
    {
        var parameter = Tiered("c", g.Car, lease, isRef: readonlyRef, isReadonly: readonlyRef);
        var c = new LocalVariable("c", g.Car) { Ownership = lease, IsRef = readonlyRef, Parameter = parameter };
        var s = Local("s", g.F.Engine, infers: true);
        var body = HandBuiltModel.Block(Declare(s, Into(s, Access(Ref(c), g.Spare))), Run(Pass(g.Look, Ref(s))));

        Assert.Equal(tier, LocalOwnership.For(body).Of(s));
        Assert.Empty(g.Diagnose(body, null));
    }

    [Fact]
    public void AFieldOfAnExtensionReceiverIsLeasedAtItsMembersTier()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = g.Car, Receiver = new LocalVariable("self", g.Car) { IsReceiver = true } };
        var s = Local("s", g.F.Engine, infers: true);
        var member = new Method("M", g.F.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            Body = HandBuiltModel.Block(Declare(s, Into(s, Access(Ref(block.Receiver!), g.Spare))), Run(CallOn(Ref(s), g.F.Rev))),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(member);
        using var entered = g.Entered(block);

        Assert.Equal(ThisTier.Borrowed, ThisTiers.Source(member, null, new ThisTiers()));
        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(member.Body!).Of(s));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Fact]
    public void AChangeThroughAFieldLeaseOfABorrowedHolderReachesTheField()
    {
        var p = Bound(Tiered("p", g.Car, OwnershipKind.Borrowed));
        var e = Local("e", g.F.Engine, infers: true);
        var clone = Into(e, Access(Ref(p), g.Main));
        var body = HandBuiltModel.Block(Declare(e, clone), Run(CallOn(Ref(e), g.F.Rev)));

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Borrowed, locals.Of(e));
        Assert.False(locals.Applies(clone));
        Assert.Empty(g.Diagnose(body, null));
    }

    [Fact]
    public void AUseAFieldLeaseCannotServeIsRefusedOnceAtThatUseAndIsNotCloned()
    {
        var c = Bound(Tiered("c", g.Car, OwnershipKind.Frozen));
        var s = Local("s", g.F.Engine, infers: true);
        var clone = Into(s, Access(Ref(c), g.Spare));
        var body = HandBuiltModel.Block(Declare(s, clone), Run(CallOn(Ref(s), g.F.Rev, 37)));

        var found = g.Diagnose(body, null);
        Assert.Equal("MIST0569", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
        Assert.False(LocalOwnership.For(body).Applies(clone));
    }

    [Fact]
    public void AMemberDeclaredBelowAFieldLeasesNeedIsReportedOnceAtTheUse()
    {
        var s = Local("s", g.F.Engine, infers: true);
        var member = new Method("M", g.F.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = g.Car,
            DeclaredThisTier = ThisTier.Frozen,
            Body = HandBuiltModel.Block(Declare(s, Into(s, Access(This(g.Car), g.Spare))), Run(CallOn(Ref(s), g.F.Rev, 37))),
            DeclarationNode = HandBuiltModel.Node(12),
        };
        g.Car.MethodsList.Add(member);
        using var entered = g.Entered();

        var found = Assert.Single(g.Diagnose(member.Body!, member));
        Assert.Equal("MIST0569", found.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found.Location).Offset);
    }

    [Fact]
    public void AUseThatNeedsOwnershipClonesTheFieldAndLeavesItInItsHolder()
    {
        var c = Bound(Tiered("c", g.Car, OwnershipKind.Borrowed));
        var s = Local("s", g.F.Engine, infers: true);
        var clone = Into(s, Access(Ref(c), g.Spare));
        var body = HandBuiltModel.Block(Declare(s, clone), Run(Pass(g.Keep, Ref(s))));

        var locals = LocalOwnership.For(body);
        Assert.Equal(ThisTier.Owned, locals.Of(s));
        Assert.True(locals.Applies(clone));
        Assert.Empty(g.Diagnose(body, null));
    }

    [Theory]
    [InlineData("returns it")]
    [InlineData("passes it owned")]
    public void AFieldLeaseClonedForAUseThatNeedsOwnershipOnlyReadsItsHolder(string use)
    {
        var s = Local("s", g.F.Engine, infers: true);
        var clone = Into(s, Access(This(g.Car), g.Spare));
        Statement then = use == "returns it" ? new ReturnStatement(Ref(s), g.F.Engine) : Run(Pass(g.Keep, Ref(s)));
        var member = new Method("M", use == "returns it" ? g.F.Engine : g.F.Void, [], DeclarationFragments.Public)
        {
            DeclaringType = g.Car,
            Body = HandBuiltModel.Block(Declare(s, clone), then),
        };
        g.Car.MethodsList.Add(member);
        using var entered = g.Entered();

        var tiers = new ThisTiers();
        Assert.Equal(ThisTier.ReadonlyRef, tiers.Inferred(member));
        Assert.Equal(FieldUse.Reads, tiers.FieldUses(member)[g.Spare]);
        Assert.True(LocalOwnership.For(member.Body!).Applies(clone));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Theory]
    [InlineData("this", "writes a sibling")]
    [InlineData("this", "calls a member that writes a sibling")]
    [InlineData("this", "calls that member bare")]
    [InlineData("this", "calls a member that reads a sibling")]
    [InlineData("this", "sets a property that writes a sibling")]
    [InlineData("an owned local", "writes a sibling")]
    [InlineData("an owned local", "calls a member that writes a sibling")]
    [InlineData("an owned local", "sets a property that writes a sibling")]
    public void WhatLeavesTheFieldAloneKeepsABorrowedFieldLease(string holder, string change)
    {
        var d = Local("d", g.Car, OwnershipKind.Owned);
        Expression at()
        {
            return holder == "this" ? This(g.Car) : Ref(d);
        }

        var s = Local("s", g.F.Engine, infers: true);
        Expression changed = change switch
        {
            "writes a sibling" => Assign(Access(at(), g.Main), New(g.F.Engine)),
            "calls a member that writes a sibling" => CallOn(at(), g.Bump),
            "calls that member bare" => new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), g.Bump), [], g.F.Void, g.Bump, []),
            "calls a member that reads a sibling" => CallOn(at(), g.Peek),
            _ => Set(at(), g.SetsCount),
        };
        Statement[] opening = holder == "this" ? [] : [Declare(d, New(g.Car))];
        var member = g.F.Body(g.Car, "M", null,
            [.. opening, Declare(s, Into(s, Access(at(), g.Spare))), Run(CallOn(Ref(s), g.F.Rev)), Run(changed), Run(CallOn(Ref(s), g.F.Rev))]);
        using var entered = g.Entered();

        Assert.Equal(ThisTier.Borrowed, LocalOwnership.For(member.Body!).Of(s));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Theory]
    [InlineData("reads the field")]
    [InlineData("calls a member that reads it")]
    [InlineData("writes the field")]
    public void AUseOfTheFieldThroughItsOwnedHolderLowersABorrowedFieldLease(string change)
    {
        var d = Local("d", g.Car, OwnershipKind.Owned);
        var s = Local("s", g.F.Engine, infers: true);
        var reads = g.F.Body(g.Car, "Reads", ThisTier.ReadonlyRef, Run(CallOn(Access(This(g.Car), g.Spare), g.Get)));
        Expression changed = change switch
        {
            "reads the field" => CallOn(Access(Ref(d), g.Spare), g.Get),
            "calls a member that reads it" => CallOn(Ref(d), reads),
            _ => Assign(Access(Ref(d), g.Spare), New(g.F.Engine)),
        };
        var member = g.F.Body(g.Car, "M", null,
            Declare(d, New(g.Car)), Declare(s, Into(s, Access(Ref(d), g.Spare))), Run(CallOn(Ref(s), g.F.Rev, 37)), Run(changed), Run(CallOn(Ref(s), g.F.Rev)));
        using var entered = g.Entered();

        var found = g.Diagnose(member.Body!, member);
        Assert.Equal("MIST0569", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void ACopyOfAFieldLeaseRaisesItsMemberToTheCopysUse()
    {
        var s = Local("s", g.F.Engine, infers: true);
        var t = Local("t", g.F.Engine, infers: true);
        var member = g.F.Body(g.Car, "M", null, Declare(s, Into(s, Access(This(g.Car), g.Spare))), Declare(t, Into(t, Ref(s), from: s)), Run(CallOn(Ref(t), g.F.Rev)));
        using var entered = g.Entered();

        Assert.Equal(ThisTier.Borrowed, new ThisTiers().Inferred(member));
        Assert.Empty(g.Diagnose(member.Body!, member));
    }

    [Theory]
    [InlineData("reads", false)]
    [InlineData("reads, and writes a sibling", false)]
    [InlineData("changes", true)]
    [InlineData("changes a copy", true)]
    public void AMemberThatChangesAFieldThroughALeaseOfItWritesThatField(string use, bool writes)
    {
        var s = Local("s", g.F.Engine, infers: true);
        var t = Local("t", g.F.Engine, infers: true);
        Statement[] uses = use switch
        {
            "reads" => [Run(CallOn(Ref(s), g.Get))],
            "reads, and writes a sibling" => [Run(CallOn(Ref(s), g.Get)), Run(Assign(Access(This(g.Car), g.Main), New(g.F.Engine)))],
            "changes" => [Run(CallOn(Ref(s), g.F.Rev))],
            _ => [Declare(t, Into(t, Ref(s), from: s)), Run(CallOn(Ref(t), g.F.Rev))],
        };
        var member = g.F.Body(g.Car, "M", null, [Declare(s, Into(s, Access(This(g.Car), g.Spare))), .. uses]);
        using var entered = g.Entered();

        Assert.Equal(writes, new ThisTiers().FieldUses(member)[g.Spare].HasFlag(FieldUse.Writes));
    }

    [Theory]
    [InlineData("sets a property that replaces it", true)]
    [InlineData("sets a property that writes a sibling", false)]
    [InlineData("writes a field of it", true)]
    public void AMemberWritesAFieldItsSetterOrANestedStoreReplaces(string change, bool writes)
    {
        var member = change switch
        {
            "sets a property that replaces it" => g.SetsThroughProperty,
            "sets a property that writes a sibling" => g.F.Body(g.Car, "M", null, Run(Set(This(g.Car), g.SetsCount))),
            _ => g.Deep,
        };
        var field = change == "writes a field of it" ? g.In : g.Spare;
        using var entered = g.Entered();

        Assert.Equal(writes, new ThisTiers().FieldUses(member).TryGetValue(field, out var use) && use.HasFlag(FieldUse.Writes));
    }

    [Fact]
    public void ADropOfAnOwnedClassMayNameAFieldInALocal()
    {
        var e = Local("e", g.F.Engine, infers: true);
        var drop = g.F.Body(g.Car, "Drop", null, Declare(e, Into(e, Access(This(g.Car), g.Spare))), Run(Pass(g.Look, Ref(e))));
        using var entered = g.Entered();

        Assert.Equal(ThisTier.ReadonlyRef, LocalOwnership.For(drop.Body!).Of(e));
        Assert.Empty(g.Diagnose(drop.Body!, drop));
    }

    [Theory]
    [InlineData("a borrowed holder", false)]
    [InlineData("an owned local", false)]
    [InlineData("an alias of this", true)]
    [InlineData("this", false)]
    public void AFieldLeaseIsRefusedAtItsInitializerOnlyThroughAnAliasOfThis(string holder, bool refused)
    {
        var f = g.F;
        var dog = holder switch
        {
            "a borrowed holder" => Bound(Tiered("dog", f.Dog, OwnershipKind.Borrowed)),
            "an owned local" => Local("dog", f.Dog, OwnershipKind.Owned),
            _ => Local("dog", f.Dog, infers: true),
        };
        var collar = Local("collar", f.Engine, infers: true);
        var read = Access(holder == "this" ? This(f.Dog) : Ref(dog), f.Collar, 37);
        Statement[] opening = holder switch
        {
            "an owned local" => [Declare(dog, New(f.Dog))],
            "an alias of this" => [Declare(dog, This(f.Dog))],
            _ => [],
        };
        var member = f.Body(f.Dog, "M", null, [.. opening, Declare(collar, Into(collar, read)), Run(CallOn(Ref(collar), f.Rev))]);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange([f.Dog, f.Animal, f.Engine]);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        using var entered = Mist.ProgramAnalysis.Flow.FlowGraphs.Enter(f.Model.Model);

        var refusals = f.Model.Analyze(new TierInferenceAnalyzer(), member.Body!, member: member);
        Assert.Equal(refused ? ["MIST0569"] : [], refusals.Select(diagnostic => diagnostic.Number.Value));
        if(refused)
        {
            Assert.Contains("':='", refusals[0].Message, StringComparison.Ordinal);
            Assert.Equal(37, Assert.IsType<SourceRange>(refusals[0].Location).Offset);
        }
        else
        {
            Assert.Empty(g.Diagnose(member.Body!, member));
        }
    }
}