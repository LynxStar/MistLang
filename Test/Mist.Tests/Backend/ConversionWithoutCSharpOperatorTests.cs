using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Conversions Mist allows (cast-operators Requirements 6 and 14.3) and C# has no operator for, against the ones it has.
/// </summary>
public sealed class ConversionWithoutCSharpOperatorTests
{
    private readonly HandBuiltModel model = new();

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("to an abstract", true)]
    [InlineData("from an abstract", true)]
    [InlineData("to an optional abstract", true)]
    [InlineData("to unknown", true)]
    [InlineData("to its base", true)]
    [InlineData("from its base", true)]
    [InlineData("to a derived class", true)]
    [InlineData("from a derived class", true)]
    [InlineData("to the closing it derives from", true)]
    [InlineData("to another closing of its base", false)]
    [InlineData("to a class closed with unknown", true)]
    [InlineData("from a class closed with unknown", true)]
    [InlineData("to an unrelated class", false)]
    [InlineData("to a primitive", false)]
    public void AClassConversionIsAMethodExactlyWhereCSharpRefusesTheOperator(string conversion, bool method)
    {
        var shape = Abstract("IShape");
        var fruit = HandBuiltModel.Class("Fruit");
        var banana = HandBuiltModel.Class("Banana", fruit);
        var plantain = HandBuiltModel.Class("Plantain", banana);
        var crate = HandBuiltModel.Class("Crate<>");
        crate.TypeParametersList.Add(new TypeParameter("T", 0, crate.Scope, crate));
        var packed = HandBuiltModel.Class("Packed", Closed(crate, "Int32"));
        var declared = conversion switch
        {
            "to an abstract" => HandBuiltModel.Conversion(banana, banana, shape),
            "from an abstract" => HandBuiltModel.Conversion(banana, shape, banana),
            "to an optional abstract" => HandBuiltModel.Conversion(banana, banana, model.Interner.GetOrCreateUnionType([shape, model.Type("Void")])),
            "to unknown" => HandBuiltModel.Conversion(banana, banana, UnknownType.Instance),
            "to its base" => HandBuiltModel.Conversion(banana, banana, fruit),
            "from its base" => HandBuiltModel.Conversion(banana, fruit, banana),
            "to a derived class" => HandBuiltModel.Conversion(banana, banana, plantain),
            "from a derived class" => HandBuiltModel.Conversion(banana, plantain, banana),
            "to the closing it derives from" => HandBuiltModel.Conversion(packed, packed, Closed(crate, "Int32")),
            "to another closing of its base" => HandBuiltModel.Conversion(packed, packed, Closed(crate, "String")),
            "to a class closed with unknown" => HandBuiltModel.Conversion(banana, banana, new ConstructedType(crate, [UnknownType.Instance])),
            "from a class closed with unknown" => HandBuiltModel.Conversion(banana, new ConstructedType(crate, [UnknownType.Instance]), banana),
            "to an unrelated class" => HandBuiltModel.Conversion(banana, banana, HandBuiltModel.Class("Stone")),
            _ => HandBuiltModel.Conversion(banana, banana, model.Type("Int32")),
        };

        Assert.Equal(method, OperatorMethods.Applies(declared));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("to its base", true)]
    [InlineData("to its optional base", false)]
    [InlineData("from its base", false)]
    [InlineData("to an abstract", true)]
    public void AStructConversionIsAMethodWhereItWouldRepeatTheWideningOrMeetAnInterface(string conversion, bool method)
    {
        var coin = HandBuiltModel.Struct("Coin");
        var penny = HandBuiltModel.Struct("Penny");
        penny.BaseType = coin;
        var declared = conversion switch
        {
            "to its base" => HandBuiltModel.Conversion(penny, penny, coin),
            "to its optional base" => HandBuiltModel.Conversion(penny, penny, model.Interner.GetOrCreateUnionType([coin, model.Type("Void")])),
            "from its base" => HandBuiltModel.Conversion(penny, coin, penny),
            _ => HandBuiltModel.Conversion(penny, penny, Abstract("IShape")),
        };

        Assert.Equal(method, OperatorMethods.Applies(declared));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void TheDeclarationAndAnImplicitUseAgreeOnTheMethodsName()
    {
        var shape = Abstract("IShape");
        var banana = HandBuiltModel.Class("Banana");
        var conversion = new CastOperator(shape, new Parameter("value", banana), true, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = banana,
            Body = HandBuiltModel.Block(),
        };
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        CastOperatorEmitter.Emit(conversion, writer, diagnostics);
        var use = BodyEmitter.Render(Converted(conversion, banana, shape, shape), diagnostics);

        var name = OperatorMethods.Name(conversion);
        Assert.Contains($"static {TypeNameEmitter.Emit(shape)} {name}({TypeNameEmitter.Emit(banana)} value)", writer.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("operator", writer.ToString(), StringComparison.Ordinal);
        Assert.Equal($"Probe.Banana.{name}(banana)", use);
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AConversionFromAClassClosedWithUnknownIsCalledWithAnObjectSoItsResultKeepsItsType()
    {
        var crate = HandBuiltModel.Class("Crate<>");
        crate.TypeParametersList.Add(new TypeParameter("T", 0, crate.Scope, crate));
        var banana = HandBuiltModel.Class("Banana");
        var view = new ConstructedType(crate, [UnknownType.Instance]);
        var conversion = HandBuiltModel.Conversion(banana, view, banana);
        var operand = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("crate", view));

        var use = BodyEmitter.Render(
            new ImplicitConversionExpression(HandBuiltModel.Node(), operand, banana, [new ConversionFunction(conversion, view, banana)]), new DiagnosticBag());

        Assert.EndsWith($"Banana.{OperatorMethods.Name(conversion)}((object)(crate))", use, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AResultEnteringAUnionThroughAnAbstractConstituentIsWrappedOnce()
    {
        var shape = Abstract("IShape");
        var banana = HandBuiltModel.Class("Banana");
        var conversion = HandBuiltModel.Conversion(banana, banana, shape);
        var union = model.Interner.GetOrCreateUnionType([shape, model.Type("Int32")]);
        var writer = new CSharpWriter();

        BodyEmitter.EmitEntering(Converted(conversion, banana, shape, union), union, writer, new DiagnosticBag());

        Assert.Equal(
            $"Union_IShape_Int32.FromIShape(Probe.Banana.{OperatorMethods.Name(conversion)}(banana))",
            writer.ToString());
    }

    private static ImplicitConversionExpression Converted(CastOperator conversion, ClassType from, IMistType result, IMistType target)
    {
        var node = HandBuiltModel.Node();
        var operand = new LocalReferenceExpression(node, new LocalVariable("banana", from));
        return new ImplicitConversionExpression(node, operand, target, [new ConversionFunction(conversion, from, result)]);
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Public },
        };
    }

    private ConstructedType Closed(ClassType definition, string argument)
    {
        return model.Interner.GetOrCreateConstructedType(definition, [model.Type(argument)]);
    }
}