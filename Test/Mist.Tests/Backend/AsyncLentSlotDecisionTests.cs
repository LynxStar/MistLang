using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class AsyncLentSlotDecisionTests
{
    [Theory]
    [InlineData("method", true)]
    [InlineData("constructor", true)]
    [InlineData("base", false)]
    [InlineData("this", false)]
    [InlineData("operator", false)]
    [InlineData("conversion", false)]
    public void OnlyAsyncMembersThatCanLendTheOriginalTakeACell(string form, bool expected)
    {
        var type = HandBuiltModel.OwnedStruct("Gauge");
        var parameter = Owned("g", type, OwnershipKind.Borrowed);
        var modifiers = new MemberModifiers { IsAsync = true };
        var member = form switch
        {
            "method" => new Method("Tune", type, [parameter], modifiers) { Body = HandBuiltModel.Block() },
            "operator" => new Operator(OperatorKind.Minus, type, [parameter], modifiers) { Body = HandBuiltModel.Block() },
            "conversion" => new CastOperator(new HandBuiltModel().Type("Int32"), parameter, false, modifiers) { Body = HandBuiltModel.Block() },
            "base" => new Constructor("Derived", type, [parameter], modifiers) { Body = HandBuiltModel.Block(), ChainKind = ConstructorChainKind.Base },
            "this" => new Constructor("Gauge", type, [parameter], modifiers) { Body = HandBuiltModel.Block(), ChainKind = ConstructorChainKind.This },
            _ => new Constructor("Gauge", type, [parameter], modifiers) { Body = HandBuiltModel.Block() },
        };

        Assert.Equal(expected, AsyncLentLocations.TakesCell(member, parameter));
    }

    [Theory]
    [InlineData("type parameter", "borrowed", false, true)]
    [InlineData("type parameter", "borrowed", true, false)]
    [InlineData("type parameter", "frozen", false, false)]
    [InlineData("type parameter", "readonly ref", false, true)]
    [InlineData("linear type parameter", "borrowed", true, true)]
    [InlineData("affine type parameter", "borrowed", true, true)]
    [InlineData("owned type parameter", "borrowed", true, false)]
    public void AsyncTransportRetainsGenericStorageWhenCopyingIsForbidden(string shape, string tier, bool asynchronous, bool expected)
    {
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type(shape), tier);
        var method = new Method("Use", parameter.Type, [parameter], new MemberModifiers { IsAsync = asynchronous });

        Assert.Equal(expected, AsyncLentLocations.PassesLocation(method, parameter));
    }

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