using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnknownClosingRelayTests
{
    private readonly QualifiedFixture shape = new(withDefault: true);

    [Fact]
    public void AnUnknownClosingIsCalledThroughARelayAndEveryOtherClosingThroughItsCast()
    {
        var (type, element) = TwoClosings();
        var ofElement = new ConstructedType(shape.Contract, [element]);
        var ofUnknown = new ConstructedType(shape.Contract, [UnknownType.Instance]);
        var view = new ConstructedType(type, [UnknownType.Instance]);
        var known = new ConstructedType(type, [shape.Text]);

        var relay = Assert.Single(UnknownClosingRelays.Of(type));

        Assert.Same(shape.Slot, relay.Method);
        Assert.Equal(ofElement.FullyQualifiedName, relay.Closing.FullyQualifiedName);
        Assert.Null(QualifiedCall.ThroughSelectedDefault(view, shape.Slot, ofUnknown));
        Assert.Equal(relay.Name, QualifiedCall.Name(view, shape.Slot, ofUnknown));
        Assert.Same(shape.OfInt, QualifiedCall.ThroughSelectedDefault(view, shape.Slot, shape.OfInt));
        Assert.Null(QualifiedCall.Name(view, shape.Slot, shape.OfInt));
        Assert.Same(shape.OfText, QualifiedCall.ThroughSelectedDefault(known, shape.Slot, shape.OfText));
    }

    [Fact]
    public void TheRelayCastsToTheClosingInTheClasssOwnParameters()
    {
        var (type, element) = TwoClosings();
        using var relays = UnknownClosingRelays.Enter(Using(Call(type)));

        var closing = TypeNameEmitter.Emit(new ConstructedType(shape.Contract, [element]));
        var name = Assert.Single(UnknownClosingRelays.Of(type)).Name;
        Assert.Equal($"public U {name}(U value) => (({closing})this).Pick(value);", Emit(type));
    }

    [Fact]
    public void ARelayNoCallNeedsIsNotWritten()
    {
        var (type, _) = TwoClosings();
        var known = new ConstructedType(type, [shape.Text]);
        using var relays = UnknownClosingRelays.Enter(Using(Call(known, shape.OfText), Call(View(type), shape.OfInt)));

        Assert.Empty(Emit(type));
    }

    [Fact]
    public void ADefaultEmittedOncePerInstantiationHasARelayPerCopyThatItsCallNames()
    {
        var (type, _) = TwoClosings();
        var tag = DeclarationFragments.Parameter(shape.Slot, shape.Slot.Scope, "K");
        shape.Slot.ParametersList.Add(new Parameter("tag", shape.Interner.GetOrCreateUnionType([tag, shape.Fragment.Built.Type("Void")])));
        var uses = new[] { shape.Integer, shape.Text }.Select(argument => Call(type, argument)).ToArray();
        var model = Using(uses);
        model.GenericCalls.Record(shape.Slot, [shape.Integer]);
        model.GenericCalls.Record(shape.Slot, [shape.Text]);
        using var specializing = UnionSpecialization.Enter(model, new DiagnosticBag());
        using var relays = UnknownClosingRelays.Enter(model);

        var written = Emit(type);

        foreach(var (use, copy) in uses.Zip(["Pick__Standard_Int32", "Pick__Standard_String"]))
        {
            var called = BodyEmitter.Render(use, new DiagnosticBag()).Split('.', '(')[1];
            var line = Assert.Single(written.Split('\n'), each => each.Contains($" {called}(", StringComparison.Ordinal));
            Assert.Contains($"this).{copy}(value, tag);", line, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(Accessibility.Private, "internal object {0}(object value) => (({1})this).Pick(({2})value);")]
    [InlineData(Accessibility.Protected, "internal object {0}(object value) => (({1})this).Pick(({2})value);")]
    [InlineData(Accessibility.Internal, "internal {2} {0}({2} value) => (({1})this).Pick(value);")]
    public void ARelayIsReachableWhateverItsClosingNames(Accessibility access, string expected)
    {
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var type = shape.Fragment.Class("Two");
        var element = DeclarationFragments.Parameter(type, type.Scope, "U");
        var pair = shape.Fragment.Class("Pair", shape.Fragment.Class("Outer"), access);
        _ = DeclarationFragments.Parameter(pair, pair.Scope, "V");
        var closing = new ConstructedType(shape.Contract, [new ConstructedType(pair, [element])]);
        type.BaseAbstractTypes.AddRange([closing, shape.OfInt]);
        var ofUnknown = new ConstructedType(shape.Contract, [new ConstructedType(pair, [UnknownType.Instance])]);
        using var relays = UnknownClosingRelays.Enter(Using(Call(View(type), ofUnknown)));

        var name = Assert.Single(UnknownClosingRelays.Of(type)).Name;
        Assert.Equal(string.Format(null, expected, name, TypeNameEmitter.Emit(closing), TypeNameEmitter.Emit(closing.TypeArguments[0])), Emit(type));
    }

    [Fact]
    public void AMethodValueAtAnUnknownClosingCallsTheRelayFromALambda()
    {
        var (type, _) = TwoClosings();
        var group = new FunctionReferenceExpression(HandBuiltModel.Node(), Receiver(View(type)), shape.Slot,
            new FunctionType([UnknownType.Instance], shape.Integer))
        {
            DefaultClosing = OfUnknown,
        };
        using var relays = UnknownClosingRelays.Enter(Using(group));

        var name = Assert.Single(UnknownClosingRelays.Of(type)).Name;
        Assert.Contains(name, Emit(type), StringComparison.Ordinal);
        Assert.EndsWith($"(__receiver => (__arg0) => __receiver.{name}(__arg0)))(view)", BodyEmitter.Render(group, new DiagnosticBag()), StringComparison.Ordinal);
    }

    [Fact]
    public void AClassWhoseClosingsNameNoneOfItsParametersNeedsNoRelay()
    {
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));

        Assert.Empty(UnknownClosingRelays.Of(shape.Concrete));
    }

    private ConstructedType OfUnknown => new(shape.Contract, [UnknownType.Instance]);

    private static ConstructedType View(ClassType type)
    {
        return new ConstructedType(type, [UnknownType.Instance]);
    }

    private static LocalReferenceExpression Receiver(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", type));
    }

    private InvocationExpression Call(ClassType type, params IMistType[] typeArguments)
    {
        return Call(View(type), OfUnknown, typeArguments);
    }

    private InvocationExpression Call(IMistType receiver, IMistType closing, params IMistType[] typeArguments)
    {
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Receiver(receiver), shape.Slot.Name, shape.Integer, typeArguments);
        return new InvocationExpression(HandBuiltModel.Node(), callee, [], shape.Integer, shape.Slot, parameterTypes: null) { DefaultClosing = closing };
    }

    private ProgramModelClass Using(params Expression[] uses)
    {
        var model = shape.Fragment.Built.Model;
        var unit = new CompilationUnit { SourcePath = "relays.mist" };
        shape.Contract.Assembly = model.AddSelfAssembly("Probe");
        shape.Contract.Assembly.CompilationUnits.Add(unit);
        _ = model.RegisterType(shape.Contract);
        var program = shape.Fragment.Class("Program");
        unit.Types.AddRange([shape.Contract, program]);
        program.MethodsList.Add(new Method("Main", shape.Integer, [], DeclarationFragments.Public)
        {
            DeclaringType = program,
            Scope = new MethodScope(program.Scope),
            Body = HandBuiltModel.Block([.. uses.Select(use => new ExpressionStatement(use))]),
        });
        return model;
    }

    private static string Emit(ClassType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var emitted = false;
        UnknownClosingRelays.Emit(type, writer, diagnostics, ref emitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim();
    }

    private (ClassType Type, TypeParameter Element) TwoClosings()
    {
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var type = shape.Fragment.Class("Two");
        var element = DeclarationFragments.Parameter(type, type.Scope, "U");
        type.BaseAbstractTypes.AddRange([new ConstructedType(shape.Contract, [element]), shape.OfInt]);
        return (type, element);
    }
}