using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ConstructorClosingValueTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ConstructorConstraintsReportTheClosingThatNamesNoSingleValueOnce(bool parameterized, bool multiple)
    {
        var fragment = new DeclarationFragments();
        var slots = new HandBuiltSlots();
        var product = fragment.Class("Ring<>");
        _ = HandBuiltSlots.Generic(product, "Capacity", slots.Int);
        var maker = fragment.Class("Maker<>");
        var parameter = DeclarationFragments.Parameter(maker, maker.Scope, "T");
        IReadOnlyList<IMistType> signature = parameterized ? [slots.Int] : [];
        parameter.ConstraintsList.Add(new ConstructorConstraint(signature));

        if(parameterized)
        {
            product.ConstructorsList.Add(new Constructor("Ring", product, [new Parameter("tag", slots.Int)],
                new MemberModifiers { Accessibility = Accessibility.Public })
            { DeclaringType = product });
        }

        if(multiple)
        {
            parameter.ConstraintsList.Add(new ConstructorConstraint([]));
            product.ConstructorsList.Add(new Constructor("Ring", product, [], new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = product,
            });
        }

        var refinement = slots.Refinements.Built.Interner.GetOrCreateRefinement(
            slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), slots.Int);
        var registry = fragment.Built.Model.ConstructorConstraintClosures;
        registry.RecordType(maker, [slots.Closed(product, refinement)], HandBuiltModel.Node(55));
        registry.RecordType(maker, [slots.Closed(product, slots.Literal(15))], HandBuiltModel.Node(65));

        var finding = Assert.Single(fragment.Run(new ConstraintAnalyzer()));

        Assert.Equal(ProgramModelDiagnostics.ClosingHasNoValue.Number, finding.Number);
        Assert.Equal(56, finding.Position().Start.Column);
        Assert.Contains("'Ring<Range>' names no single value of 'Capacity'", finding.Message, StringComparison.Ordinal);
    }
}