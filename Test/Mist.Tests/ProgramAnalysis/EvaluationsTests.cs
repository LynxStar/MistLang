using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class EvaluationsTests
{
    private static readonly MemberModifiers Supplied = new() { IsIntrinsic = true, IsReadonly = true };

    private readonly StructType number = new("Int32", "Standard", new Scope(null), null, null) { Modifiers = Supplied };
    private readonly ClassType text = new("String", "Standard", new Scope(null), null, null) { Modifiers = Supplied };
    private readonly StructType boolean = new("Boolean", "Standard", new Scope(null), null, null) { Modifiers = Supplied };
    private readonly ClassType holder = Class("Holder");

    [Fact]
    public void EveryKindTheWalkerVisitsHasARowAndNothingElseDoes()
    {
        var withoutARow = BodyWalker.Kinds.Except(Evaluations.Kinds).Select(type => type.Name).Order().ToList();
        var notWalked = Evaluations.Kinds.Except(BodyWalker.Kinds).Select(type => type.Name).Order().ToList();

        Assert.True(withoutARow.Count == 0, "Node kinds Evaluations has no row for: " + string.Join(", ", withoutARow));
        Assert.True(notWalked.Count == 0, "Evaluations rows for kinds BodyWalker does not walk: " + string.Join(", ", notWalked));
    }

    [Fact]
    public void AKindWithNoRowIsRefusedAndNotAnswered()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Evaluations.Of(new object()));

        Assert.Contains("no row for Object", thrown.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    public void ACastRunsCodeOnlyThroughAConversionTheLanguageDoesNotSupply(bool intrinsic, bool ambiguous, bool runs)
    {
        var conversion = Conversion(holder, holder, number, isImplicit: false, isIntrinsic: intrinsic);
        var functions = new List<ConversionFunction> { new(conversion, holder, number) };
        if(ambiguous)
        {
            functions.Add(new ConversionFunction(Conversion(holder, holder, number, isImplicit: false, isIntrinsic: intrinsic), holder, number));
        }

        var cast = new CastExpression(Node(), Local(holder), number, functions, number);
        var converted = new ImplicitConversionExpression(Node(), Local(holder), number, functions);

        Assert.Equal(runs, Evaluations.RunsCode(cast));
        Assert.Equal(runs, Evaluations.RunsCode(converted));
    }

    [Fact]
    public void ACastWithNoConversionRunsNothing()
    {
        Assert.Equal(Evaluated.Computed, Evaluations.Of(new CastExpression(Node(), Local(number), number, [], number)));
    }

    [Theory]
    [InlineData("auto on a class", false)]
    [InlineData("body on a class", true)]
    [InlineData("auto on an abstract type", true)]
    [InlineData("auto beside a written setter", true)]
    [InlineData("supplied", false)]
    public void AGetterRunsCodeUnlessItsPropertyOwnsItsStorage(string shape, bool runs)
    {
        var property = Declared(shape);
        var read = new MemberAccessExpression(Node(), Local(holder), property.Name, number, member: new PropertyResult(property, property.DeclaringType!, []));
        var tested = Subpattern(property);

        Assert.Equal(runs, Evaluations.Runs(property));
        Assert.Equal(runs, Evaluations.RunsCode(read));
        Assert.Equal(runs, Evaluations.RunsCode(new PropertyReferenceExpression(Node(), property)));
        Assert.Equal(runs, Evaluations.RunsCode(tested));
    }

    [Fact]
    public void AMemberThatIsOnlyNamedByItsPatternRunsNoGetter()
    {
        var property = Declared("body on a class");
        var named = new PropertySubpattern(Node(), property.Name, new CatchAllPattern(Node(), number, null), number, new PropertyResult(property, holder, []));

        Assert.False(Evaluations.RunsCode(named));
    }

    [Theory]
    [InlineData("body on a class", true)]
    [InlineData("auto on a class", false)]
    public void ATestAndASwitchAnswerForTheGettersTheirPatternsRun(string shape, bool runs)
    {
        var pattern = new PropertyPattern(Node(), holder, [Subpattern(Declared(shape))]);
        var test = new IsPatternExpression(Node(), Local(holder), pattern, boolean);
        var choice = new SwitchExpression(Node(), Local(holder), [new SwitchArm(Node(), pattern, null, Literal(number, 1L))], number);

        Assert.Equal(runs, Evaluations.RunsCode(test));
        Assert.Equal(runs, Evaluations.RunsCode(choice));
        Assert.False(Evaluations.RunsCode(pattern));
        Assert.Equal(runs, Evaluations.RunsCodeWithin(pattern));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AListPatternRunsTheCountAndTheIndexerItsTypeDeclares(bool supplied, bool runs)
    {
        var modifiers = supplied ? Supplied : default;
        var count = new Property("Count", number, modifiers) { DeclaringType = holder, Getter = supplied ? new PropertyAccessor() : new PropertyAccessor { Body = Block() } };
        var indexer = new Indexer(number, [new Parameter("at", number)], modifiers) { DeclaringType = holder, Getter = new PropertyAccessor() };
        var element = new ListPatternElement(new ComparisonPattern(Node(), number, ComparisonKind.Equal, Literal(number, 7L)), false, number);
        var list = new ListPattern(Node(), [element], holder) { Reads = new CountedIndexer(indexer, number, count) };

        Assert.Equal(runs, Evaluations.RunsCode(list));
        Assert.Equal(runs, Evaluations.RunsCode(new IsPatternExpression(Node(), Local(holder), list, boolean)));
        Assert.Equal(runs, Evaluations.RunsCode(new IndexExpression(Node(), Local(holder), Literal(number, 0L), number) { Indexer = indexer }));
    }

    [Fact]
    public void AListPatternOverStorageRunsNothing()
    {
        var element = new ListPatternElement(new ComparisonPattern(Node(), number, ComparisonKind.Equal, Literal(number, 7L)), false, number);

        Assert.False(Evaluations.RunsCode(new ListPattern(Node(), [element], holder)));
        Assert.False(Evaluations.RunsCode(new IndexExpression(Node(), Local(holder), Literal(number, 0L), number)));
    }

    [Fact]
    public void FormattingRunsCodeUnlessTheTypeFixesTheText()
    {
        var unseen = new TypeParameter("T", 0, new Scope(null), null);

        Assert.True(Evaluations.RunsCode(Interpolated(Local(unseen))));
        Assert.False(Evaluations.RunsCode(Interpolated(Local(text))));
        Assert.False(Evaluations.RunsCode(Interpolated(Local(number))));
        Assert.False(Evaluations.RunsCode(new InterpolatedStringExpression(Node(), [new InterpolatedStringText("plain")], text)));
        Assert.True(Evaluations.RunsCode(new BinaryExpression(Node(), Literal(text, ""), BinaryOperatorKind.Add, Local(unseen), text)));
        Assert.False(Evaluations.RunsCode(new BinaryExpression(Node(), Literal(text, ""), BinaryOperatorKind.Add, Local(text), text)));
        Assert.False(Evaluations.RunsCode(new BinaryExpression(Node(), Local(number), BinaryOperatorKind.Add, Local(number), number)));
    }

    [Fact]
    public void AnOperatorRunsCodeOnlyWhenTheProgramDeclaresIt()
    {
        var declared = new Operator(OperatorKind.Plus, number, [new Parameter("left", holder), new Parameter("right", holder)], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = holder,
        };
        var supplied = new Operator(OperatorKind.Plus, number, [new Parameter("left", number), new Parameter("right", number)], Supplied) { DeclaringType = number };

        Assert.True(Evaluations.RunsCode(new BinaryExpression(Node(), Local(holder), BinaryOperatorKind.Add, Local(holder), number) { Operator = declared }));
        Assert.False(Evaluations.RunsCode(new BinaryExpression(Node(), Local(number), BinaryOperatorKind.Add, Local(number), number) { Operator = supplied }));
        Assert.True(Evaluations.RunsCode(new UnaryExpression(Node(), UnaryOperatorKind.Negate, Local(holder), number) { Operator = declared }));
        Assert.False(Evaluations.RunsCode(new UnaryExpression(Node(), UnaryOperatorKind.Negate, Local(number), number)));
    }

    [Fact]
    public void ADefaultStaysTheSameOnlyWhenBuildingItRunsNothing()
    {
        var plain = new DefaultExpression(Node(), number);
        var open = new DefaultExpression(Node(), new TypeParameter("T", 0, new Scope(null), null));

        Assert.Equal(Evaluated.Fixed, Evaluations.Of(plain));
        Assert.True(Evaluations.StaysTheSame(plain));
        Assert.Equal(Evaluated.Runs, Evaluations.Of(open));
        Assert.False(Evaluations.StaysTheSame(open));
    }

    [Fact]
    public void ANameStaysTheSameButIsNotFixedAndStorageIsNeither()
    {
        var field = new Field("State", number, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = holder };
        var stored = new FieldReferenceExpression(Node(), field);
        var negative = new UnaryExpression(Node(), UnaryOperatorKind.Negate, Literal(number, 1L), number);

        Assert.Equal(Evaluated.Named, Evaluations.Of(Local(number)));
        Assert.Equal(Evaluated.Named, Evaluations.Of(new ThisExpression(Node(), holder)));
        Assert.True(Evaluations.StaysTheSame(Local(number)));
        Assert.False(Evaluations.IsFixed(Local(number)));
        Assert.True(Evaluations.IsFixed(Literal(number, 1L)));
        Assert.True(Evaluations.IsFixed(negative));
        Assert.Equal(Evaluated.Computed, Evaluations.Of(negative));
        Assert.Equal(Evaluated.Computed, Evaluations.Of(stored));
        Assert.False(Evaluations.StaysTheSame(stored));
    }

    private Property Declared(string shape)
    {
        MemberType declaring = shape == "auto on an abstract type" ? new AbstractType("IHolder", "Probe", new Scope(null), null, null) : holder;
        var auto = new PropertyAccessor { IsAuto = true };

        return new Property("Next", number, shape == "supplied" ? Supplied : default)
        {
            DeclaringType = declaring,
            Getter = shape == "body on a class" ? new PropertyAccessor { Body = Block() } : shape == "supplied" ? new PropertyAccessor() : auto,
            Setter = shape == "auto beside a written setter" ? new PropertyAccessor { Body = Block() } : null,
        };
    }

    private PropertySubpattern Subpattern(Property property)
    {
        var equals = new ComparisonPattern(Node(), number, ComparisonKind.Equal, Literal(number, 1L));
        return new PropertySubpattern(Node(), property.Name, equals, number, new PropertyResult(property, property.DeclaringType!, []));
    }

    private InterpolatedStringExpression Interpolated(Expression hole)
    {
        return new InterpolatedStringExpression(Node(), [new InterpolatedStringText("value "), new InterpolatedStringHole(hole)], text);
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(Node(), new LocalVariable("value", type));
    }
}