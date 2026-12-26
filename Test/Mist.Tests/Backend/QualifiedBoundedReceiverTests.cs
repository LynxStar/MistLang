using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class QualifiedBoundedReceiverTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallOnAParameterBoundedByTheClassNamesItsQualifiedMember(bool nested)
    {
        var shape = Shape();
        var qualified = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var bound = Bounded("W", shape.Concrete);
        var sink = Local(nested ? Bounded("X", bound) : bound);
        var node = HandBuiltModel.Node();
        var call = new InvocationExpression(node, new MemberAccessExpression(node, sink, "Pick", shape.Integer), [], shape.Integer, shape.Slot, []);
        var group = new FunctionReferenceExpression(node, sink, shape.Slot, new FunctionType([], shape.Integer));
        var diagnostics = new DiagnosticBag();

        Assert.Equal($"sink.{QualifiedCall.HiddenName(qualified)}()", BodyEmitter.Render(call, diagnostics));
        Assert.Equal($"sink.{QualifiedCall.HiddenName(qualified)}", BodyEmitter.Render(group, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    public void APropertyOfAParameterBoundedByTheClassNamesItsQualifiedMember()
    {
        var shape = Shape();
        var slot = new Property("Count", shape.Integer, DeclarationFragments.Public) { DeclaringType = shape.Contract, Getter = new PropertyAccessor() };
        shape.Contract.PropertiesList.Add(slot);
        var qualified = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfInt, "Count", shape.Integer);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Local(Bounded("W", shape.Concrete)), "Count", shape.Integer,
            member: new PropertyResult(slot, shape.OfInt, []));

        Assert.Equal($"sink.{QualifiedCall.HiddenName(qualified)}", BodyEmitter.Render(read, new DiagnosticBag()));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AQualifiedPropertySharesItsHiddenNameWithNoQualifiedMethodOfItsName()
    {
        var shape = Shape();
        var other = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfInt, "Count", shape.Integer);
        var alone = QualifiedCall.HiddenName(other);
        object[] members =
        [
            QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfInt, "Pick", shape.Integer),
            QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfText, "Pick", shape.Integer),
            QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer),
            QualifiedFixture.Qualified(shape.Concrete, shape.OfText, "Pick", shape.Integer),
        ];

        Assert.Distinct(members.Select(QualifiedCall.HiddenName));
        Assert.Equal(alone, QualifiedCall.HiddenName(other));
    }

    [Fact]
    public void AParameterAlsoBoundedByTheAbstractDispatchesThroughIt()
    {
        var shape = Shape();
        _ = QualifiedFixture.Qualified(shape.Concrete, shape.OfInt, "Pick", shape.Integer);
        var child = shape.Fragment.Abstract("IChild");
        child.BaseAbstractTypes.Add(shape.OfInt);

        Assert.Null(QualifiedCall.Name(Bounded("W", shape.Concrete, shape.OfInt), shape.Slot));
        Assert.Null(QualifiedCall.Name(Bounded("W", shape.Concrete, child), shape.Slot));
        Assert.NotNull(QualifiedCall.Name(Bounded("W", shape.Concrete, shape.Fragment.Abstract("IOther")), shape.Slot));
    }

    [Theory]
    [InlineData(false, "((Refusal.IG<int>)sink).Pick()", "((Refusal.IG<int>)sink).Count", "sink[((Refusal.IG<int>)sink).Count - 1]")]
    [InlineData(true, "sink.__Pick_Value0()", "sink.__Count_Value0", "sink[sink.__Count_Value0 - 1]")]
    public void ACopyClosingTheParameterReachesTheClosingItsConstraintNames(bool structure, string called, string read, string indexed)
    {
        var shape = new QualifiedFixture();
        var slot = Count(shape);
        ConcreteType argument = structure ? new StructType("Value", "Refusal", null, null, null) : shape.Concrete;
        if(structure)
        {
            argument.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        }

        foreach(var closing in new[] { shape.OfInt, shape.OfText })
        {
            _ = QualifiedFixture.Qualified(argument, closing, "Pick", ReferenceEquals(closing, shape.OfInt) ? shape.Integer : shape.Text);
            _ = QualifiedFixture.QualifiedProperty(argument, closing, "Count", shape.Integer);
        }

        var item = Bounded("W", shape.OfInt);
        var (call, count, last) = Reads(shape, slot, item);

        Assert.Equal(("sink.Pick()", "sink.Count", "sink[^1]"), (Render(call), Render(count), Render(last)));
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));
        Assert.Equal((called, read, indexed), (Render(call), Render(count), Render(last)));
    }

    [Theory]
    [InlineData(false, "((Refusal.IG<int>)__e1).Count is 2", "((Refusal.IG<int>)__e1).Count is var")]
    [InlineData(true, "{ __Count_Value0: 2 }", "__e1.__Count_Value0 is var")]
    public void ACopysPatternReadsTheMemberOfTheClosingItsConstraintNames(bool structure, string read, string counted)
    {
        var shape = new QualifiedFixture();
        var slot = Count(shape);
        ConcreteType argument = structure ? new StructType("Value", "Refusal", null, null, null) : shape.Concrete;
        if(structure)
        {
            argument.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        }

        _ = QualifiedFixture.QualifiedProperty(argument, shape.OfInt, "Count", shape.Integer);
        var item = Bounded("W", shape.OfInt);
        var node = HandBuiltModel.Node();
        var member = new PropertyResult(slot, shape.OfInt, []);
        var two = new ComparisonPattern(node, shape.Integer, ComparisonKind.Equal, HandBuiltModel.Literal(shape.Integer, 2L));
        var clause = new PropertyPattern(node, item, [new PropertySubpattern(node, "Count", two, shape.Integer, member)]);
        var list = new ListPattern(node, [new ListPatternElement(two, false, shape.Integer)], item) { CountMember = member };

        Assert.DoesNotContain("(Refusal.IG<int>)", Matched(item, clause) + Matched(item, list), StringComparison.Ordinal);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));
        Assert.Contains(read, Matched(item, clause), StringComparison.Ordinal);
        Assert.Contains(counted, Matched(item, list), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopysSwitchReadsTheMemberOfOneClosingOnce(bool sequential)
    {
        var shape = new QualifiedFixture();
        var slot = Count(shape);
        _ = QualifiedFixture.QualifiedProperty(shape.Concrete, shape.OfInt, "Count", shape.Integer);
        var (node, copied) = (HandBuiltModel.Node(), DeclarationFragments.Method(HandBuiltModel.Class("Program"), "Run", shape.Integer));
        var item = Bounded("W", shape.OfInt);
        copied.TypeParametersList.Add(item);
        var arms = new[] { 2L, 3L }.Select(count => new SwitchArm(node, new PropertyPattern(node, item, [new PropertySubpattern(node, "Count",
            new ComparisonPattern(node, shape.Integer, ComparisonKind.Equal, HandBuiltModel.Literal(shape.Integer, count)), shape.Integer, new PropertyResult(slot, shape.OfInt, []))]),
            null, HandBuiltModel.Literal(shape.Integer, count))).ToList();
        using var copy = TypeEmitter.Specializing(copied, [shape.Concrete]);

        var choice = new SwitchExpression(node, Local(item), arms, shape.Integer);
        if(!sequential)
        {
            var emitted = PropertyPatternEmissionTests.Emit(choice);
            Assert.Equal(2, emitted.Split("(__e1 = true) ? __e2 = ((Refusal.IG<int>)").Length - 1);
            return;
        }

        BodyEmitter.ResetTemporaries();
        using var patterns = LocalNames.EnterPatterns();
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitSequentialArms(choice, (_, _) => writer.WriteLine("_ = 0;"), writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        var code = writer.ToString();
        Assert.Equal(2, code.Split("(__e3 = true) ? __e4 = ((Refusal.IG<int>)").Length - 1);
    }

    private static string Matched(IMistType tested, Pattern pattern)
    {
        return PropertyPatternEmissionTests.Emit(new IsPatternExpression(HandBuiltModel.Node(), Local(tested), pattern, HandBuiltModel.Class("Boolean")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyReachesThePlainMemberAnsweringTheClosingBesideAQualifiedOne(bool structure)
    {
        var shape = new QualifiedFixture();
        ConcreteType argument = structure ? new StructType("Value", "Refusal", null, null, null) : shape.Concrete;
        if(structure)
        {
            argument.BaseAbstractTypes.AddRange([shape.OfInt, shape.OfText]);
        }

        _ = QualifiedFixture.Qualified(argument, shape.OfText, "Pick", shape.Text);
        var plain = DeclarationFragments.Method(argument, "Pick", shape.Integer);
        var item = Bounded("W", shape.OfInt);
        var (call, _, _) = Reads(shape, Count(shape), item);
        using var names = OverloadNames.Enter([argument.MethodsList]);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));

        Assert.NotNull(OverloadNames.Of(plain));
        Assert.Equal(structure ? $"sink.{OverloadNames.Of(plain)}()" : "((Refusal.IG<int>)sink).Pick()", Render(call));
    }

    [Theory]
    [InlineData("two closings", true)]
    [InlineData("a hiding member", true)]
    [InlineData("one closing", false)]
    [InlineData("the closing itself", false)]
    public void ACopyClosingTheParameterToAnAbstractNamesTheClosingOnlyBesideARival(string reached, bool cast)
    {
        var shape = new QualifiedFixture();
        var slot = Count(shape);
        var wider = shape.Fragment.Abstract("IWider");
        wider.BaseAbstractTypes.Add(shape.OfInt);
        if(reached == "two closings")
        {
            wider.BaseAbstractTypes.Add(shape.OfText);
        }
        else if(reached == "a hiding member")
        {
            _ = DeclarationFragments.Method(wider, "Pick", shape.Text);
            wider.PropertiesList.Add(new Property("Count", shape.Text, DeclarationFragments.Public) { DeclaringType = wider, Getter = new PropertyAccessor() });
        }

        var item = Bounded("W", shape.OfInt);
        var (call, count, last) = Reads(shape, slot, item);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [reached == "the closing itself" ? shape.OfInt : wider]));

        Assert.Equal(
            cast ? ("((Refusal.IG<int>)sink).Pick()", "((Refusal.IG<int>)sink).Count", "sink[((Refusal.IG<int>)sink).Count - 1]")
                : ("sink.Pick()", "sink.Count", "sink[^1]"),
            (Render(call), Render(count), Render(last)));
    }

    [Theory]
    [InlineData("two closings", "((Refusal.IG<int>)sink)[1]", "((Refusal.IG<int>)sink)[((Refusal.IG<int>)sink).Count - 1]")]
    [InlineData("another indexer", "((Refusal.IG<int>)sink)[1]", "((Refusal.IG<int>)sink)[sink.Count - 1]")]
    [InlineData("another indexer over text", "sink[1]", "sink[^1]")]
    [InlineData("one closing", "sink[1]", "sink[^1]")]
    public void ACopysIndexNamesTheClosingItsConstraintNamesOnlyBesideARival(string reached, string at, string fromEnd)
    {
        var shape = new QualifiedFixture();
        var slot = Count(shape);
        var wider = shape.Fragment.Abstract("IWider");
        wider.BaseAbstractTypes.Add(shape.OfInt);
        if(reached == "two closings")
        {
            wider.BaseAbstractTypes.Add(shape.OfText);
        }
        else if(reached != "one closing")
        {
            var other = shape.Fragment.Abstract("IOther");
            other.IndexersList.Add(Indexer(other, reached == "another indexer" ? shape.Integer : shape.Text, shape.Text));
            wider.BaseAbstractTypes.Add(other);
        }

        var item = Bounded("W", shape.OfInt);
        var (_, _, last) = Reads(shape, slot, item);
        var element = ((IndexExpression)last).Indexer!;
        shape.Contract.IndexersList.Add(element);
        var first = new IndexExpression(HandBuiltModel.Node(), Local(item), HandBuiltModel.Literal(shape.Integer, 1L), shape.Integer) { Indexer = element, ParameterType = shape.Integer };
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [wider]));

        Assert.Equal((at, fromEnd), (Render(first), Render(last)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ACopyReachesADefaultThroughTheConstrainedClosingWhereClosingsCompete(bool structure, bool competing)
    {
        var shape = new QualifiedFixture(withDefault: true);
        ConcreteType argument = structure ? new StructType("Value", "Refusal", null, null, null) : shape.Concrete;
        argument.BaseAbstractTypes.Clear();
        argument.BaseAbstractTypes.AddRange(competing ? [shape.OfInt, shape.OfText] : [shape.OfInt]);
        var item = Bounded("W", shape.OfInt);
        var (call, _, _) = Reads(shape, Count(shape), item);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));

        Assert.Equal(competing ? "((Refusal.IG<int>)sink).Pick()" : "sink.Pick()", Render(call));
    }

    [Fact]
    public void ACopyOverATypeQualifyingNothingKeepsThePlainNames()
    {
        var shape = new QualifiedFixture();
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        _ = DeclarationFragments.Method(shape.Concrete, "Pick", shape.Integer);
        var item = Bounded("W", shape.OfInt);
        var (call, count, last) = Reads(shape, Count(shape), item);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [shape.Concrete]));

        Assert.Equal(("sink.Pick()", "sink.Count", "sink[^1]"), (Render(call), Render(count), Render(last)));
    }

    [Theory]
    [InlineData("class", "sink.Pick()")]
    [InlineData("two closings", "((Refusal.IG<int>)sink).Pick()")]
    [InlineData("with block", "((Refusal.IG<int>)sink).Pick()")]
    [InlineData("struct with block", "((Refusal.IG<int>)sink).Pick()")]
    [InlineData("struct inheriting", "((Refusal.IG<int>)sink).Pick()")]
    [InlineData("struct inheriting, writing", "sink.__mistDefaultλ0()")]
    [InlineData("struct with block, writing", "sink.__mistDefaultλ0()")]
    public void ACopyReachesADefaultItsArgumentHasOnlyThroughTheClosing(string form, string expected)
    {
        var shape = form == "two closings" ? new QualifiedFixture(withDefault: true) : Shape();
        ConcreteType argument = form.StartsWith("struct", StringComparison.Ordinal) ? HandBuiltModel.Struct("Value") : shape.Concrete;
        if(form.EndsWith("writing", StringComparison.Ordinal))
        {
            shape.Contract.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
            var step = DeclarationFragments.Method(shape.Contract, "Step", shape.Integer);
            var stepping = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), step), [], shape.Integer, step, []);
            shape.Slot.Body!.Statements = [new ExpressionStatement(stepping), .. shape.Slot.Body.Statements];
        }

        if(form.Contains("with block", StringComparison.Ordinal))
        {
            argument.BaseAbstractTypes.Clear();
            argument.ConformancesList.Add(new ConformanceDeclaration(argument, shape.OfInt, "Refusal", [], [], HandBuiltModel.Node()));
        }
        else if(form.StartsWith("struct inheriting", StringComparison.Ordinal))
        {
            var parent = HandBuiltModel.Struct("Parent");
            parent.BaseAbstractTypes.Add(shape.OfInt);
            argument.BaseType = parent;
        }

        var item = Bounded("W", shape.OfInt);
        var node = HandBuiltModel.Node();
        var call = new InvocationExpression(node, new MemberAccessExpression(node, Local(item), "Pick", shape.Integer), [], shape.Integer, shape.Slot, []);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));

        Assert.Equal(expected, Render(call));
    }

    [Theory]
    [InlineData(false, "((Refusal.IG<int>)sink).Pick")]
    [InlineData(true, "((Refusal.IG<string>)sink).Pick")]
    public void ACopyOfAGenericBoundedByTwoClosings_ReachesTheDefaultThroughTheOneTheCallSelected(bool ofText, string expected)
    {
        var shape = new QualifiedFixture(withDefault: true);
        var item = Bounded("W", shape.OfInt, shape.OfText);
        var node = HandBuiltModel.Node();
        IReadOnlyList<ConstructedType> path = [(ConstructedType)(ofText ? shape.OfText : shape.OfInt)];
        var call = new InvocationExpression(node, new MemberAccessExpression(node, Local(item), "Pick", shape.Integer), [], shape.Integer, shape.Slot, []) { ReceiverPath = path };
        var group = new FunctionReferenceExpression(node, Local(item), shape.Slot, new FunctionType([], shape.Integer)) { ReceiverPath = path };
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [shape.Concrete]));

        Assert.Equal((expected + "()", expected), (Render(call), Render(group)));
    }

    private static Property Count(QualifiedFixture shape)
    {
        var slot = new Property("Count", shape.Integer, DeclarationFragments.Public) { DeclaringType = shape.Contract, Getter = new PropertyAccessor() };
        shape.Contract.PropertiesList.Add(slot);
        return slot;
    }

    private static (Expression Call, Expression Count, Expression Last) Reads(QualifiedFixture shape, Property slot, TypeParameter item)
    {
        var node = HandBuiltModel.Node();
        var sink = Local(item);
        var element = Indexer(shape.Contract, shape.Integer, shape.Integer);
        var last = new UnaryExpression(node, UnaryOperatorKind.FromEnd, HandBuiltModel.Literal(shape.Integer, 1L), shape.Integer);

        return (new InvocationExpression(node, new MemberAccessExpression(node, sink, "Pick", shape.Integer), [], shape.Integer, shape.Slot, []),
            new MemberAccessExpression(node, sink, "Count", shape.Integer, member: new PropertyResult(slot, shape.OfInt, [])),
            new IndexExpression(node, sink, last, shape.Integer) { Indexer = element, FromEnd = new CountedIndexer(element, shape.Integer, slot) });
    }

    private static Indexer Indexer(MemberType owner, IMistType position, IMistType value)
    {
        return new Indexer(value, [new Parameter("i", position)], DeclarationFragments.Public) { DeclaringType = owner, Getter = new PropertyAccessor() };
    }

    private static string Render(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }

    private static QualifiedFixture Shape()
    {
        var shape = new QualifiedFixture(withDefault: true);
        _ = shape.Concrete.BaseAbstractTypes.Remove(shape.OfText);
        return shape;
    }

    private static TypeParameter Bounded(string name, params IMistType[] bounds)
    {
        var parameter = new TypeParameter(name, 0, new Scope(null), null);
        parameter.ConstraintsList.AddRange(bounds.Select(bound => new TypeConstraint(bound)));
        return parameter;
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("sink", type));
    }
}