using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed partial class ConvertedViewCopyTests
{
    private const string Opened = " : Probe.Base<dynamic>";

    private const string Nominal = " : Probe.Base<Probe.Box<object>>";

    [Theory]
    [InlineData("tuple", "a named pair", " : Probe.Base<(int a, int b)>")]
    [InlineData("lambda", "a named pair", " : Probe.Base<(int a, int b)>")]
    [InlineData("tuple", "a refined number", " : Probe.Base<int>")]
    [InlineData("tuple", "an optional class", " : Probe.Base<Other?>")]
    [InlineData("tuple", "a sized array", " : Probe.Base<int[]>")]
    [InlineData("tuple", "a pure function", " : Probe.Base<System.Func<int, int>>")]
    public void ABaseThatStaysGenericForAnotherClosingTakesTheViewAsDynamicAndLeavesThatClosingAlone(string handed, string other, string written)
    {
        var derived = Chain(parent, handed);
        HoldAnother(true);
        var beside = Named("K", slots.Closed(parent, Filler(other)));

        Assert.Equal((Opened, written), (Bases(derived), Bases(beside)));
    }

    [Theory]
    [InlineData("a constructor")]
    [InlineData("a field")]
    public void AValueReadFromAnOpenedBaseIsWrittenInItsTypeWhereCSharpTakesTheTypeFromTheValue(string handed)
    {
        var gem = HandBuiltModel.Class("Gem");
        var derived = Handed(handed);
        _ = Named("K", slots.Closed(parent, Filler("a named pair")));
        var read = Read(Held(parent.TypeParametersList[0]), new Field("N", gem, default, default) { DeclaringType = box });
        var test = new IsPatternExpression(HandBuiltModel.Node(), read, PatternFragments.Any(gem, new LocalVariable("x", gem)), slots.Int);
        Runs(derived, test);

        Assert.Equal(Opened, Bases(derived));

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal("(Gem)this.V.N is var x", BodyEmitter.Render(test, new DiagnosticBag()));
    }

    [Fact]
    public void ABaseIsNotOpenedWhereItIsCopiedOrTheProgramHoldsNoOtherClosingOfTheView()
    {
        var derived = Chain(parent, "tuple");
        var beside = Named("K", slots.Closed(parent, Filler("a named pair")));

        Assert.Equal(Nominal, Bases(derived));

        HoldAnother(true);
        beside.BaseType = null;
        _ = unit.Types.Remove(beside);

        Assert.Equal(Opened, Bases(derived));
    }

    [Theory]
    [InlineData("stores its parameter", true)]
    [InlineData("tests a value against its parameter", false)]
    [InlineData("tests a value against another type", true)]
    [InlineData("converts to its parameter", false)]
    [InlineData("reads its parameter's default", false)]
    [InlineData("names its parameter", false)]
    [InlineData("holds static storage", false)]
    [InlineData("constrains its parameter", false)]
    [InlineData("derives from another generic over its parameter", true)]
    [InlineData("derives from another generic over a class of its parameter", false)]
    [InlineData("derives from another generic that names its parameter", false)]
    [InlineData("derives from a library generic over its parameter", false)]
    public void ABaseIsOpenedOnlyWhereItsBodiesNeverAskWhatItsParameterIs(string body, bool opened)
    {
        var derived = Unshared();
        var element = parent.TypeParametersList[0];
        var other = HandBuiltRefinements.Local(UnknownType.Instance, "o");

        switch(body)
        {
            case "holds static storage":
                parent.FieldsList.Add(new Field("S", slots.Int, default, new MemberModifiers { IsStatic = true }) { DeclaringType = parent });
                break;
            case "constrains its parameter":
                element.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Bound")));
                break;
            case "derives from another generic over its parameter" or "derives from another generic over a class of its parameter" or "derives from another generic that names its parameter" or "derives from a library generic over its parameter":
                var root = Generic("Root<>");
                root.Assembly = body.Contains("library", StringComparison.Ordinal) ? new MistAssembly("System.Runtime", MistAssemblyKind.Ambient) : root.Assembly;
                parent.BaseType = slots.Closed(root, body.Contains("class", StringComparison.Ordinal) ? slots.Closed(box, element) : element);
                if(body.Contains("names", StringComparison.Ordinal))
                {
                    Runs(root, new TypeLiteralExpression(HandBuiltModel.Node(), root.TypeParametersList[0], slots.Int));
                }

                break;
            default:
                Runs(parent, body switch
                {
                    "stores its parameter" => HandBuiltRefinements.Assign(HandBuiltRefinements.Local(element, "v"), HandBuiltRefinements.Local(element, "k")),
                    "tests a value against its parameter" => new IsPatternExpression(HandBuiltModel.Node(), other, PatternFragments.Test(element), slots.Int),
                    "tests a value against another type" => new IsPatternExpression(HandBuiltModel.Node(), other, PatternFragments.Test(slots.Int), slots.Int),
                    "converts to its parameter" => new CastExpression(HandBuiltModel.Node(), other, element, [], element),
                    "reads its parameter's default" => new DefaultExpression(HandBuiltModel.Node(), element),
                    _ => new TypeLiteralExpression(HandBuiltModel.Node(), element, slots.Int),
                });
                break;
        }

        Assert.Equal(opened ? Opened : Nominal, Bases(derived));
    }

    [Fact]
    public void AnOpenedBaseOpensTheGenericItDerivesFromForEveryClassButPassesItsOtherParametersOnAsTheyAre()
    {
        var derived = Unshared();
        var root = Generic("Root<>");
        parent.BaseType = slots.Closed(root, parent.TypeParametersList[0]);
        var beside = Named("M", slots.Closed(root, view));

        Assert.Equal((Opened, " : Probe.Root<dynamic>", " : Probe.Root<T>"), (Bases(derived), Bases(beside), Bases(parent)));

        var second = new TypeParameter("V", 1, parent.Scope, parent);
        parent.TypeParametersList.Add(second);
        parent.BaseType = slots.Closed(root, second);
        derived.BaseType = slots.Closed(parent, view, slots.Int);
        _ = slots.Closed(parent, Filler("a named pair"), slots.Int);

        Assert.Equal((" : Probe.Base<dynamic, int>", " : Probe.Root<Probe.Box<object>>"), (Bases(derived), Bases(beside)));
    }

    [Theory]
    [InlineData("tests for the closing", false)]
    [InlineData("tests for another closing", true)]
    [InlineData("tests for a tuple of the closing", false)]
    [InlineData("constrains a method to the closing", false)]
    [InlineData("constrains a method to another closing", true)]
    [InlineData("implements an abstract over the closing", false)]
    [InlineData("calls a method closed with the closing", false)]
    public void ABaseIsOpenedOnlyWhereNothingElseNamesTheClosing(string mention, bool opened)
    {
        var derived = Unshared();
        var program = Registered("Program");
        var closing = slots.Closed(parent, mention.Contains("another", StringComparison.Ordinal) ? slots.Int : view);

        switch(mention)
        {
            case "constrains a method to the closing" or "constrains a method to another closing":
                var constrained = Inferring(program);
                constrained.TypeParametersList[0].ConstraintsList.Add(new TypeConstraint(closing));
                program.MethodsList.Add(constrained);
                break;
            case "implements an abstract over the closing":
                program.BaseAbstractTypes.Add(slots.Closed(Sight(), closing));
                break;
            case "calls a method closed with the closing":
                slots.Refinements.Built.Model.GenericCalls.Record(Inferring(program), [closing]);
                break;
            default:
                IMistType tested = mention.Contains("tuple", StringComparison.Ordinal) ? new TupleType([closing, slots.Int]) : closing;
                Runs(program, new IsPatternExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "o"), PatternFragments.Test(tested), slots.Int));
                break;
        }

        Assert.Equal(opened ? Opened : Nominal, Bases(derived));
    }

    [Theory]
    [InlineData(true, "MistClosing<dynamic>.Plain")]
    [InlineData(false, "MistClosing<Probe.Box<object>>.Plain")]
    public void ABaseTakesTheWitnessOfTheClosingItIsOpenedOrLeftWith(bool opened, string witness)
    {
        var derived = Unshared();

        if(!opened)
        {
            parent.FieldsList.Add(new Field("S", slots.Int, default, new MemberModifiers { IsStatic = true }) { DeclaringType = parent });
        }

        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([parent.TypeParametersList[0]]);

        Assert.Equal([witness], BodyEmitter.BaseSlotValues(derived.BaseType, new DiagnosticBag()));
    }

    private ClassType Unshared()
    {
        var derived = Chain(parent, "tuple");
        HoldAnother(true);
        _ = slots.Closed(parent, Filler("a named pair"));
        return derived;
    }

    private string Bases(ClassType derived)
    {
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        return TypeBaseList.Emit(derived, "H", [], []);
    }
}