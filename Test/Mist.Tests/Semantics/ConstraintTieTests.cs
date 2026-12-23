using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

/// <summary>
/// Overloads apart only in their constraints tie where the argument satisfies both (method-overloading Requirement 4.1),
/// however alike the constraints are spelled.
/// </summary>
[Trait("Tier", "1")]
public sealed class ConstraintTieTests
{
    private readonly HandBuiltModel built = new();
    private readonly ClassType owner = HandBuiltModel.Class("Q");
    private readonly AbstractType first = new("IFoo", "A", new Scope(null), null, null);
    private readonly AbstractType second = new("IFoo", "B", new Scope(null), null, null);
    private readonly ClassType both = HandBuiltModel.Class("Both");

    public ConstraintTieTests()
    {
        both.BaseAbstractTypes.AddRange([first, second]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConstraintsThatShareOnlyASimpleNameAreAmbiguousInEitherOrder(bool swapped)
    {
        Method[] tied = [Declare(new TypeConstraint(swapped ? second : first)), Declare(new TypeConstraint(swapped ? first : second))];

        var choice = Select(tied, both);

        Assert.Null(choice.Selected);
        Assert.Equal(tied, choice.Ambiguous);
        Assert.Contains(swapped ? "(T) where T : B.IFoo, (T) where T : A.IFoo" : "(T) where T : A.IFoo, (T) where T : B.IFoo", Reported(choice, tied), StringComparison.Ordinal);
    }

    [Fact]
    public void ConstructorConstraintsAreToldApartByTheirParameters()
    {
        var (number, text) = (built.Type("Int32"), built.Type("String"));
        both.ConstructorsList.AddRange([Constructor(number), Constructor(text)]);
        Method[] tied = [Declare(new ConstructorConstraint([number])), Declare(new ConstructorConstraint([text]))];

        var choice = Select(tied, both);

        Assert.Equal(tied, choice.Ambiguous);
        Assert.Contains("(T) where T : new(int), (T) where T : new(string)", Reported(choice, tied), StringComparison.Ordinal);
    }

    [Fact]
    public void AnArgumentThatBreaksOneConstraintSelectsTheOther()
    {
        var only = HandBuiltModel.Class("Only");
        only.BaseAbstractTypes.Add(second);
        Method[] candidates = [Declare(new TypeConstraint(first)), Declare(new TypeConstraint(second))];

        Assert.Same(candidates[1], Select(candidates, only).Selected);
    }

    private Method Declare(TypeParameterConstraint constraint)
    {
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(constraint);
        var method = DeclarationFragments.Method(owner, "F", built.Type("String"), item);
        method.TypeParametersList.Add(item);
        method.ConstraintOverloadName = $"F{owner.MethodsList.Count}";
        return method;
    }

    private Constructor Constructor(IMistType parameter)
    {
        return new Constructor("Both", both, [new Parameter("value", parameter)], DeclarationFragments.Public) { DeclaringType = both };
    }

    private OverloadChoice<Method> Select(Method[] candidates, IMistType argument)
    {
        return OverloadResolution.Select(candidates, [HandBuiltModel.Literal(argument)], null, null, built.Interner);
    }

    private static string Reported(OverloadChoice<Method> choice, Method[] candidates)
    {
        var diagnostics = new DiagnosticBag();
        OverloadFailure.Report(choice, candidates, [], "method 'F'", HandBuiltModel.Node(), diagnostics);
        var reported = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0386", reported.Number.Value);
        return reported.Message;
    }
}