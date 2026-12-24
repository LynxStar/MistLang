using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// The operators of <c>V</c>, which holds an optional over its parameter and is emitted once per closing.
/// </summary>
[Trait("Tier", "2")]
public sealed class CopiedOperatorEmissionTests
{
    private static readonly MemberModifiers Static = new() { Accessibility = Accessibility.Public, IsStatic = true };

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOperatorIsTheMethodACallOutsideTheCopyNames(bool isStruct)
    {
        var (owner, parameter, closed) = Copied(isStruct);
        var text = built.Type("String");
        var negation = new Operator(OperatorKind.Minus, text, [new Parameter("a", Self(owner))], Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(text, "neg"), text)),
        };
        var use = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Local("value", closed), text)
        {
            Operator = negation,
            OperatorClosing = TypeSubstitution.ForParameters([parameter], closed.TypeArguments),
            ParameterTypes = [closed],
        };

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains("static string __op_Subtraction(Probe.V__Standard_Int32 a)", Declared(closed, negation), StringComparison.Ordinal);
        Assert.Equal("Probe.V__Standard_Int32.__op_Subtraction(value)", BodyEmitter.Render(use, new DiagnosticBag()));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionIsTheMethodACastOutsideTheCopyNames(bool isStruct)
    {
        var (owner, _, closed) = Copied(isStruct);
        var integer = built.Type("Int32");
        var conversion = new CastOperator(Self(owner), new Parameter("x", integer), isImplicit: true, Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(Local("kept", Self(owner)), Self(owner))),
        };
        var use = new CastExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(integer, 6L), closed, [new ConversionFunction(conversion, integer, closed)], closed);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains("static Probe.V__Standard_Int32 __Implicit(int x)", Declared(closed, conversion), StringComparison.Ordinal);
        Assert.Equal("Probe.V__Standard_Int32.__Implicit(6)", BodyEmitter.Render(use, new DiagnosticBag()));
    }

    [Theory]
    [InlineData("Int32", "__op_Addition__o0(", "__op_Addition__o1(")]
    [InlineData("String", "__op_Addition(", "__op_Addition(")]
    public void OperatorsThatCoincideAtAClosing_AreNamedApartWhereDeclaredAndCalled(string argument, string first, string second)
    {
        var (owner, parameter, _) = Copied(isStruct: true);
        var closed = built.Interner.GetOrCreateConstructedType(owner, [built.Type(argument)]);
        var plain = Addition(owner, built.Type("Int32"));
        var generic = Addition(owner, parameter);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains($" {first}", Declared(closed, plain), StringComparison.Ordinal);
        Assert.Contains($" {second}", Declared(closed, generic), StringComparison.Ordinal);
        Assert.Contains($".{first}value", Added(plain, closed), StringComparison.Ordinal);
        Assert.Contains($".{second}value", Added(generic, closed), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Int32", "__Implicit__o0(", "__Implicit__o1(")]
    [InlineData("String", "__Implicit(", "__Implicit(")]
    public void ConversionsThatCoincideAtAClosing_AreNamedApartWhereDeclaredAndCalled(string argument, string first, string second)
    {
        var (owner, parameter, _) = Copied(isStruct: true);
        var closed = built.Interner.GetOrCreateConstructedType(owner, [built.Type(argument)]);
        var plain = Conversion(owner, built.Type("Int32"));
        var generic = Conversion(owner, parameter);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains($" {first}", Declared(closed, plain), StringComparison.Ordinal);
        Assert.Contains($" {second}", Declared(closed, generic), StringComparison.Ordinal);
        Assert.Contains($".{first}", Converted(plain, built.Type("Int32"), closed), StringComparison.Ordinal);
        Assert.Contains($".{second}", Converted(generic, built.Type(argument), closed), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Int32", "__op_Addition__o0(", "__op_Addition__o1(")]
    [InlineData("String", "__op_Addition(", "__op_Addition(")]
    public void OnlyOperatorsOfANestedTypeThatCoincideAtAClosing_AreMethodsNamedApartWhereDeclaredAndCalled(string argument, string first, string second)
    {
        var (owner, parameter, _) = Copied(isStruct: true);
        var nested = Nested(owner, "I");
        var apart = Nested(owner, "J");
        var closed = built.Interner.GetOrCreateConstructedType(owner, [built.Type(argument)]);
        var receiver = Assert.IsType<ConstructedType>(TypeSubstitution.ForReceiver(closed).Apply(nested, interner: null));
        var plain = Addition(nested, built.Type("Int32"));
        var generic = Addition(nested, parameter);
        _ = Addition(apart, parameter);
        var distinct = Addition(apart, built.Type("Int64"));

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains($"static string {first}", Declared(closed, plain), StringComparison.Ordinal);
        Assert.Contains($"static string {second}", Declared(closed, generic), StringComparison.Ordinal);
        Assert.Contains($".{first}value", Added(plain, receiver), StringComparison.Ordinal);
        Assert.Contains($".{second}value", Added(generic, receiver), StringComparison.Ordinal);
        Assert.Contains("static string operator +(", Declared(closed, distinct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, false, "__construct_T_0()", "__default_T()")]
    [InlineData(false, true, false, "__construct_T_0()", "__default_T()")]
    [InlineData(true, false, false, "new Probe.Ring<Anchor_Integral_Min_Max>(default)", "Probe.Ring<Anchor_Integral_Min_Max>.__CreateDefault(default)")]
    [InlineData(true, false, true, "new Probe.Ring<Anchor_Integral_Min_Max>(Config.Size)", "Probe.Ring<Anchor_Integral_Min_Max>.__CreateDefault(Config.Size)")]
    public void ACopyClosedOverARunTimeValue_BuildsItThroughWhatItsSiteSuppliedExceptInStaticStorage(
        bool inStaticStorage, bool held, bool shared, string creation, string zero)
    {
        var (owner, parameter, _) = Copied(isStruct: true);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        parameter.ConstraintsList.Add(new ConstructorConstraint([]));
        var (slot, product) = Captured(shared ? SharedSize() : null);
        var diagnostics = new DiagnosticBag();
        var holder = new ClassType("Holder<>", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var content = new TypeParameter("H", 0, holder.Scope, holder);
        content.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        holder.TypeParametersList.Add(content);
        holder.FieldsList.Add(new Field("Value", content, OwnershipKind.Unrestricted, default) { DeclaringType = holder });
        var closed = built.Interner.GetOrCreateConstructedType(owner, [held ? built.Interner.GetOrCreateConstructedType(holder, [product]) : product]);

        using var routes = SlotRoutes.Enter([slot]);
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        using var copy = TypeEmitter.Specializing(closed);
        using var storage = inStaticStorage ? ConstructorWitnesses.NativeScope() : null;
        using var emission = EmissionDiagnostics.Enter(diagnostics);

        Assert.Equal(creation, BodyEmitter.Render(new NewExpression(HandBuiltModel.Node(), parameter, [], null, [], []), diagnostics));
        Assert.Equal(zero, BodyEmitter.Render(new DefaultExpression(HandBuiltModel.Node(), parameter), diagnostics));
        Assert.Equal(inStaticStorage && !shared, diagnostics.ToImmutableArray().Any(diagnostic => diagnostic.Number.Value == "MIST0499"));
    }

    [Fact]
    public void TwoParametersFilledWithOneRunTimeClosing_AreEachBuiltThroughTheFactoryTakingTheirInputs()
    {
        var (owner, counted, _) = Copied(isStruct: true);
        var integer = built.Type("Int32");
        var bare = new TypeParameter("U", 1, owner.Scope, owner);
        owner.TypeParametersList.Add(bare);
        counted.ConstraintsList.Add(new ConstructorConstraint([integer]));
        bare.ConstraintsList.Add(new ConstructorConstraint([]));
        var (slot, product) = Captured();
        var closed = built.Interner.GetOrCreateConstructedType(owner, [product, product]);

        using var routes = SlotRoutes.Enter([slot]);
        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        using var copy = TypeEmitter.Specializing(closed);

        Assert.Equal("__construct_U_0()", created(bare));
        Assert.Equal("__construct_T_0(1)", created(counted, HandBuiltModel.Literal(integer, 1L)));

        static string created(TypeParameter parameter, params Expression[] arguments)
        {
            return BodyEmitter.Render(new NewExpression(HandBuiltModel.Node(), parameter, arguments, null, [], [.. arguments.Select(argument => argument.Type)]), new DiagnosticBag());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConversionsOutOfANestedTypeThatCoincideAtAClosing_AreMethodsAndOthersStayOperators(bool isImplicit)
    {
        var (owner, parameter, closed) = Copied(isStruct: true);
        var nested = Nested(owner, "I");
        var apart = Nested(owner, "J");
        var plain = ConversionOut(nested, built.Type("Int32"), isImplicit);
        var generic = ConversionOut(nested, parameter, isImplicit: false);
        _ = ConversionOut(apart, parameter, isImplicit: false);
        var distinct = ConversionOut(apart, built.Type("Int64"), isImplicit: false);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains($"static int {(isImplicit ? "__Implicit" : "__Explicit")}_Standard_dInt32(", Declared(closed, plain), StringComparison.Ordinal);
        Assert.Contains($"static int {OperatorMethods.Name(generic)}(", Declared(closed, generic), StringComparison.Ordinal);
        Assert.Contains("static explicit operator long(", Declared(closed, distinct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyAnswersTheOperatorSlotItListsWithItsOwnMethod(bool isStruct)
    {
        var (owner, _, closed) = Copied(isStruct);
        var sums = new AbstractType("ISums", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        owner.BaseAbstractTypes.Add(sums);
        sums.OperatorsList.Add(new Operator(OperatorKind.Plus, built.Type("String"), [new Parameter("a", Self(owner)), new Parameter("b", built.Type("Int32"))], Static)
        {
            DeclaringType = sums,
            IsClrStaticInterfaceSlot = true,
        });
        _ = Addition(owner, built.Type("Int32"));
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
        using var copy = TypeEmitter.Specializing(closed);
        AbsorbedOperators.EmitAnswers(owner, writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(
            "static string ISums.operator +(Probe.V__Standard_Int32 a, int b) => Probe.V__Standard_Int32.__op_Addition(a, b);",
            writer.ToString().Trim());
    }

    private Operator Addition(ConcreteType owner, IMistType right)
    {
        var text = built.Type("String");
        var addition = new Operator(OperatorKind.Plus, text, [new Parameter("a", Self(owner)), new Parameter("b", right)], Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(text, "sum"), text)),
        };
        owner.OperatorsList.Add(addition);
        return addition;
    }

    private CastOperator Conversion(ConcreteType owner, IMistType source)
    {
        var conversion = new CastOperator(Self(owner), new Parameter("x", source), isImplicit: true, Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(Local("kept", Self(owner)), Self(owner))),
        };
        owner.CastOperatorsList.Add(conversion);
        return conversion;
    }

    private static CastOperator ConversionOut(StructType owner, IMistType target, bool isImplicit)
    {
        var conversion = new CastOperator(target, new Parameter("x", owner), isImplicit, Static)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(Local("kept", target), target)),
        };
        owner.CastOperatorsList.Add(conversion);
        return conversion;
    }

    private FieldReferenceExpression SharedSize()
    {
        var config = HandBuiltModel.Class("Config");
        config.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        var size = new Field("Size", built.Type("Int32"), OwnershipKind.Unrestricted, Static) { DeclaringType = config };
        return new FieldReferenceExpression(HandBuiltModel.Node(), size, built.Type("Int32"));
    }

    private (TypeParameter Slot, ConstructedType Product) Captured(Expression? initializer = null)
    {
        var integer = built.Type("Int32");
        var ring = new StructType("Ring<>", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var slot = new TypeParameter("N", 0, ring.Scope, ring) { IsDependent = true, Domain = integer };
        ring.TypeParametersList.Add(slot);
        var capture = new SlotCapture("captured", integer, integer, initializer ?? Local("captured", integer), 0);
        return (slot, built.Interner.GetOrCreateConstructedType(ring, [capture.Value]));
    }

    private static string Added(Operator addition, ConstructedType closed)
    {
        return OperatorMethods.Call(addition, closed, ["value", "1"], new DiagnosticBag());
    }

    private static string Converted(CastOperator conversion, IMistType source, ConstructedType closed)
    {
        var use = new CastExpression(HandBuiltModel.Node(), Local("value", source), closed, [new ConversionFunction(conversion, source, closed)], closed);
        return BodyEmitter.Render(use, new DiagnosticBag());
    }

    private (ConcreteType Owner, TypeParameter Parameter, ConstructedType Closed) Copied(bool isStruct)
    {
        ConcreteType owner = isStruct
            ? new StructType("V<>", "Probe", new Scope(null), null, null)
            : new ClassType("V<>", "Probe", new Scope(null), null, null);
        owner.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        owner.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        _ = built.Model.RegisterType(owner);
        var parameter = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(parameter);
        owner.FieldsList.Add(new Field("Held", built.Interner.GetOrCreateUnionType([parameter, built.Type("Void")]), OwnershipKind.Unrestricted, default)
        {
            DeclaringType = owner,
        });
        return (owner, parameter, built.Interner.GetOrCreateConstructedType(owner, [built.Type("Int32")]));
    }

    private static StructType Nested(ConcreteType owner, string name)
    {
        var nested = new StructType(name, "Probe", new Scope(owner.Scope), owner, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        owner.NestedTypes.Add(nested);
        return nested;
    }

    private IMistType Self(ConcreteType owner)
    {
        return owner.DeclaringType is not null ? owner : built.Interner.GetOrCreateConstructedType(owner, [.. owner.TypeParametersList]);
    }

    private static LocalReferenceExpression Local(string name, IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, type));
    }

    private static string Declared(ConstructedType closed, Method operation)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        using var copy = TypeEmitter.Specializing(closed);

        if(operation is CastOperator conversion)
        {
            CastOperatorEmitter.Emit(conversion, writer, diagnostics);
        }
        else
        {
            OperatorEmitter.Emit((Operator)operation, writer, diagnostics);
        }

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}