using System.Globalization;
using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ImplicitConversionSelectionTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData("declaration")]
    [InlineData("assignment")]
    [InlineData("return")]
    [InlineData("argument")]
    [InlineData("construction")]
    [InlineData("chain")]
    [InlineData("function value")]
    [InlineData("field initializer")]
    [InlineData("property initializer")]
    [InlineData("getter")]
    [InlineData("lambda result")]
    [InlineData("array element")]
    [InlineData("tuple element")]
    [InlineData("coalesce")]
    [InlineData("object initializer entry")]
    [InlineData("collection element")]
    [InlineData("switch arm")]
    [InlineData("operator operand")]
    [InlineData("indexer argument")]
    [InlineData("foreach variable")]
    [InlineData("deconstruction target")]
    public void AValueReachingItsSlotThroughADeclaredImplicit_RecordsTheOperatorAtEverySite(string site)
    {
        var conversion = Assert.IsType<ImplicitConversionExpression>(ConvertedAt(site));

        Assert.Equal("Probe.Fahrenheit", conversion.Operator?.TargetType.FullyQualifiedName);
        Assert.Equal("Probe.Celsius", conversion.ParameterType?.FullyQualifiedName);
        Assert.Equal("Probe.Celsius", conversion.Operand.Type.FullyQualifiedName);
        Assert.Equal("Probe.Fahrenheit", conversion.Type.FullyQualifiedName);
        Assert.Same(conversion.Type, conversion.TargetType);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ADeconstructionFromATupleLiteral_ConvertsTheLiteralsElementsAndNotTheTargets()
    {
        var f = new PlacementFragment();
        var deconstruction = f.Binding.BindStatement<TupleDeconstructionStatement>("(Fahrenheit first, int second) = (celsius, 1);");

        Assert.All(deconstruction.ElementConversions, Assert.Null);
        _ = Assert.IsType<ImplicitConversionExpression>(Assert.IsType<TupleLiteralExpression>(deconstruction.Initializer).Elements[0]);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void BetweenIntegralParametersNeitherContaining_TheConversionTies()
    {
        Assert.Equal(2, Gauge("Byte").AmbiguousOperators.Count);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int16")]
    [InlineData("UInt32")]
    public void ACastToOneParameterType_ChoosesThatOperator(string expectedParameterType)
    {
        Assert.Equal(expectedParameterType, Gauge(expectedParameterType).ParameterType?.Name);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOperatorAnsweringTheSlotsType_OutranksOneWideningIntoIt()
    {
        Assert.Equal(WellKnownTypes.Int64.FullyQualifiedName, Tally("Int64").Operator?.TargetType.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void EquallyGoodOperators_AreRecordedAsATieAndNoneIsCalled()
    {
        var conversion = Tally("Double");

        Assert.Null(conversion.Operator);
        Assert.Equal(2, conversion.AmbiguousOperators.Count);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnEnumReachesAnOperatorOnItsUnderlyingValue_WhichIsLossless()
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var priority = HandBuiltModel.Enum("Priority", integer);
        var meters = HandBuiltModel.Class("Meters");
        var feet = HandBuiltModel.Class("Feet");
        _ = HandBuiltModel.Conversion(feet, meters, feet);
        var expected = HandBuiltModel.Conversion(feet, integer, feet);

        var conversion = At(model, HandBuiltModel.Literal(priority, 6L), feet);

        Assert.Same(expected, conversion.Operator);

        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, conversion.ParameterType?.FullyQualifiedName);
        Assert.Equal("Probe.Priority", conversion.Operand.Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnOperatorWhoseResultReachesTheSlotLosslessly_IsCalled()
    {
        var conversion = Tally("Union");

        Assert.Equal(WellKnownTypes.Int32.FullyQualifiedName, conversion.Type.FullyQualifiedName);
        _ = Assert.IsType<UnionType>(conversion.TargetType);
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnIntegerConstant_CallsTheOperatorWhoseParameterItFits()
    {
        var model = new HandBuiltModel();
        var crate = HandBuiltModel.Class("Crate");
        var octet = model.Type("Byte");
        _ = HandBuiltModel.Conversion(crate, octet, crate);
        _ = HandBuiltModel.Conversion(crate, model.Type("String"), crate);

        var value = new LiteralExpression(ParsedSyntax.Expression("2"), 2, model.Type("Int32"));

        Assert.Same(octet, At(model, value, crate).ParameterType);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32", false, "Standard.Int32", "Probe.Box<Int32>")]
    [InlineData("Int64", false, "Standard.Int64", "Probe.Box<Int64>")]
    [InlineData("Int32", true, "Probe.Box<Int32>", "Standard.Int32")]
    public void AConstructedTypesOperator_IsSubstitutedThroughItsArguments(string argument, bool unbox, string parameter, string result)
    {
        var model = new HandBuiltModel();
        var box = Box(model, model.Type(argument));
        var integer = model.Type("Int32");
        var source = unbox
            ? HandBuiltModel.Literal(HandBuiltModel.Class("IntBox", box))
            : new LiteralExpression(ParsedSyntax.Expression("5"), 5, integer);
        var conversion = At(model, source, unbox ? integer : box);

        Assert.Equal(parameter, conversion.ParameterType?.FullyQualifiedName);
        Assert.Equal(result, conversion.Type.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Celsius", "unknown")]
    [InlineData("5", "Int64")]
    [InlineData("2", "Byte")]
    [InlineData("Reading", "Feet")]
    [InlineData("Celsius", "Kelvin")]
    [InlineData("5", "Box<String>")]
    public void AValueNeedingNoDeclaredImplicitOrMoreThanOne_IsLeftUnwrapped(string source, string destination)
    {
        var model = new HandBuiltModel();
        var celsius = HandBuiltModel.Class("Celsius");
        var fahrenheit = HandBuiltModel.Class("Fahrenheit");
        var kelvin = HandBuiltModel.Class("Kelvin");
        _ = HandBuiltModel.Conversion(celsius, celsius, fahrenheit);
        _ = HandBuiltModel.Conversion(celsius, celsius, kelvin, isImplicit: false);
        var meters = HandBuiltModel.Class("Meters");
        var reading = HandBuiltModel.Class("Reading");
        var feet = HandBuiltModel.Class("Feet");
        _ = HandBuiltModel.Conversion(reading, reading, meters);
        _ = HandBuiltModel.Conversion(feet, meters, feet);
        _ = HandBuiltModel.Conversion(feet, model.Type("Int32"), feet);
        var value = source switch
        {
            "Celsius" => HandBuiltModel.Literal(celsius),
            "Reading" => HandBuiltModel.Literal(reading),
            _ => new LiteralExpression(ParsedSyntax.Expression(source), int.Parse(source, CultureInfo.InvariantCulture), model.Type("Int32")),
        };
        var target = destination switch
        {
            "unknown" => UnknownType.Instance,
            "Feet" => feet,
            "Kelvin" => kelvin,
            "Box<String>" => Box(model, model.Type("String")),
            _ => (IMistType)model.Type(destination),
        };

        Assert.Same(value, ImplicitConversions.At(value, target, model.Interner));
    }

    private static ImplicitConversionExpression At(HandBuiltModel model, Expression operand, IMistType target)
    {
        var conversion = Assert.IsType<ImplicitConversionExpression>(ImplicitConversions.At(operand, target, model.Interner));

        Assert.Same(operand, conversion.Operand);
        Assert.Same(target, conversion.TargetType);
        return conversion;
    }

    private static ImplicitConversionExpression Gauge(string source)
    {
        var model = new HandBuiltModel();
        var gauge = HandBuiltModel.Class("Gauge");
        _ = HandBuiltModel.Conversion(gauge, model.Type("UInt32"), gauge);
        _ = HandBuiltModel.Conversion(gauge, model.Type("Int16"), gauge);

        return At(model, HandBuiltModel.Literal(model.Type(source)), gauge);
    }

    private static ImplicitConversionExpression Tally(string target)
    {
        var model = new HandBuiltModel();
        var tally = HandBuiltModel.Class("Tally");
        var integer = model.Type("Int32");
        _ = HandBuiltModel.Conversion(tally, tally, integer);
        _ = HandBuiltModel.Conversion(tally, tally, model.Type("Int64"));
        var targetType = target == "Union"
            ? model.Interner.GetOrCreateUnionType([integer, model.Type("String")])
            : model.Type(target);

        return At(model, HandBuiltModel.Literal(tally), targetType);
    }

    private static ConstructedType Box(HandBuiltModel model, IMistType argument)
    {
        var box = HandBuiltModel.Class("Box<>");
        var t = box.AddTypeParameter("T");
        var open = model.Interner.GetOrCreateConstructedType(box, [t]);
        _ = HandBuiltModel.Conversion(box, t, open);
        _ = HandBuiltModel.Conversion(box, open, t);
        return model.Interner.GetOrCreateConstructedType(box, [argument]);
    }

    private static Expression? ConvertedAt(string site)
    {
        var fragment = new PlacementFragment();
        var f = fragment.Binding;
        var direct = site switch
        {
            "declaration" => f.BindStatement<LocalDeclarationStatement>("Fahrenheit f = celsius;").Initializer,
            "assignment" => f.BindExpression<AssignmentExpression>("held = celsius").Value,
            "return" => Assert.IsType<ReturnStatement>(StatementBinder.BindStatement(
                ParsedSyntax.Statement("return celsius;"), new BindingContext(f.Scope, fragment.Fahrenheit), f.Builder)).Value,
            "argument" => f.BindExpression<InvocationExpression>("Sink.Take(celsius)").Arguments[0],
            "construction" => f.BindExpression<NewExpression>("new Sink(celsius)").Arguments[0],
            "chain" => fragment.BindChainArgument(),
            "function value" => f.BindExpression<InvocationExpression>("take(celsius)").Arguments[0],
            "field initializer" => fragment.BindStoredInitializer(field: true),
            "property initializer" => fragment.BindStoredInitializer(field: false),
            "getter" => fragment.BindGetter(),
            "lambda result" => Assert.IsType<LambdaExpression>(
                f.BindStatement<LocalDeclarationStatement>("func<Celsius, Fahrenheit> convert = c => c;").Initializer).Result,
            "array element" => Assert.IsType<ArrayLiteralExpression>(
                f.BindStatement<LocalDeclarationStatement>("Fahrenheit[] temps = [celsius];").Initializer).Elements[0],
            "tuple element" => Assert.IsType<TupleLiteralExpression>(
                f.BindStatement<LocalDeclarationStatement>("(Fahrenheit, int) temps = (celsius, 1);").Initializer).Elements[0],
            "coalesce" => Assert.IsType<CoalesceExpression>(
                f.BindStatement<LocalDeclarationStatement>("Fahrenheit f = maybe ?? celsius;").Initializer).Right,
            "object initializer entry" => f.BindExpression<NewExpression>("new Store { Held = celsius }").Initializer[0].Value,
            "collection element" => f.BindExpression<NewExpression>("new Store { celsius }").Initializer[0].Value,
            "switch arm" => Assert.IsType<SwitchExpression>(
                f.BindStatement<LocalDeclarationStatement>("Fahrenheit f = flag switch { true => celsius, false => celsius };").Initializer).Arms[0].Result,
            "operator operand" => f.BindExpression<BinaryExpression>("held + celsius").Right,
            "indexer argument" => f.BindExpression<IndexExpression>("store[celsius]").Index,
            "foreach variable" => f.BindStatement<ForEachStatement>("foreach(Fahrenheit each in readings) { }").ElementConversion,
            "deconstruction target" => f.BindStatement<TupleDeconstructionStatement>("(Fahrenheit first, int second) = pair;").ElementConversions[0],
            _ => throw new ArgumentOutOfRangeException(nameof(site)),
        };

        Assert.False(f.Diagnostics.HasErrors, string.Join(Environment.NewLine, f.Diagnostics.ToImmutableArray().Select(d => d.Message)));
        return direct;
    }

    private sealed class PlacementFragment
    {
        private readonly ClassType celsius;
        private readonly ClassType sink;

        public BindingFragments Binding { get; } = new();

        public ClassType Fahrenheit { get; }

        public PlacementFragment()
        {
            var f = Binding;
            var model = f.Built;
            var integer = model.Type("Int32");
            celsius = f.DeclareClass("Celsius");
            _ = celsius.AddConstructor();
            Fahrenheit = f.DeclareClass("Fahrenheit");
            _ = HandBuiltModel.Conversion(celsius, celsius, Fahrenheit);
            Fahrenheit.OperatorsList.Add(new Operator(OperatorKind.Plus, integer,
                [new Parameter("left", Fahrenheit), new Parameter("right", Fahrenheit)],
                DeclarationFragments.Public with { IsStatic = true })
            { DeclaringType = Fahrenheit });

            sink = f.DeclareClass("Sink");
            _ = sink.AddConstructor(Fahrenheit);
            var take = new Method("Take", integer, [new Parameter("value", Fahrenheit)], DeclarationFragments.Public with { IsStatic = true })
            {
                DeclaringType = sink,
                Scope = sink.Scope,
            };
            sink.MethodsList.Add(take);

            var store = f.DeclareClass("Store");
            _ = store.AddConstructor();
            store.PropertiesList.Add(new Property("Held", Fahrenheit, DeclarationFragments.Public)
            {
                DeclaringType = store,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
            });
            store.IndexersList.Add(new Indexer(integer, [new Parameter("value", Fahrenheit)], DeclarationFragments.Public)
            {
                DeclaringType = store,
                Getter = new PropertyAccessor { IsAuto = true },
            });
            _ = BindingFragments.Member(store, "Add", model.Type("Void"), Fahrenheit);

            _ = f.Local("celsius", celsius);
            _ = f.Local("held", Fahrenheit);
            _ = f.Local("maybe", model.Interner.GetOrCreateUnionType([Fahrenheit, model.Type("Void")]));
            _ = f.Local("flag", model.Type("Boolean"));
            _ = f.Local("store", store);
            _ = f.Local("take", model.Interner.GetOrCreateFunctionType([Fahrenheit], integer));
            _ = f.Local("pair", model.Interner.GetOrCreateTupleType([celsius, integer]));
            _ = f.Local("readings", model.Interner.GetOrCreateConstructedType(f.DeclareArray(),
                [celsius, model.Interner.GetOrCreateUnknownValue(integer)]));
        }

        public Expression BindChainArgument()
        {
            var chained = Binding.DeclareClass("Chained", sink);
            var constructor = new Constructor("Chained", chained, [new Parameter("c", celsius)], DeclarationFragments.Public)
            {
                DeclaringType = chained,
                Scope = new MethodScope(chained.Scope),
                ChainKind = ConstructorChainKind.Base,
                ChainNode = ParsedSyntax.Parse(": base(c)", MistParser.WithPositions.ParseConstructorChain),
                Body = new Block(ParsedSyntax.Parse("{ }", MistParser.WithPositions.ParseBlock)),
            };
            BodyBinder.BindDelegate(constructor, Binding.Builder);
            Assert.Same(Assert.Single(sink.ConstructorsList), constructor.ChainedConstructor);

            return Assert.Single(constructor.ChainArgumentsList);
        }

        public Expression? BindStoredInitializer(bool field)
        {
            var store = Binding.DeclareClass("Defaults");
            var initializer = new UnresolvedExpression(ParsedSyntax.Expression("new Celsius()"));
            if(field)
            {
                var kept = new Field("Kept", Fahrenheit, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true })
                {
                    DeclaringType = store,
                    Initializer = initializer,
                };
                store.FieldsList.Add(kept);
                MemberBinder.BindAll([store], Binding.Builder);
                return kept.Initializer;
            }

            var held = new Property("Held", Fahrenheit, DeclarationFragments.Public)
            {
                DeclaringType = store,
                Getter = new PropertyAccessor { IsAuto = true },
                Setter = new PropertyAccessor { IsAuto = true },
                Initializer = initializer,
            };
            store.PropertiesList.Add(held);
            MemberBinder.BindAll([store], Binding.Builder);
            return held.Initializer;
        }

        public Expression? BindGetter()
        {
            var accessor = new PropertyAccessor { ExpressionBody = new UnresolvedExpression(ParsedSyntax.Expression("new Celsius()")) };
            var store = Binding.DeclareClass("Computed");
            var property = new Property("Current", Fahrenheit, DeclarationFragments.Public) { DeclaringType = store, Getter = accessor };
            store.PropertiesList.Add(property);
            MemberBinder.BindAll([store], Binding.Builder);

            return accessor.ExpressionBody;
        }
    }
}