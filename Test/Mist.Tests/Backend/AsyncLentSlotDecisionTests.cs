using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AsyncLentSlotDecisionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASlotAndItsAnswerMustAgreeOnTheBorrowedLocation(bool asyncSlot)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var type = HandBuiltModel.Struct("Value");
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var slot = new Method("Slot", integer, [Owned("g", type, OwnershipKind.Borrowed)], new MemberModifiers { IsAsync = asyncSlot }) { Body = HandBuiltModel.Block() };
        var answer = new Method("Answer", integer, [Owned("g", type, OwnershipKind.Borrowed)], new MemberModifiers { IsAsync = true }) { Body = HandBuiltModel.Block() };
        var diagnostics = new DiagnosticBag();

        Assert.Equal(!asyncSlot, AsyncLentLocations.RefusesSlot(slot, answer, diagnostics));

        if(asyncSlot)
        {
            Assert.Empty(diagnostics.ToImmutableArray());
        }
        else
        {
            var diagnostic = Assert.Single(diagnostics.ToImmutableArray());
            Assert.Equal(BackendDiagnostics.AsyncLenderUnavailable.Number, diagnostic.Number);
            Assert.Equal(new EnumValue("abstract member 'Slot' and its implementation pass a parameter by location differently"), diagnostic.Arguments[1]);
        }
    }
}