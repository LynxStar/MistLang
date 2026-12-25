using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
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
    private readonly ClassType systemEnum = new("Enum", "System", null, null, null) { Assembly = MistAssembly.Ambient, IsAbstract = true };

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMistEnumTakesTheEnumBoundOnlyWhereNoOtherOverloadDoes(bool rival)
    {
        var mode = MistEnum(null);
        var system = Declare(new TypeConstraint(systemEnum));
        var other = Declare(rival ? new KeywordConstraint(TypeParameterConstraintKind.Struct) : new TypeConstraint(first));

        Assert.Same(rival ? other : system, Select([system, other], mode).Selected);
    }

    [Fact]
    public void AnEnumTheTargetCannotHoldLeavesTheReasonWithTheChoice()
    {
        var mode = MistEnum("it is computed");
        Method[] candidates = [Declare(new TypeConstraint(systemEnum)), Declare(new TypeConstraint(first))];

        var choice = Select(candidates, mode);

        Assert.Null(choice.Selected);
        Assert.Equal(new EnumBoundRefusal(mode, systemEnum, candidates[0].TypeParametersList[0], "it is computed"), choice.RefusedEnum);
    }

    [Fact]
    public void ARefusedEnumIsReportedWithItsReason()
    {
        var candidate = Declare(new TypeConstraint(systemEnum));
        var choice = new OverloadChoice<Method>
        {
            Selected = null,
            Unresolvable = [candidate],
            RefusedEnum = new EnumBoundRefusal(MistEnum(null), systemEnum, candidate.TypeParametersList[0], "it is computed"),
        };
        var diagnostics = new DiagnosticBag();

        OverloadFailure.Report(choice, [candidate], [], "method 'F'", HandBuiltModel.Node(), diagnostics);

        var reported = Assert.Single(diagnostics.ToImmutableArray());
        Assert.Equal("MIST0178", reported.Number.Value);
        Assert.EndsWith("because it is computed.", reported.Message, StringComparison.Ordinal);
    }

    private EnumType MistEnum(string? obstacle)
    {
        var mode = HandBuiltModel.Enum("Mode", built.Type("Int32"));
        mode.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        mode.WhyNotAmbient = () => obstacle;
        return mode;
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