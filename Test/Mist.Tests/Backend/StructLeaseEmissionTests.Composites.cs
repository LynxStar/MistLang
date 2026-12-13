using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.Backend;

public sealed partial class StructLeaseEmissionTests
{
    [Theory]
    [InlineData("optional")]
    [InlineData("tuple")]
    public void AnOptionalOrTupleOfAnOwnedStructIsLentByTheLendersLocation(string shape)
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        IMistType composite = shape == "optional"
            ? new UnionType([gauge, model.Type("Void")])
            : new TupleType([gauge, LendingConventionTests.Type("readonly owned struct")]);
        var lender = Ref(new LocalVariable("held", composite) { Ownership = OwnershipKind.Owned });

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(Bump(composite), null, 0, lender))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("Bump(ref held);\n", code);
    }

    [Fact]
    public void AMemberLentToAUnionParameterIsStoredBackIntoItsLenderAfterTheCall()
    {
        var ticket = Linear();
        var union = new UnionType([ticket, Affine()]);
        var lender = Ref(new LocalVariable("lender", ticket) { Ownership = OwnershipKind.Owned });

        var bump = Static("Bump", model.Type("Void"), new Parameter("c", union, new ParameterModifier(false, false, OwnershipKind.Borrowed)));

        var (code, diagnostics) = Emit(HandBuiltModel.Block(new ExpressionStatement(Call(bump, null, 0, lender))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("Bump(ref MistOwnership.Held(new Union_Chit_Ticket[] { lender }, out var __e1)[0]);\nlender = __e1[0].StoredTicket;\n", code);
    }

    [Fact]
    public void AMemberLentToAValuedCallIsStoredBackBeforeTheResultIsUsed()
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var optional = new UnionType([gauge, model.Type("Void")]);
        var integer = model.Type("Int32");
        var read = Static("Read", integer, new Parameter("o", optional, new ParameterModifier(false, false, OwnershipKind.Borrowed)));
        var lender = Ref(new LocalVariable("gauge", gauge) { Ownership = OwnershipKind.Owned });

        var (code, diagnostics) = Emit(HandBuiltModel.Block(Return(Call(read, null, 0, lender))), LocalTiers.Declared);

        Assert.Empty(diagnostics);
        Assert.Equal("return MistOwnership.Restored(Read(ref MistOwnership.Held(new Gauge?[] { gauge }, out var __e1)[0]), ref gauge, MistOwnership.PresentPayload(ref __e1[0])[0]);\n", code);
    }
}