using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class BorrowedArrayTypeTests
{
    [Fact]
    public void OwnedAndBorrowedClosingsHaveDistinctIdentitiesAndCannotConvertInEitherDirection()
    {
        var f = new OwnedSlotFragments();
        var definition = f.Model.Type("Array<,>");
        var size = new LiftedType(f.Int32, 1);
        var borrowed = f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Borrowed);
        var lender = new ConstructedType(definition, [f.Ticket, size]);
        var holder = new ConstructedType(definition, [borrowed, size]);
        var equal = new ConstructedType(definition, [borrowed, size]);

        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(holder, equal));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(lender, holder));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(holder, lender));
    }

    [Fact]
    public void AnErasedRuntimeTypeTestCannotSupplyAMissingLease()
    {
        var f = new OwnedSlotFragments();
        var qualified = f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Borrowed);
        var holder = new ConstructedType(f.Model.Type("Array<,>"), [qualified, new LiftedType(f.Int32, 1)]);
        var test = new TypeTestPattern(HandBuiltModel.Node(), holder, null);

        Assert.Same(Mist.Common.Diagnostics.ProgramAnalysisDiagnostics.UntestableElementQualification,
            PatternAnalyzer.TypeFinding(test, UnknownType.Instance, f.Model.Interner));
        Assert.Null(PatternAnalyzer.TypeFinding(test, holder, f.Model.Interner));
    }
}