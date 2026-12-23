using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

/// <summary>
/// An indexer runs on the storage that holds a temporary, so the value that drops is the one it wrote
/// (ownership-v3 Requirements 7.2 and 7.10).
/// </summary>
[Trait("Tier", "2")]
public sealed class HeldElementReceiverEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData(false, false, "return MistOwnership.Lent(ref held, new Ticket(), ref owed)[0];")]
    [InlineData(true, false, "_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nint __e1 = await pending;\nreturn (held)[__e1];")]
    [InlineData(false, true, "return MistOwnership.Lent(ref held, new Ticket(), ref owed)[^0];")]
    [InlineData(true, true, "_ = MistOwnership.Taken(held = new Ticket(), ref owed);\nvar __e1 = ((await pending) is var __e2 ? (held).Count - __e2 : default);\nreturn (held)[__e1];")]
    public void AHeldStructIsReadWhereItIsStored(bool awaits, bool fromEnd, string expected)
    {
        var made = Fresh(LendingConventionTests.Type("linear struct"));
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(made, "held", "owed");

        Assert.Equal(expected, Emit(Read(made, awaits, fromEnd)));
    }

    [Theory]
    [InlineData(false, "return MistOwnership.Lent(ref held, ((Ticket)(new Ticket())), ref owed)[0];")]
    [InlineData(true, "_ = MistOwnership.Taken(held = ((Ticket)(new Ticket())), ref owed);\nint __e1 = await pending;\nreturn (held)[__e1];")]
    public void AHeldCastIsReadWhereItIsStored(bool awaits, string expected)
    {
        var made = Converted(Fresh(LendingConventionTests.Type("linear struct")), "cast");
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(made, "held", "owed");

        Assert.Equal(expected, Emit(Read(made, awaits, fromEnd: false)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASelectionReadsTheChosenValueWhereItIsStored(bool awaits)
    {
        var type = LendingConventionTests.Type("linear struct");
        var made = Fresh(type);
        var lender = Ref(f.Local("lender", type, OwnershipKind.Owned));
        using var lifetime = LifetimeLowering.Enter(LifetimePlan.Empty);
        LifetimeLowering.AdoptLent(made, "held", "owed");

        var emitted = Emit(Read(f.Selected("switch", made, lender), awaits, fromEnd: false));

        Assert.Matches(awaits
            ? @"(?s)int (\w+) = await pending;.*ref held\b.*ref lender\b[^\[]*\[\1\];$"
            : @"ref MistOwnership\.Lent\(ref held, new Ticket\(\), ref owed\).*ref lender\b[^\[]*\[0\];$", emitted);
    }

    private IndexExpression Read(Expression receiver, bool awaits, bool fromEnd)
    {
        Expression at = awaits ? Drop(f.Local("pending", f.ValueTaskOf(f.Int32))) : HandBuiltModel.Literal(f.Int32, 0L);
        var indexer = new Indexer(f.Int32, [new Parameter("i", f.Int32)], default) { DeclaringType = (MemberType)receiver.Type };
        var index = fromEnd ? new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.FromEnd, at, f.Int32) : at;
        return new IndexExpression(HandBuiltModel.Node(), receiver, index, f.Int32)
        {
            Indexer = indexer,
            FromEnd = fromEnd ? new CountedIndexer(indexer, f.Int32, new Property("Count", f.Int32, default) { DeclaringType = indexer.DeclaringType }) : null,
        };
    }

    private static string Emit(Expression read)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitSequenced(read, "return ", writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().ReplaceLineEndings("\n").Trim();
    }
}