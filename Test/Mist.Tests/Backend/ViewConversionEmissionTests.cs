using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.Semantics;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ViewConversionEmissionTests : IDisposable
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType wrap = UnknownViewDecisionTests.Generic("Wrap<>", null, "T");
    private readonly ConstructedType bag;
    private readonly CastOperator into;
    private readonly CastOperator from;
    private readonly CastOperator number;

    public ViewConversionEmissionTests()
    {
        var element = wrap.TypeParametersList[0];
        var self = new ConstructedType(wrap, [element]);
        bag = new ConstructedType(UnknownViewDecisionTests.Generic("Bag<>", null, "T"), [UnknownType.Instance]);
        into = HandBuiltModel.Conversion(wrap, element, self);
        from = HandBuiltModel.Conversion(wrap, self, element);
        number = HandBuiltModel.Conversion(wrap, model.Type("Int32"), self);
        UnknownClosings.Reset();
    }

    public void Dispose()
    {
        UnknownClosings.Reset();
    }

    [Theory]
    [InlineData("into", true, "((dynamic)MistǀUnknownClosing.Mark(Probe.Wrap<dynamic>.__mistConversion0((object)(k)), typeof(Probe.Wrap<Probe.Bag<object>>)))")]
    [InlineData("into", false, "((dynamic)MistǀUnknownClosing.Mark(Probe.Wrap<dynamic>.__mistConversion0((object)(k)), typeof(Probe.Wrap<Probe.Bag<object>>)))")]
    [InlineData("from", true, "((dynamic)MistǀUnknownClosing.Mark(((dynamic)(k)).__mistConversion1_0(), typeof(Probe.Bag<object>)))")]
    [InlineData("from", false, "((dynamic)MistǀUnknownClosing.Mark(((dynamic)(k)).__mistConversion1_0(), typeof(Probe.Bag<object>)))")]
    [InlineData("number", true, "((dynamic)MistǀUnknownClosing.Mark(Probe.Wrap<dynamic>.__mistConversion2(k), typeof(Probe.Wrap<Probe.Bag<object>>)))")]
    public void AConversionAtAClosingHoldingAViewCallsItsOperator(string conversion, bool isImplicit, string expected)
    {
        var made = Conversion(conversion, bag, isImplicit);
        using var scope = ViewConversions.Enter([made], [Closing(bag)]);

        Assert.Equal(expected, BodyEmitter.Render(made, new DiagnosticBag()));
        Assert.Contains("public static object? Mark(object? value", Runtime(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("into", "Probe.Wrap<int>.__mistConversion0(k)")]
    [InlineData("from", "((int)(k))")]
    public void AConversionAtAClosingCSharpSpellsKeepsItsType(string conversion, string expected)
    {
        var made = Conversion(conversion, model.Type("Int32"), isImplicit: true);
        using var scope = ViewConversions.Enter([made], [Closing(bag)]);

        Assert.Equal(expected, BodyEmitter.Render(made, new DiagnosticBag()));
        Assert.DoesNotContain("Mark(", Runtime(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "public static Probe.Wrap<T> __mistConversion0(T value)")]
    [InlineData(false, "public static implicit operator Probe.Wrap<T>(T value)")]
    public void AnOperatorFromTheParameterIsAMethodOnlyWhereAViewClosesItsType(bool viewed, string signature)
    {
        IReadOnlyList<ConstructedType> closings = viewed ? [Closing(bag)] : [Closing(model.Type("Int32"))];
        using var scope = ViewConversions.Enter([Conversion("into", model.Type("Int32"), isImplicit: true)], closings);

        Assert.Contains(signature, Declared(into), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperatorToTheParameterStaysBesideTheMethodAnObjectAnswers()
    {
        var element = new TypeParameter("T", 0, new Scope(null), null!);
        var derived = HandBuiltModel.Class("Big<>", new ConstructedType(wrap, [element]));
        derived.TypeParametersList.Add(element);
        var closing = new ConstructedType(derived, [element]);
        var leaving = HandBuiltModel.Conversion(derived, closing, element);
        var viewed = new ConstructedType(derived, [bag]);
        var value = new ImplicitConversionExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(viewed, "k"), bag, [new ConversionFunction(leaving, viewed, bag)]);
        using var scope = ViewConversions.Enter([Conversion("from", bag, isImplicit: true), value], [Closing(bag), viewed]);

        Assert.Contains("implicit operator T(Probe.Wrap<T> value)", Declared(from), StringComparison.Ordinal);
        Assert.Contains("public T __mistConversion1_0() => (T)this;", Declared(from), StringComparison.Ordinal);
        Assert.Contains("public T __mistConversion0_1() => (T)this;", Declared(leaving), StringComparison.Ordinal);
        Assert.DoesNotContain("__mistConversion", Declared(HandBuiltModel.Conversion(wrap, new ConstructedType(wrap, [wrap.TypeParametersList[0]]), model.Type("String"))), StringComparison.Ordinal);
    }

    private ConstructedType Closing(IMistType argument)
    {
        return new ConstructedType(wrap, [argument]);
    }

    private Expression Conversion(string conversion, IMistType argument, bool isImplicit)
    {
        var (operation, source, target) = conversion switch
        {
            "into" => (into, argument, (IMistType)Closing(argument)),
            "from" => (from, Closing(argument), argument),
            _ => (number, model.Type("Int32"), Closing(argument)),
        };
        var function = new ConversionFunction(operation, source, target) { Closing = TypeSubstitution.ForReceiver(Closing(argument)) };
        var value = HandBuiltRefinements.Local(source, "k");
        return isImplicit ? new ImplicitConversionExpression(HandBuiltModel.Node(), value, target, [function]) : new CastExpression(HandBuiltModel.Node(), value, target, [function], target);
    }

    private static string Declared(CastOperator operation)
    {
        var writer = new CSharpWriter();
        CastOperatorEmitter.Emit(operation, writer, new DiagnosticBag());
        ViewConversions.Emit(operation, writer);
        return writer.ToString();
    }

    private static string Runtime()
    {
        var writer = new CSharpWriter();
        UnknownClosings.Emit(writer);
        return writer.ToString();
    }
}