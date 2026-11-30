using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.FieldLeaseFragments;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A member call is judged by what the member writes, whoever declares it (ownership-v3 Requirement 10.1, owned-fields 16):
/// every kind of member that can write a field of its receiver reports the write in its summary, and a call of one is refused
/// while the field, or anything below it, is lent.
/// </summary>
public sealed class MemberFieldWriteTests
{
    private readonly FieldLeaseFragments g = new();
    private readonly ExtensionBlock block;
    private readonly Method extension;
    private readonly Method reader;
    private readonly Indexer indexer;
    private readonly Method replacesIn;
    private readonly Method writesInPlace;
    private readonly Method replacesDeeper;
    private readonly Field deeper;
    private readonly Property speed;
    private readonly Method tune;
    private readonly Method peek;

    public MemberFieldWriteTests()
    {
        block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = g.Car, Receiver = new LocalVariable("self", g.Car) };
        extension = Extension("Reset", Run(Assign(Access(Ref(block.Receiver!), g.Spare), New(g.F.Engine))));
        reader = Extension("Reads", Run(Access(Ref(block.Receiver!), g.Spare)));
        indexer = new Indexer(g.F.Int32, [Parameter("i", g.F.Int32, OwnershipKind.Unrestricted)], DeclarationFragments.Public)
        {
            DeclaringType = g.Car,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(g.F.Int32, 1L), g.F.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Access(This(g.Car), g.Spare), New(g.F.Engine)))) },
        };
        replacesIn = g.F.Body(g.Car, "ReplacesIn", null, Run(Assign(Access(This(g.Car), g.In), New(g.Inner))));
        writesInPlace = g.F.Body(g.Car, "WritesInPlace", null, Run(Assign(Access(Access(Access(This(g.Car), g.In), g.Nested), g.F.Rpm), HandBuiltModel.Literal(g.F.Int32, 1L))));
        deeper = Hold(g.Inner, "Deeper", g.Car);
        replacesDeeper = g.F.Body(g.Inner, "ReplacesDeeper", null, Run(Assign(Access(This(g.Inner), deeper), New(g.Car))));
        speed = new Property("Speed", g.F.Int32, DeclarationFragments.Public)
        {
            DeclaringType = g.F.Engine,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(Access(This(g.F.Engine), g.F.Rpm), g.F.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Access(This(g.F.Engine), g.F.Rpm), HandBuiltModel.Literal(g.F.Int32, 3L)))) },
        };
        g.F.Engine.PropertiesList.Add(speed);
        tune = Static("Tune", g.F.Void, Tiered("e", g.F.Engine, OwnershipKind.Borrowed));
        peek = Static("Peek", g.F.Void, Tiered("e", g.F.Engine, OwnershipKind.Frozen));
    }

    private static readonly string[] MemberWriters =
    [
        "a member of the type", "an extension member", "an extension member through a bare sibling", "an extension member through a member of the type",
        "an extension member through a setter", "a member of the type through an extension member",
    ];

    public static TheoryData<string> Writers => [.. MemberWriters];

    public static TheoryData<string> Summarized =>
    [
        .. MemberWriters, "a local function through a member of the type", "a local function through a bare member of the type", "a local function through another local function",
    ];

    [Theory]
    [Trait("Tier", "2")]
    [MemberData(nameof(Summarized))]
    public void EveryKindOfMemberThatWritesAFieldOfItsReceiverReportsTheWrite(string writer)
    {
        var use = new ThisTiers().FieldUses(Writer(writer));

        Assert.True(use.TryGetValue(g.Spare, out var found) && found.HasFlag(FieldUse.Writes));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnExtensionMemberThatOnlyReadsAFieldReportsARead()
    {
        Assert.Equal(FieldUse.Reads, new ThisTiers().FieldUses(reader)[g.Spare]);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnIndexerSetterThatWritesAFieldReportsTheWrite()
    {
        Assert.True(new ThisTiers().SetterUses(indexer)[g.Spare].HasFlag(FieldUse.Writes));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a store of the field", true)]
    [InlineData("a write in place below it", false)]
    public void AMemberReplacesAFieldOnlyByWritingTheFieldOrAnOwnedValueBelowIt(string write, bool replaces)
    {
        var use = new ThisTiers().FieldUses(write == "a store of the field" ? replacesIn : writesInPlace)[g.In];

        Assert.True(use.HasFlag(FieldUse.Writes));
        Assert.Equal(replaces, use.HasFlag(FieldUse.Replaces));
    }

    [Theory]
    [Trait("Tier", "2")]
    [MemberData(nameof(Writers))]
    [InlineData("an indexer setter")]
    public void ACallThatWritesAFieldLentFrozenIsRefusedOnce(string writer)
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var f = Local("f", g.F.Engine, OwnershipKind.Frozen);
        Expression call = writer == "an indexer setter"
            ? Assign(new IndexExpression(HandBuiltModel.Node(37), Ref(c, 37), HandBuiltModel.Literal(g.F.Int32, 0L), g.F.Int32) { Indexer = indexer }, HandBuiltModel.Literal(g.F.Int32, 5L))
            : CallOn(Ref(c), Writer(writer), 37);
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), Declare(f, Access(Ref(c), g.Spare)), Run(call), Run(Pass(g.Look, Ref(f))));
        using var entered = g.Entered(block);

        var found = g.Diagnose(body, null);
        Assert.Equal("MIST0235", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACallThatOnlyReadsAFieldLentFrozenIsAdmitted()
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var f = Local("f", g.F.Engine, OwnershipKind.Frozen);
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), Declare(f, Access(Ref(c), g.Spare)), Run(CallOn(Ref(c), reader)), Run(Pass(g.Look, Ref(f))));
        using var entered = g.Entered(block);

        Assert.Empty(g.Diagnose(body, null));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true)]
    [InlineData(false)]
    public void AViewOfAFieldBelowTheOneACallReplacesRefusesTheCallWhileTheFieldItselfStaysTheLiveLocation(bool below)
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var v = new LocalVariable("v", below ? g.F.Engine : g.Inner) { IsRef = true, IsReadonly = true };
        var viewed = below ? Access(Access(Ref(c), g.In), g.Nested) : Access(Ref(c), g.In);
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), Declare(v, viewed), Run(CallOn(Ref(c), replacesIn, 37)), Run(Ref(v)));
        using var entered = g.Entered(block);

        var found = g.Diagnose(body, null);
        if(below)
        {
            Assert.Equal("MIST0235", Assert.Single(found).Number.Value);
            Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("between the declaration and the call", "MIST0235")]
    [InlineData("before the declaration", "MIST0235 MIST0235")]
    [InlineData("after the call", null)]
    public void ALocalFunctionCallIsJudgedByTheFieldsTheMembersItCallsWrite(string leased, string? expected)
    {
        var f = Local("f", g.F.Engine, OwnershipKind.Frozen);
        var function = LocalFunction("L", Run(CallOn(This(g.Car), g.Direct, leased == "before the declaration" ? 37 : 0)));
        Statement declaration = new LocalFunctionStatement(function, []);
        var call = Run(Bare(function, leased == "before the declaration" ? 0 : 37));
        var lease = Declare(f, Access(This(g.Car), g.Spare));
        Statement[] order = leased switch
        {
            "between the declaration and the call" => [declaration, lease, call],
            "before the declaration" => [lease, declaration, call],
            _ => [declaration, call, lease],
        };
        var member = g.F.Body(g.Car, "M", ThisTier.Borrowed, [.. order, Run(Pass(g.Look, Ref(f)))]);
        using var entered = g.Entered(block);

        var found = g.Diagnose(member.Body!, member);
        Assert.Equal(expected is null ? [] : expected.Split(' '), found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found.Take(1), diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a member that replaces the viewed field's holder", "MIST0235")]
    [InlineData("a member that writes in place below the view's holder", null)]
    public void ACallOnANestedHolderIsJudgedAgainstAViewBelowIt(string member, string? expected)
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var v = new LocalVariable("v", g.F.Engine) { IsRef = true, IsReadonly = true };
        var replaces = member == "a member that replaces the viewed field's holder";
        var call = replaces ? CallOn(Access(Ref(c), g.In), replacesDeeper, 37) : CallOn(Ref(c), writesInPlace, 37);
        var viewed = replaces ? Access(Access(Access(Ref(c), g.In), deeper), g.Spare) : Access(Access(Ref(c), g.In), g.Nested);
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), Declare(v, viewed), Run(call), Run(Ref(v)));
        using var entered = g.Entered(block);

        var found = g.Diagnose(body, null);
        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [Trait("Tier", "2")]
    [MemberData(nameof(Writers))]
    public void ACallThatWritesAFieldAWithInstalledIsRefusedOnce(string writer)
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), new WithBlockStatement(Access(Ref(c), g.Spare), HandBuiltModel.Block(Run(CallOn(Ref(c, 37), Writer(writer))))));
        using var entered = g.Entered(block);

        var found = g.Diagnose(body, null);
        Assert.Equal("MIST0479", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACallThatOnlyReadsAFieldAWithInstalledIsAdmitted()
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), new WithBlockStatement(Access(Ref(c), g.Spare), HandBuiltModel.Block(Run(CallOn(Ref(c), reader)))));
        using var entered = g.Entered(block);

        Assert.Empty(g.Diagnose(body, null));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(OwnershipKind.Borrowed, "MIST0234")]
    [InlineData(OwnershipKind.Frozen, null)]
    public void AnOperatorLendsItsOperandAtItsParameterTierAgainstALeaseOfAField(OwnershipKind tier, string? expected)
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var f = Local("f", g.F.Engine, OwnershipKind.Frozen);
        var operand = Tiered("c", g.Car, tier);
        var plus = new Operator(OperatorKind.Plus, g.F.Int32, [operand, Parameter("k", g.F.Int32, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = g.Car,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(g.F.Int32, 1L), g.F.Int32)),
        };
        var sum = new BinaryExpression(HandBuiltModel.Node(), Ref(c, 37), BinaryOperatorKind.Add, HandBuiltModel.Literal(g.F.Int32, 5L), g.F.Int32)
        {
            Operator = plus,
            ParameterTypes = [g.Car, g.F.Int32],
        };
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), Declare(f, Access(Ref(c), g.Spare)), Run(sum), Run(Pass(g.Look, Ref(f))));
        using var entered = g.Entered(block);

        var found = g.Diagnose(body, null);
        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    public static TheoryData<string> WritesThroughAWrapper =>
    [
        "a call through a cast", "a call through an as", "a call through an identity bang", "a call through a selection of two fields",
        "a call through a selection with a fresh arm", "a call through a selection with a parameter arm", "a call through nested wrappers",
        "a write below a cast", "a write below an identity bang", "a write below a selection", "a compound write below a cast",
        "a compound write below a selection", "a borrowed argument through a selection", "a setter through a cast", "a setter through an identity bang",
        "a cast on the outer step of a two-level path", "a cast on the inner step of a two-level path", "a store of an owned value below a cast",
    ];

    public static TheoryData<string> ReadsThroughAWrapper =>
    [
        "a read below a cast", "a reading call through an identity bang", "a getter through a selection", "a frozen argument through a cast",
        "a frozen argument through a selection",
    ];

    [Theory]
    [Trait("Tier", "2")]
    [MemberData(nameof(WritesThroughAWrapper))]
    public void AWriteThroughAWrapperIsSummarizedAsTheSameWriteOfThePathItWraps(string form)
    {
        var (wrapped, plain, field) = Wrapping(form);

        var use = new ThisTiers().FieldUses(g.F.Body(g.Car, "Wrapped", null, Run(wrapped)))[field];

        Assert.True(use.HasFlag(FieldUse.Writes));
        Assert.Equal(new ThisTiers().FieldUses(g.F.Body(g.Car, "Plain", null, Run(plain)))[field], use);
    }

    [Theory]
    [Trait("Tier", "2")]
    [MemberData(nameof(ReadsThroughAWrapper))]
    public void AReadThroughAWrapperStaysARead(string form)
    {
        Assert.Equal(FieldUse.Reads, new ThisTiers().FieldUses(g.F.Body(g.Car, "Wrapped", null, Run(Wrapping(form).Wrapped)))[g.Spare]);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AWriteThroughASelectionOfTwoFieldsWritesBoth()
    {
        var uses = new ThisTiers().FieldUses(g.F.Body(g.Car, "Either", null, Run(CallOn(Select(Access(This(g.Car), g.Main), Access(This(g.Car), g.Spare)), g.F.Rev))));

        Assert.True(uses[g.Main].HasFlag(FieldUse.Writes) && uses[g.Spare].HasFlag(FieldUse.Writes));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AWriteThroughACastOfAnotherFieldWritesThatFieldAlone()
    {
        var uses = new ThisTiers().FieldUses(g.F.Body(g.Car, "Other", null, Run(CallOn(Cast(Access(This(g.Car), g.Main)), g.F.Rev))));

        Assert.True(uses[g.Main].HasFlag(FieldUse.Writes));
        Assert.False(uses.ContainsKey(g.Spare));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a local function")]
    [InlineData("an extension member")]
    [InlineData("a property setter")]
    [InlineData("an indexer setter")]
    [InlineData("a member of an owned struct")]
    public void EveryKindOfMemberReportsAWriteThroughAWrapper(string member)
    {
        var edge = g.F.Margin.FieldsList[0];
        var below = Assign(Access(Cast(Access(This(g.Car), g.Spare)), g.F.Rpm), HandBuiltModel.Literal(g.F.Int32, 1L));
        var (uses, field) = member switch
        {
            "a local function" => (new ThisTiers().FieldUses(LocalFunction("L", Run(CallOn(Cast(Access(This(g.Car), g.Spare)), g.F.Rev)))), g.Spare),
            "an extension member" => (new ThisTiers().FieldUses(Extension("CastRev", Run(CallOn(Cast(Access(Ref(block.Receiver!), g.Spare)), g.F.Rev)))), g.Spare),
            "a property setter" => (new ThisTiers().SetterUses(new Property("Tuned", g.F.Int32, DeclarationFragments.Public)
            {
                DeclaringType = g.Car,
                Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(below)) },
            }), g.Spare),
            "an indexer setter" => (new ThisTiers().SetterUses(new Indexer(g.F.Int32, [Parameter("i", g.F.Int32, OwnershipKind.Unrestricted)], DeclarationFragments.Public)
            {
                DeclaringType = g.Car,
                Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Access(Select(Access(This(g.Car), g.Main), Access(This(g.Car), g.Spare)), g.F.Rpm), HandBuiltModel.Literal(g.F.Int32, 1L)))) },
            }), g.Spare),
            _ => (new ThisTiers().FieldUses(g.F.Body(g.F.Margin, "Sneak", null, Run(CallOn(Cast(Access(This(g.F.Margin), edge)), g.F.Rev)))), edge),
        };

        Assert.True(uses.TryGetValue(field, out var use) && use.HasFlag(FieldUse.Writes));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a call through a cast", "MIST0235")]
    [InlineData("a call through an as", "MIST0235")]
    [InlineData("a call through an identity bang", "MIST0235")]
    [InlineData("a call through a selection of two fields", "MIST0235")]
    [InlineData("a write below a cast", "MIST0235")]
    [InlineData("a write below an identity bang", "MIST0235")]
    [InlineData("a write below a selection", "MIST0235")]
    [InlineData("a compound write below a cast", "MIST0235")]
    [InlineData("a compound write below a selection", "MIST0235")]
    [InlineData("a borrowed argument through a selection", "MIST0235")]
    [InlineData("a setter through a cast", "MIST0235")]
    [InlineData("a setter through an identity bang", "MIST0235")]
    [InlineData("a read below a cast", null)]
    [InlineData("a reading call through an identity bang", null)]
    [InlineData("a getter through a selection", null)]
    [InlineData("a frozen argument through a cast", null)]
    [InlineData("a frozen argument through a selection", null)]
    [InlineData("a call through a cast of another field", null)]
    public void ACallOfAMemberThatWritesAFieldThroughAWrapperIsRefusedWhileTheFieldIsLentFrozen(string form, string? expected)
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var f = Local("f", g.F.Engine, OwnershipKind.Frozen);
        var member = g.F.Body(g.Car, "Wrapped", null, Run(form == "a call through a cast of another field" ? CallOn(Cast(Access(This(g.Car), g.Main)), g.F.Rev) : Wrapping(form).Wrapped));
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), Declare(f, Access(Ref(c), g.Spare)), Run(CallOn(Ref(c), member, 37)), Run(Pass(g.Look, Ref(f))));
        using var entered = g.Entered(block);

        var found = g.Diagnose(body, null);
        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    public static TheoryData<string> WritesThroughAWrappedThis =>
    [
        "a call on a field of a cast of this", "a call on a field of an identity bang of this", "a write below a field of an identity bang of this",
        "a call on an identity bang of this", "a setter on a cast of this", "a call on a field of an identity bang of an extension receiver",
        "a call on a cast of this of a member a base type declares", "a call on an identity bang of this of a member a base type declares",
    ];

    [Theory]
    [Trait("Tier", "2")]
    [MemberData(nameof(WritesThroughAWrappedThis))]
    public void AWriteThroughACastOrIdentityBangOfThisIsSummarizedAsAWriteOfTheField(string form)
    {
        Assert.True(new ThisTiers().FieldUses(WrappedThis(form)).TryGetValue(g.Spare, out var use) && use.HasFlag(FieldUse.Writes));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a call on a field of a cast of this", "MIST0235")]
    [InlineData("a call on a field of an identity bang of this", "MIST0235")]
    [InlineData("a write below a field of an identity bang of this", "MIST0235")]
    [InlineData("a call on an identity bang of this", "MIST0235")]
    [InlineData("a setter on a cast of this", "MIST0235")]
    [InlineData("a call on a field of an identity bang of an extension receiver", "MIST0235")]
    [InlineData("a call on this of a member a base type declares", "MIST0235")]
    [InlineData("a call on a cast of this of a member a base type declares", "MIST0235")]
    [InlineData("a call on an identity bang of this of a member a base type declares", "MIST0235")]
    [InlineData("a read of a field of a cast of this", null)]
    [InlineData("a read of a field of an identity bang of this", null)]
    [InlineData("a read of a field of an identity bang of an extension receiver", null)]
    [InlineData("a reading call on an identity bang of this", null)]
    [InlineData("a reading call on this of a member a base type declares", null)]
    [InlineData("a reading call on a cast of this of a member a base type declares", null)]
    public void ACallOfAMemberThatWritesAFieldThroughAWrappedThisIsRefusedWhileTheFieldIsLentFrozen(string form, string? expected)
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var f = Local("f", g.F.Engine, OwnershipKind.Frozen);
        var body = HandBuiltModel.Block(Declare(c, New(g.Car)), Declare(f, Access(Ref(c), g.Spare)), Run(CallOn(Ref(c), WrappedThis(form), 37)), Run(Pass(g.Look, Ref(f))));
        using var entered = g.Entered(block);

        var found = g.Diagnose(body, null);
        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a read of a field of this")]
    [InlineData("a read of a field of a cast of this")]
    [InlineData("a read of a field of an identity bang of this")]
    [InlineData("a reading call on an identity bang of this")]
    [InlineData("a read of a field of an extension receiver")]
    [InlineData("a read of a field of an identity bang of an extension receiver")]
    public void AReadThroughAWrappedThisIsRefusedBesideABorrowedLoanOfTheFieldAsAReadThroughThisIs(string form)
    {
        var c = Local("c", g.Car, OwnershipKind.Owned);
        var b = Local("b", g.F.Engine, OwnershipKind.Borrowed);
        var body = HandBuiltModel.Block(
            Declare(c, New(g.Car)), Declare(b, Access(Ref(c), g.Spare)), Run(CallOn(Ref(b), g.F.Rev)), Run(CallOn(Ref(c), WrappedThis(form), 37)), Run(CallOn(Ref(b), g.F.Rev)));
        using var entered = g.Entered(block);

        var found = g.Diagnose(body, null);
        Assert.Equal("MIST0235", Assert.Single(found).Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a call on this of a member a base type declares")]
    [InlineData("a call on a cast of this of a member a base type declares")]
    [InlineData("a call on an identity bang of this of a member a base type declares")]
    public void ACallThroughAWrappedThisOfAMemberABaseTypeDeclaresWritesEveryOwnedField(string form)
    {
        var uses = new ThisTiers().FieldUses(WrappedThis(form));

        Field[] owned = [g.Spare, g.Main, g.In];
        Assert.All(owned, field => Assert.True(uses.TryGetValue(field, out var use) && use.HasFlag(FieldUse.Writes)));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ACallOnACastOfAStructFieldWritesACopyAndNotTheField(bool cast, bool writes)
    {
        var gauge = Hold(g.Car, "Gauge", g.F.Margin);
        var tick = g.F.Method(g.F.Margin, "Tick", ThisTier.Borrowed);
        var field = Access(This(g.Car), gauge);

        var use = new ThisTiers().FieldUses(g.F.Body(g.Car, "Ticks", null, Run(CallOn(cast ? Cast(field) : field, tick))))[gauge];

        Assert.Equal(writes, use.HasFlag(FieldUse.Writes));
    }

    private Method WrappedThis(string form)
    {
        var bang = new ResultIdentityExpression(HandBuiltModel.Node(), This(g.Car));
        var plainReader = g.F.Body(g.Car, "Reader", null, Run(Access(Access(This(g.Car), g.Spare), g.F.Rpm)));
        return form switch
        {
            "a call on a field of a cast of this" => g.F.Body(g.Car, "CastSelf", null, Run(CallOn(Access(Cast(This(g.Car)), g.Spare), g.F.Rev))),
            "a call on a field of an identity bang of this" => g.F.Body(g.Car, "BangSelf", null, Run(CallOn(Access(bang, g.Spare), g.F.Rev))),
            "a write below a field of an identity bang of this" => g.F.Body(g.Car, "BangBelow", null, Run(Assign(Access(Access(bang, g.Spare), g.F.Rpm), HandBuiltModel.Literal(g.F.Int32, 1L)))),
            "a call on an identity bang of this" => g.F.Body(g.Car, "BangCall", null, Run(CallOn(bang, g.Direct))),
            "a setter on a cast of this" => g.F.Body(g.Car, "CastSet", null, Run(Set(Cast(This(g.Car)), g.SetsSpare))),
            "a call on a field of an identity bang of an extension receiver" => Extension(
                "BangReceiver", Run(CallOn(Access(new ResultIdentityExpression(HandBuiltModel.Node(), Ref(block.Receiver!)), g.Spare), g.F.Rev))),
            "a read of a field of this" => plainReader,
            "a read of a field of a cast of this" => g.F.Body(g.Car, "CastRead", null, Run(Access(Access(Cast(This(g.Car)), g.Spare), g.F.Rpm))),
            "a read of a field of an identity bang of this" => g.F.Body(g.Car, "BangRead", null, Run(Access(Access(bang, g.Spare), g.F.Rpm))),
            "a read of a field of an extension receiver" => reader,
            "a read of a field of an identity bang of an extension receiver" => Extension(
                "BangReads", Run(Access(Access(new ResultIdentityExpression(HandBuiltModel.Node(), Ref(block.Receiver!)), g.Spare), g.F.Rpm))),
            "a call on this of a member a base type declares" => g.F.Body(g.Car, "Plain", null, Run(CallOn(This(g.Car), Inherited(writes: true)))),
            "a call on a cast of this of a member a base type declares" => g.F.Body(g.Car, "CastBase", null, Run(CallOn(Upcast(), Inherited(writes: true)))),
            "a call on an identity bang of this of a member a base type declares" => g.F.Body(g.Car, "BangBase", null, Run(CallOn(bang, Inherited(writes: true)))),
            "a reading call on this of a member a base type declares" => g.F.Body(g.Car, "PlainRead", null, Run(CallOn(This(g.Car), Inherited(writes: false)))),
            "a reading call on a cast of this of a member a base type declares" => g.F.Body(g.Car, "CastBaseRead", null, Run(CallOn(Upcast(), Inherited(writes: false)))),
            _ => g.F.Body(g.Car, "BangReader", null, Run(CallOn(bang, plainReader))),
        };
    }

    private Method Inherited(bool writes)
    {
        return g.F.Method(Parent(), writes ? "BaseMember" : "BaseRead", writes ? ThisTier.Borrowed : ThisTier.ReadonlyRef);
    }

    private CastExpression Upcast()
    {
        return new CastExpression(HandBuiltModel.Node(), This(g.Car), Parent(), [], Parent());
    }

    private ClassType Parent()
    {
        var parent = g.Car.BaseType as ClassType ?? Class("Base", new MemberModifiers { IsOwned = true });
        g.Car.BaseType = parent;
        return parent;
    }

    private (Expression Wrapped, Expression Plain, Field Field) Wrapping(string form)
    {
        var spare = Access(This(g.Car), g.Spare);
        var plainSpare = Access(This(g.Car), g.Spare);
        var one = HandBuiltModel.Literal(g.F.Int32, 1L);
        return form switch
        {
            "a call through a cast" => (CallOn(Cast(spare), g.F.Rev), CallOn(plainSpare, g.F.Rev), g.Spare),
            "a call through an as" => (CallOn(new AsExpression(HandBuiltModel.Node(), spare, g.F.Engine, AsConversionKind.Widening, null, g.F.Engine), g.F.Rev), CallOn(plainSpare, g.F.Rev), g.Spare),
            "a call through an identity bang" => (CallOn(new ResultIdentityExpression(HandBuiltModel.Node(), spare), g.F.Rev), CallOn(plainSpare, g.F.Rev), g.Spare),
            "a call through a selection of two fields" => (CallOn(Select(spare, Access(This(g.Car), g.Main)), g.F.Rev), CallOn(plainSpare, g.F.Rev), g.Spare),
            "a call through a selection with a fresh arm" => (CallOn(Select(spare, New(g.F.Engine)), g.F.Rev), CallOn(plainSpare, g.F.Rev), g.Spare),
            "a call through a selection with a parameter arm" => (CallOn(Select(spare, Ref(Local("e", g.F.Engine, OwnershipKind.Borrowed))), g.F.Rev), CallOn(plainSpare, g.F.Rev), g.Spare),
            "a call through nested wrappers" => (CallOn(Cast(new ResultIdentityExpression(HandBuiltModel.Node(), spare)), g.F.Rev), CallOn(plainSpare, g.F.Rev), g.Spare),
            "a write below a cast" => (Assign(Access(Cast(spare), g.F.Rpm), one), Assign(Access(plainSpare, g.F.Rpm), one), g.Spare),
            "a write below an identity bang" => (Assign(Access(new ResultIdentityExpression(HandBuiltModel.Node(), spare), g.F.Rpm), one), Assign(Access(plainSpare, g.F.Rpm), one), g.Spare),
            "a write below a selection" => (Assign(Access(Select(spare, Access(This(g.Car), g.Main)), g.F.Rpm), one), Assign(Access(plainSpare, g.F.Rpm), one), g.Spare),
            "a compound write below a cast" => (Compound(Access(Cast(spare), g.F.Rpm)), Compound(Access(plainSpare, g.F.Rpm)), g.Spare),
            "a compound write below a selection" => (Compound(Access(Select(spare, Access(This(g.Car), g.Main)), g.F.Rpm)), Compound(Access(plainSpare, g.F.Rpm)), g.Spare),
            "a borrowed argument through a selection" => (Pass(tune, Select(spare, Access(This(g.Car), g.Main))), Pass(tune, plainSpare), g.Spare),
            "a setter through a cast" => (Set(Cast(spare), speed), Set(plainSpare, speed), g.Spare),
            "a setter through an identity bang" => (Set(new ResultIdentityExpression(HandBuiltModel.Node(), spare), speed), Set(plainSpare, speed), g.Spare),
            "a cast on the outer step of a two-level path" => (CallOn(Access(Cast(Access(This(g.Car), g.In)), g.Nested), g.F.Rev), CallOn(Access(Access(This(g.Car), g.In), g.Nested), g.F.Rev), g.In),
            "a cast on the inner step of a two-level path" => (CallOn(Cast(Access(Access(This(g.Car), g.In), g.Nested)), g.F.Rev), CallOn(Access(Access(This(g.Car), g.In), g.Nested), g.F.Rev), g.In),
            "a store of an owned value below a cast" => (Assign(Access(Cast(Access(This(g.Car), g.In)), g.Nested), New(g.F.Engine)), Assign(Access(Access(This(g.Car), g.In), g.Nested), New(g.F.Engine)), g.In),
            "a read below a cast" => (Access(Cast(spare), g.F.Rpm), plainSpare, g.Spare),
            "a reading call through an identity bang" => (CallOn(new ResultIdentityExpression(HandBuiltModel.Node(), spare), g.Get), plainSpare, g.Spare),
            "a getter through a selection" => (new MemberAccessExpression(HandBuiltModel.Node(), Select(spare, Access(This(g.Car), g.Main)), "Speed", g.F.Int32, member: new PropertyResult(speed, g.F.Engine, [])), plainSpare, g.Spare),
            "a frozen argument through a cast" => (Pass(peek, Cast(spare)), plainSpare, g.Spare),
            _ => (Pass(peek, Select(spare, Access(This(g.Car), g.Main))), plainSpare, g.Spare),
        };
    }

    private static CastExpression Cast(Expression operand)
    {
        return new CastExpression(HandBuiltModel.Node(), operand, operand.Type, [], operand.Type);
    }

    private SwitchExpression Select(params Expression[] arms)
    {
        return new SwitchExpression(
            HandBuiltModel.Node(), HandBuiltModel.Literal(g.F.Int32, 1L),
            [.. arms.Select(arm => new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), g.F.Int32, null), null, arm))], arms[0].Type);
    }

    private CompoundAssignmentExpression Compound(Expression target)
    {
        return new CompoundAssignmentExpression(HandBuiltModel.Node(), target, BinaryOperatorKind.Add, HandBuiltModel.Literal(g.F.Int32, 5L), g.F.Int32, null, IncrementForm.None);
    }

    private static Method LocalFunction(string name, params Statement[] body)
    {
        return new Method(name, new OwnedSlotFragments().Void, [], DeclarationFragments.Public) { Body = HandBuiltModel.Block(body) };
    }

    private static InvocationExpression Bare(Method method, int offset = 0)
    {
        return new InvocationExpression(HandBuiltModel.Node(offset), new MethodReferenceExpression(HandBuiltModel.Node(offset), method), [], method.ReturnType, method, []);
    }

    private Method Writer(string writer)
    {
        return writer switch
        {
            "a member of the type" => g.Direct,
            "an extension member" => extension,
            "an extension member through a bare sibling" => Extension(
                "Sibling", Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), extension), [], g.F.Void, extension, []))),
            "an extension member through a member of the type" => Extension("Through", Run(CallOn(Ref(block.Receiver!), g.Direct))),
            "an extension member through a setter" => Extension("Setting", Run(Set(Ref(block.Receiver!), g.SetsSpare))),
            "a local function through a member of the type" => LocalFunction("L", Run(CallOn(This(g.Car), g.Direct))),
            "a local function through a bare member of the type" => LocalFunction("L", Run(Bare(g.Direct))),
            "a local function through another local function" => LocalFunction("L2", Run(Bare(LocalFunction("L", Run(CallOn(This(g.Car), g.Direct)))))),
            _ => g.F.Body(g.Car, "Calls", null, Run(CallOn(This(g.Car), extension))),
        };
    }

    private Method Extension(string name, params Statement[] body)
    {
        var method = new Method(name, g.F.Void, [], DeclarationFragments.Public) { DeclaringBlock = block, Body = HandBuiltModel.Block(body) };
        block.MethodsList.Add(method);
        return method;
    }
}