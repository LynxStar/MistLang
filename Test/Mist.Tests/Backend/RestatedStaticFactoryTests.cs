using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Backend;

/// <summary>
/// Generic-constraints Requirement 6.5 in a static method a derived struct restates: its body names the derived
/// struct's type parameters, and only the method's own hidden parameters can build them.
/// </summary>
[Trait("Tier", "2")]
public sealed class RestatedStaticFactoryTests
{
    private readonly GenericDefaultShapes shapes = new();

    [Theory]
    [InlineData(false, "Mk(System.Func<U> __construct_T_0)", "return new Probe.V<U>(__construct_T_0);")]
    [InlineData(true, "Mk(System.Func<U> __default_T)", "return Probe.V<U>.__CreateDefault(__default_T);")]
    public void TheBodyReadsTheParameterItsMethodDeclares(bool defaulted, string signature, string body)
    {
        var product = Generic("V", isStruct: false, defaulted);
        var source = Generic("S", isStruct: true, defaulted);
        Declare(source, Construct(product, source.TypeParametersList[0]), defaulted);
        var derived = Generic("D", isStruct: true, defaulted, "U");
        derived.BaseType = Construct(source, derived.TypeParametersList[0]);

        var emitted = Emit(derived);

        Assert.Contains(signature, emitted, StringComparison.Ordinal);
        Assert.Contains(body, emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void ParametersTheDerivedStructSwaps_AreReadUnderTheNamesTheMethodDeclares()
    {
        var product = Generic("V", isStruct: false, defaulted: false);
        var source = Generic("S", isStruct: true, defaulted: false, "A", "B");
        Declare(source, Construct(product, source.TypeParametersList[0]), defaulted: false);
        var derived = Generic("D", isStruct: true, defaulted: false, "A", "B");
        derived.BaseType = Construct(source, derived.TypeParametersList[1], derived.TypeParametersList[0]);

        var emitted = Emit(derived);

        Assert.Contains("Mk(System.Func<B> __construct_A_0, System.Func<A> __construct_B_0)", emitted, StringComparison.Ordinal);
        Assert.Contains("return new Probe.V<B>(__construct_A_0);", emitted, StringComparison.Ordinal);
    }

    [Fact]
    public void AParameterTheMethodIsNotPassed_IsBuiltThroughItsConstraint()
    {
        var product = Generic("V", isStruct: false, defaulted: false);
        var kept = Generic("K", isStruct: false, defaulted: false);
        var source = Generic("S", isStruct: true, defaulted: false);
        Declare(source, Construct(product, source.TypeParametersList[0]), defaulted: false);
        var derived = Generic("D", isStruct: true, defaulted: false, "U");
        derived.BaseType = Construct(source, Construct(kept, derived.TypeParametersList[0]));

        Assert.Contains("return new Probe.V<Probe.K<U>>(() => new Probe.K<U>((() => new U())));", Emit(derived), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "return __default_T();")]
    [InlineData(true, "return Probe.V<Probe.K<U>>.__CreateDefault(__default_T);")]
    public void ADefaultOfATypeHoldingTheDerivedParameter_ReadsTheParameterItsMethodDeclares(bool nested, string body)
    {
        var product = Generic("V", isStruct: false, defaulted: true);
        var source = Generic("S", isStruct: true, defaulted: true);
        Declare(source, nested ? Construct(product, source.TypeParametersList[0]) : source.TypeParametersList[0], defaulted: true);

        var emitted = Emit(HoldingItsParameter(source, defaulted: true));

        Assert.Contains("Mk(System.Func<Probe.K<U>> __default_T)", emitted, StringComparison.Ordinal);
        Assert.Contains(body, emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "return __construct_T_0();")]
    [InlineData(true, "return new Probe.V<Probe.K<U>>(__construct_T_0);")]
    public void AConstructionThatNeedsTheDerivedParametersDefault_CallsTheFactoryItsMethodDeclares(bool nested, string body)
    {
        var product = Generic("V", isStruct: false, defaulted: false);
        var source = Generic("S", isStruct: true, defaulted: false);
        Declare(source, nested ? Construct(product, source.TypeParametersList[0]) : source.TypeParametersList[0], defaulted: false);

        var emitted = Emit(HoldingItsParameter(source, defaulted: true));

        Assert.Contains("Mk(System.Func<Probe.K<U>> __construct_T_0)", emitted, StringComparison.Ordinal);
        Assert.Contains(body, emitted, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "() => Probe.K<U>.__CreateDefault(value.__default_U)")]
    [InlineData(false, "() => Probe.K<U>.__CreateDefault(value.__construct_U_0)")]
    public void TheConversionToTheAncestor_ReadsTheHiddenValuesOfTheConvertedStruct(bool defaulted, string expected)
    {
        var source = Generic("S", isStruct: true, defaulted: true);

        Assert.Contains(expected, Emit(HoldingItsParameter(source, defaulted)), StringComparison.Ordinal);
    }

    private ConcreteType HoldingItsParameter(ConcreteType source, bool defaulted)
    {
        var kept = Generic("K", isStruct: false, defaulted);
        var derived = Generic("D", isStruct: true, defaulted, "U");
        derived.BaseType = Construct(source, Construct(kept, derived.TypeParametersList[0]));
        return derived;
    }

    private ConcreteType Generic(string name, bool isStruct, bool defaulted, params string[] parameters)
    {
        var type = shapes.Type(name, isStruct);

        foreach(var parameter in parameters is [] ? ["T"] : parameters)
        {
            var declared = Parameter(type, parameter, defaulted);

            if(!defaulted)
            {
                declared.ConstraintsList.Add(new ConstructorConstraint([]));
            }
        }

        return type;
    }

    private static void Declare(ConcreteType source, IMistType built, bool defaulted)
    {
        Expression value = defaulted ? new DefaultExpression(HandBuiltModel.Node(), built)
            : new NewExpression(HandBuiltModel.Node(), built, [], null, [], []);
        source.MethodsList.Add(new Method("Mk", built, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = source,
            Scope = source.Scope,
            Body = HandBuiltModel.Block(new ReturnStatement(value, built)),
        });
    }

    private static string Emit(ConcreteType type)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var model = new ProgramModelClass();

        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}