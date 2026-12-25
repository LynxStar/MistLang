using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownReceiverLambdaTests
{
    private readonly QualifiedFixture shape = new();
    private readonly ClassType box;
    private readonly TypeParameter element;

    public UnknownReceiverLambdaTests()
    {
        box = shape.Fragment.Class("Box");
        element = DeclarationFragments.Parameter(box, box.Scope, "T");
    }

    [Fact]
    public void ALambdaPassedThroughAReceiverClosedWithUnknownIsCastToItsDelegate()
    {
        var call = Call(View(), Take(Numbers()), Lambda());
        using var binding = RuntimeBinding.Enter(views: true);

        Assert.StartsWith($"view.Take((({TypeNameEmitter.Emit(Numbers())})(", Render(call), StringComparison.Ordinal);
    }

    [Fact]
    public void ALambdaPassedBesideAnArgumentReadOffSuchAReceiverIsCast()
    {
        var known = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("known", box));
        var read = new MemberAccessExpression(HandBuiltModel.Node(), View(), "Count", shape.Integer);
        var method = Take(shape.Integer, Numbers());
        using var binding = RuntimeBinding.Enter(views: true);

        Assert.StartsWith($"known.Take(view.Count, (({TypeNameEmitter.Emit(Numbers())})(", Render(Call(known, method, read, Lambda())), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ALambdaTheRuntimeBinderNeverSeesIsLeftUntyped(bool views, bool unknownReceiver)
    {
        var receiver = unknownReceiver ? View() : new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", box));
        using var binding = RuntimeBinding.Enter(views);

        Assert.DoesNotContain("System.Func", Render(Call(receiver, Take(Numbers()), Lambda())), StringComparison.Ordinal);
    }

    [Fact]
    public void ALambdaPassedToAGenericOverAClosingWhoseSlotIsUnknownIsCast()
    {
        var tag = HandBuiltSlots.Generic(shape.Fragment.Class("Tag"), "N", shape.Integer);
        var held = shape.Interner.GetOrCreateConstructedType(tag, [UnknownType.Instance]);
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", shape.Interner.GetOrCreateConstructedType(box, [held])));
        using var binding = RuntimeBinding.Enter(shape.Fragment.Built.Model);

        Assert.StartsWith($"view.Take((({TypeNameEmitter.Emit(Numbers())})(", Render(Call(view, Take(Numbers()), Lambda())), StringComparison.Ordinal);
    }

    [Fact]
    public void ALambdaPassedToAGenericOverAnArrayOfUnknownLengthIsLeftUntyped()
    {
        var view = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(box, [new HandBuiltSlots().ArrayOf(new UnknownValueType(shape.Integer))])));
        using var binding = RuntimeBinding.Enter(views: true);

        Assert.DoesNotContain("System.Func", Render(Call(view, Take(Numbers()), Lambda())), StringComparison.Ordinal);
    }

    [Fact]
    public void ALambdaInsideATupleIsCastWithIt()
    {
        var pair = new TupleType([Numbers(), shape.Integer]);
        var tuple = new TupleLiteralExpression(HandBuiltModel.Node(), [Lambda(), HandBuiltModel.Literal(shape.Integer)], [null, null], pair);
        using var binding = RuntimeBinding.Enter(views: true);

        Assert.StartsWith($"view.Take((({TypeNameEmitter.Emit(pair)})(", Render(Call(View(), Take(pair), tuple)), StringComparison.Ordinal);
    }

    [Fact]
    public void ADelegateThatAnswersTheClosingIsWrappedInsideTheRelay()
    {
        var integer = TypeNameEmitter.Emit(shape.Integer);
        var call = Call(View(), Take(new FunctionType([shape.Integer], element)), Lambda(UnknownType.Instance));
        using var binding = RuntimeBinding.Enter(views: true);
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.StartsWith($"view.{UnknownLocationRelays.Of(call)?.Name}(((System.Func<{integer}, object>)(", Render(call), StringComparison.Ordinal);
        Assert.Contains(
            $"MistUnknown.Enter<System.Func<{integer}, object>, System.Func<{integer}, {element.Name}>>(first, __part0 => (__part1) => ({element.Name})__part0(__part1))",
            Emit(), StringComparison.Ordinal);
    }

    [Fact]
    public void ADelegateThatTakesTheClosingIsHandedItAsUnknown()
    {
        var call = Call(View(), Take(new FunctionType([element], shape.Integer)), Lambda());
        using var relays = UnknownLocationRelays.Enter([call]);

        Assert.Contains("(first, __part0 => (__part1) => __part0(__part1))", Emit(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("alone", @"^held\.Take\(\(__e\d+\) => \(\(System\.Func<dynamic, int>\)\(")]
    [InlineData("beside a view", @"^held\.Take\(\(\(System\.Func<dynamic, int>\)\(\(dynamic n\) =>")]
    public void ALambdaPassedToAnInheritedMethodFitsTheNominalClosing(string handed, string opening)
    {
        var view = Crate();
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", HandBuiltModel.Class("Holder", new ConstructedType(box, [view]))));
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("n", view)], HandBuiltModel.Literal(shape.Integer), null, false, new FunctionType([view], shape.Integer));
        var taken = new FunctionType([element], shape.Integer);

        var written = Render(handed == "alone" ? Over(view, held, Take(taken), lambda) : Over(view, held, Take(taken, element), lambda, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("y", view))));

        Assert.Matches(opening, written);
    }

    [Theory]
    [InlineData(false, "held.Take(((System.Func<dynamic, dynamic>)")]
    [InlineData(true, "held.Take(((System.Func<Refusal.Crate<object>, dynamic, Refusal.Crate<object>>)")]
    public void AGroupPassedToAnInheritedMethodIsCastToTheNominalClosingOnlyWhereItsParameterNamesTheClosing(bool answersClosing, string opening)
    {
        var view = Crate();
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", HandBuiltModel.Class("Holder", new ConstructedType(box, [view]))));
        var type = answersClosing ? new FunctionType([view, view], view) : new FunctionType([view], view);
        var made = new Method("Make", view, [.. type.ParameterTypes.Select(taken => new Parameter("k", taken))], new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), null, made, type);
        using var binding = RuntimeBinding.Enter(views: true);

        Assert.StartsWith(opening, Render(Over(view, held, Take(answersClosing ? new FunctionType([element, view], element) : new FunctionType([element], view)), group)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("lambda", "((System.Func<Refusal.Crate<object>, Refusal.Crate<object>>)(")]
    [InlineData("lambda in a tuple", "(((System.Func<Refusal.Crate<object>, Refusal.Crate<object>>, int))(")]
    [InlineData("lambda taking a fixed view", "((System.Func<Refusal.Crate<object>, dynamic, dynamic>)(")]
    [InlineData("lambda answering another closing", "((System.Func<Refusal.Crate<object>, Refusal.Crate<object>>)(")]
    [InlineData("lambda that takes no view and answers another closing", "((System.Func<int, dynamic>)(")]
    [InlineData("lambda answering an array", "((System.Func<Refusal.Crate<object>, dynamic[]>)(")]
    [InlineData("group", "((System.Func<Refusal.Crate<object>, dynamic>)")]
    [InlineData("group answering a parameter", "((System.Func<Refusal.Crate<object>, Refusal.Crate<object>>)")]
    public void AFunctionHandedToABaseConstructorIsCastToTheNominalClosingUnlessCSharpHasNoConversionThroughIt(string handed, string opening)
    {
        var view = Crate();
        IMistType answer = handed == "lambda answering an array" ? new ConstructedType(new ClassType(WellKnownTypes.Array.Name, WellKnownTypes.Array.Namespace, box.Scope, null, null!), [view]) : view;
        var answered = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("a", handed.EndsWith("another closing", StringComparison.Ordinal) ? new ConstructedType(view.Definition, [shape.Integer]) : answer));
        IMistType[] fixedViews = handed == "lambda taking a fixed view" ? [view] : [];
        var closed = new FunctionType([handed.Contains("takes no view", StringComparison.Ordinal) ? shape.Integer : view, .. fixedViews], answer);
        var made = new Method("Make", handed == "group" ? view : element, [new Parameter("k", view)], new MemberModifiers { IsStatic = true }) { DeclaringType = box };
        Expression function = handed.StartsWith("group", StringComparison.Ordinal) ? new FunctionReferenceExpression(HandBuiltModel.Node(), null, made, closed)
            : new LambdaExpression(HandBuiltModel.Node(), [.. closed.ParameterTypes.Index().Select(taken => new LocalVariable($"n{taken.Index}", taken.Item))], answered, null, false, closed);
        var taken = new FunctionType([element, .. fixedViews], answer);
        var isTuple = handed == "lambda in a tuple";
        var constructor = Constructed(isTuple ? new TupleType([taken, shape.Integer]) : taken);
        _ = Constructed(shape.Integer);
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([isTuple ? Pair(function, closed) : function], constructor.ParametersList, [isTuple ? new TupleType([closed, shape.Integer]) : closed],
            writer, new DiagnosticBag(), constructor, initializes: true);

        Assert.StartsWith(opening, writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "held.Take((((System.Func<dynamic, int>, int))(")]
    [InlineData(true, "held.Take((((System.Func<Refusal.Crate<object>, int>, int))(")]
    public void ALambdaInATupleForAnInheritedMethodIsCastToTheNominalClosingOnlyWhereTheCallIsBoundAtRunTime(bool besideView, string opening)
    {
        var view = Crate();
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", HandBuiltModel.Class("Holder", new ConstructedType(box, [view]))));
        var closed = new FunctionType([view], shape.Integer);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("n", view)], HandBuiltModel.Literal(shape.Integer), null, false, closed);
        var pair = new TupleType([new FunctionType([element], shape.Integer), shape.Integer]);
        var taking = besideView ? Take(pair, element) : Take(pair);
        _ = besideView ? Take(shape.Integer, element) : Take(shape.Integer);
        Expression[] arguments = besideView ? [Pair(lambda, closed), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("y", view))] : [Pair(lambda, closed)];

        Assert.StartsWith(opening, Render(Over(view, held, taking, arguments)), StringComparison.Ordinal);
    }

    private TupleLiteralExpression Pair(Expression first, IMistType type)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [first, HandBuiltModel.Literal(shape.Integer)], [null, null], new TupleType([type, shape.Integer]));
    }

    private Constructor Constructed(IMistType taken)
    {
        var constructor = new Constructor(box.Name, box, [new Parameter("k", taken)], default) { DeclaringType = box };
        box.ConstructorsList.Add(constructor);
        return constructor;
    }

    [Fact]
    public void ALambdaBesideAViewIsCastToTheDelegateOfAMethodThatIsNotInherited()
    {
        var view = Crate();
        var known = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("known", HandBuiltModel.Class("Known")));

        var written = Render(Call(known, Take(Numbers(), view), Lambda(), new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("y", view))));

        Assert.StartsWith($"known.Take((({TypeNameEmitter.Emit(Numbers())})(", written, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMethodGroupTakenThroughAViewIsBoundAtRunTime(bool isStatic)
    {
        var method = new Method("Make", shape.Integer, [], new MemberModifiers { IsStatic = isStatic }) { DeclaringType = box };

        Assert.Equal(!isStatic, DynamicOperands.Is(new FunctionReferenceExpression(HandBuiltModel.Node(), View(), method, new FunctionType([], shape.Integer))));
    }

    private ConstructedType Crate()
    {
        var crate = shape.Fragment.Class("Crate");
        _ = DeclarationFragments.Parameter(crate, crate.Scope, "C");
        return new ConstructedType(crate, [UnknownType.Instance]);
    }

    private InvocationExpression Over(IMistType closed, Expression receiver, Method method, params Expression[] arguments)
    {
        var closing = TypeSubstitution.Empty.With(element, closed);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, shape.Integer);
        return new InvocationExpression(HandBuiltModel.Node(), callee, arguments, shape.Integer, method, method.ParametersList.ConvertAll(parameter => closing.Apply(parameter.Type, shape.Interner)));
    }

    private FunctionType Numbers()
    {
        return new FunctionType([shape.Integer], shape.Integer);
    }

    private LambdaExpression Lambda(IMistType? returns = null)
    {
        var type = new FunctionType([shape.Integer], returns ?? shape.Integer);
        return new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("n", shape.Integer)], HandBuiltModel.Literal(shape.Integer), null, false, type);
    }

    private Method Take(params IMistType[] types)
    {
        var method = DeclarationFragments.Method(box, "Take", shape.Integer);
        method.ParametersList.AddRange(types.Select((type, i) => new Parameter(i == 0 ? "first" : "second", type)));
        return method;
    }

    private LocalReferenceExpression View()
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(box, [UnknownType.Instance])));
    }

    private InvocationExpression Call(Expression receiver, Method method, params Expression[] arguments)
    {
        return Over(UnknownType.Instance, receiver, method, arguments);
    }

    private static string Render(Expression expression)
    {
        return BodyEmitter.Render(expression, new DiagnosticBag());
    }

    private string Emit()
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        UnknownLocationRelays.Emit(box, writer, diagnostics, ref emitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }
}