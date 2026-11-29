using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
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