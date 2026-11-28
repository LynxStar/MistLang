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
    }

    public static TheoryData<string> Writers =>
    [
        "a member of the type", "an extension member", "an extension member through a bare sibling", "an extension member through a member of the type",
        "an extension member through a setter", "a member of the type through an extension member",
    ];

    [Theory]
    [Trait("Tier", "1")]
    [MemberData(nameof(Writers))]
    public void EveryKindOfMemberThatWritesAFieldOfItsReceiverReportsTheWrite(string writer)
    {
        var use = new ThisTiers().FieldUses(Writer(writer));

        Assert.True(use.TryGetValue(g.Spare, out var found) && found.HasFlag(FieldUse.Writes));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnExtensionMemberThatOnlyReadsAFieldReportsARead()
    {
        Assert.Equal(FieldUse.Reads, new ThisTiers().FieldUses(reader)[g.Spare]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnIndexerSetterThatWritesAFieldReportsTheWrite()
    {
        Assert.True(new ThisTiers().SetterUses(indexer)[g.Spare].HasFlag(FieldUse.Writes));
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
        }
        else
        {
            Assert.Empty(found);
        }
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