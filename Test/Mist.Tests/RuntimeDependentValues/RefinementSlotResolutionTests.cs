using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// A name written in a dependent slot (runtime-dependent-values Requirements 5.3 and 5.4): a value in scope wins and
/// is handed to the body's value binder; otherwise the name is a type, and a refinement of the slot's domain becomes
/// the refinement slot argument while any other type stays the type it names, refused as before.
/// </summary>
[Trait("Tier", "1")]
public sealed class RefinementSlotResolutionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly BindingFragments f = new();
    private readonly MemberType cell;
    private readonly TypeParameter slot;
    private readonly RefinedType range;

    public RefinementSlotResolutionTests()
    {
        cell = HandBuiltSlots.Generic(HandBuiltModel.Class("Cell<>"), "N", slots.ZeroOrPositive);
        slot = cell.TypeParametersList[0];
        range = slots.Refinements.Between(slots.Int, 11L, 29L, "Range");
    }

    private RefinementArgument? Argument(IMistType written, TypeParameter? to = null)
    {
        return RefinementClosings.Argument(written, to ?? slot, slots.Refinements.Built.Interner);
    }

    [Fact]
    public void ARefinementOfTheDomainBecomesTheRefinementSlotArgument()
    {
        var argument = Argument(range);

        Assert.NotNull(argument);
        Assert.Same(range, argument.Refinement);
        Assert.Same(slots.ZeroOrPositive, argument.Contract);
        Assert.Same(slots.Int, argument.Domain);
        Assert.Equal("Cell<Range>", TypeDisplay.Mist(slots.Closed(cell, argument)));
        Assert.Same(argument, Argument(range));
        Assert.Null(RefinementAnalyzer.DomainFinding(slot, argument));
    }

    [Fact]
    public void ATypeThatIsNoRefinementOfTheDomainsPrimitiveStaysTheTypeAndIsRefusedAsBefore()
    {
        Assert.Null(Argument(slots.Int));
        Assert.Null(Argument(slots.Refinements.String));
        Assert.Null(Argument(slots.Refinements.Regex("[a-z]+", "Word")));
        Assert.Same(ProgramAnalysisDiagnostics.DependentArgumentNotAssignable, RefinementAnalyzer.DomainFinding(slot, slots.Int));
        Assert.Same(ProgramAnalysisDiagnostics.DependentArgumentNotAssignable, RefinementAnalyzer.DomainFinding(slot, slots.Refinements.String));
    }

    [Fact]
    public void ARefinementOutsideTheDomainIsRefusedAsBefore()
    {
        var negative = Argument(slots.Refinements.Refine(slots.Int, ComparisonKind.LessThan, 0L, "Neg"));

        Assert.NotNull(negative);
        Assert.Same(ProgramAnalysisDiagnostics.DependentArgumentNotAssignable, RefinementAnalyzer.DomainFinding(slot, negative));
    }

    [Fact]
    public void AMethodsOwnSlotKeepsTheTypeItNames()
    {
        var method = new Method("Pick", slots.Int, [], new MemberModifiers());
        var own = new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = slots.ZeroOrPositive, DeclaringMethod = method };

        Assert.Null(Argument(range, own));
    }

    [Fact]
    public void AValuesNameIsBoundAsAValue()
    {
        _ = f.Local("n", f.Built.Type("Int32"));
        var values = new Recording();

        var bound = Resolve("n", values);

        Assert.Same(Recording.Value, bound);
        Assert.Equal(["n"], values.Bound);
    }

    [Fact]
    public void ANameThatIsBothAValueAndATypeIsBoundAsTheValue()
    {
        f.Register(f.Built.Type("Small"));
        _ = f.Local("Small", f.Built.Type("Int32"));
        var values = new Recording();

        var bound = Resolve("Small", values);

        Assert.Same(Recording.Value, bound);
        Assert.Equal(["Small"], values.Bound);
    }

    [Fact]
    public void ATypesNameAndAQualifiedNameWhoseFirstPartIsNoValueAreLeftToTheType()
    {
        f.Register(f.Built.Type("Small"));
        _ = f.Local("Small", f.Built.Type("Int32"));
        var values = new Recording();
        var qualified = BindingFragments.Name("Probe");
        qualified.IDENTIFIERs = [BindingFragments.Token("Small")];

        Assert.Null(f.Builder.Resolver.WithValues(values, () => f.Builder.Resolver.SlotValue(qualified, qualified, Slot(), f.Scope, returnParameters: null)));
        Assert.Null(Resolve("Range", values));
        Assert.Empty(values.Bound);
    }

    private TypeParameter Slot()
    {
        return new TypeParameter("N", 0, new Scope(null), null) { IsDependent = true, Domain = f.Built.Type("Int32") };
    }

    private IMistType? Resolve(string name, ISlotValueBinder values)
    {
        var written = BindingFragments.Name(name);

        return f.Builder.Resolver.WithValues(values, () => f.Builder.Resolver.SlotValue(written, written, Slot(), f.Scope, returnParameters: null));
    }

    private sealed class Recording : ISlotValueBinder
    {
        public static readonly IMistType Value = UnknownType.Instance;

        public List<string> Bound { get; } = [];

        public IMistType? Bind(QualifiedIdentifierNode name, TypeParameter slot)
        {
            Bound.Add(name.IDENTIFIER.Lexeme);
            return Value;
        }
    }
}