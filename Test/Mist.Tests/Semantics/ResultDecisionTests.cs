using System.Reflection;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ResultDecisionTests
{
    private readonly ResultModel shapes = new();

    [Fact]
    public void OnlyTheSelectedAssemblyProvidesResultDecisions()
    {
        var target = typeof(ResultDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(ResultTypes).Assembly;

        foreach(var type in new[]
        {
            typeof(ResultCase), typeof(ResultShape), typeof(ResultProjection), typeof(ResultRecognition), typeof(ResultSelection), typeof(ResultConstruction),
            typeof(ResultPropagation), typeof(IResultConversions), typeof(IResultConstructionSteps), typeof(IResultPropagationSteps),
        })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    [Theory]
    [InlineData("Standard", "Result<,>", 2, true, null)]
    [InlineData("Standard", "Result<,>", 1, false, null)]
    [InlineData("Probe", "Result<,>", 2, false, null)]
    [InlineData("Standard", "ResultSuccess<>", 1, false, ResultCase.Success)]
    [InlineData("Standard", "ResultFailure<>", 1, false, ResultCase.Failure)]
    [InlineData("Standard", "ResultFailure<>", 2, false, null)]
    [InlineData("Probe", "ResultSuccess<>", 1, false, null)]
    public void StandardsNameAndArityMakeAResultOrAProjection(string space, string name, int arity, bool result, object? projected)
    {
        var source = new ClassType(name, space, null, null, null);
        var storage = new ClassType("Stored", space, null, null, null) { ProjectionSource = source };
        IMistType[] arguments = arity == 2 ? [shapes.Integer, shapes.Text] : [shapes.Integer];

        foreach(var definition in new[] { source, storage })
        {
            var type = new ConstructedType(definition, arguments);
            var found = ResultTypes.Of(type);
            var projection = ResultTypes.Projection(type);

            Assert.Equal(result, found is not null);
            Assert.Equal(projected, projection?.Case);
            if(found is not null)
            {
                Assert.Same(type, found.Type);
                Assert.Same(shapes.Integer, found.Success);
                Assert.Same(shapes.Text, found.Error);
            }
        }
    }

    [Theory]
    [InlineData("IsSuccess", true, true, false)]
    [InlineData("Value", true, false, true)]
    [InlineData("Other", true, false, false)]
    [InlineData("Value", false, false, false)]
    [InlineData("IsSuccess", false, false, false)]
    public void OnlyAPropertyAResultDeclaresIsItsTagOrPayload(string name, bool onResult, bool tag, bool payload)
    {
        var owner = onResult ? shapes.Definition : HandBuiltModel.Class("Holder");
        var member = new PropertyResult(new Property(name, shapes.Integer, default) { DeclaringType = owner }, owner, []);

        Assert.Equal(tag, ResultTypes.IsTag(member));
        Assert.Equal(payload, ResultTypes.IsPayload(member));
        Assert.False(ResultTypes.IsPayload(new PropertyResult(new Property("Value", shapes.Integer, default), shapes.Definition, [])));
        Assert.False(ResultTypes.IsTag(null));
    }

    [Theory]
    [InlineData("value", ResultCase.Success, "convert Int32, convert String, constant String")]
    [InlineData("constant", ResultCase.Failure, "convert Int32, constant Int32, convert String, constant String")]
    [InlineData("both", null, "convert Int32, convert String")]
    [InlineData("neither", null, "convert Int32, constant Int32, convert String, constant String")]
    public void BothCasesAreAskedSuccessFirstAndTheConstantOnlyAfterTheConversion(string shape, object? selected, string asked)
    {
        var conversions = new Conversions
        {
            Converting = shape switch { "value" => [shapes.Integer], "both" => [shapes.Integer, shapes.Text], _ => [] },
            Constant = shape == "constant" ? shapes.Text : null,
        };

        Assert.Equal(selected, ResultSelection.Select(Shape(shapes.Integer, shapes.Text), shapes.Boolean, conversions, TypeReading.Instance));
        Assert.Equal(asked, string.Join(", ", conversions.Asked));
    }

    [Theory]
    [InlineData(true, true, "convert Int32")]
    [InlineData(false, true, "convert String")]
    [InlineData(true, false, "convert Int32")]
    [InlineData(false, false, "convert String")]
    public void AProjectionAsksOnlyItsOwnCaseAndNeverTheConstant(bool success, bool fits, string asked)
    {
        var conversions = new Conversions { Converting = fits ? [shapes.Integer, shapes.Text] : [], Constant = success ? shapes.Integer : shapes.Text };
        ResultCase? expected = !fits ? null : success ? ResultCase.Success : ResultCase.Failure;

        var selected = ResultSelection.Select(Shape(shapes.Integer, shapes.Text), shapes.Projection(shapes.Boolean, success), conversions, TypeReading.Instance);

        Assert.Equal(expected, selected);
        Assert.Equal(asked, string.Join(", ", conversions.Asked));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ANestedResultPayloadTakesOnlyTheIdenticalResult(bool identical, bool fits)
    {
        var nested = shapes.Result(shapes.Integer, shapes.Text);
        var from = identical ? nested : shapes.Integer;
        var conversions = new Conversions { Converting = [nested], Elements = [nested], Constant = nested };

        Assert.Equal(fits, ResultSelection.Fits(from, nested, readsConstant: true, conversions, TypeReading.Instance));
        Assert.Equal(fits ? ResultCase.Success : null, ResultSelection.SelectTuple(Shape(nested, shapes.Text), from, conversions, TypeReading.Instance));
    }

    [Theory]
    [InlineData(true, false, ResultCase.Success)]
    [InlineData(false, true, ResultCase.Failure)]
    [InlineData(true, true, null)]
    [InlineData(false, false, null)]
    public void ATupleEntersTheOnlyCaseItsElementsFitWithoutTheConstant(bool success, bool failure, object? selected)
    {
        var conversions = new Conversions { Elements = [.. Chosen(success, shapes.Integer), .. Chosen(failure, shapes.Text)], Constant = shapes.Integer };

        Assert.Equal(selected, ResultSelection.SelectTuple(Shape(shapes.Integer, shapes.Text), shapes.Boolean, conversions, TypeReading.Instance));
        Assert.DoesNotContain(conversions.Asked, question => question.StartsWith("constant", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("wrapped", "project, convert wrapped, construct wrapped as Failure")]
    [InlineData("owning projection", "project, own, read moving, convert read, construct read as Failure")]
    [InlineData("projection", "project, own, read, convert read, construct read as Failure")]
    [InlineData("value", "project, convert value, construct value as Failure")]
    public void ThePayloadIsUnwrappedReadOrWholeAndConvertedOnce(string shape, string steps)
    {
        var value = new Value(shape, shape.Contains("projection", StringComparison.Ordinal) ? shapes.Projection(shapes.Text, success: false) : shapes.Text);
        var log = new Steps { Wrapped = shape == "wrapped" ? new Value(shape, shapes.Text) : null, Owns = shape == "owning projection" };

        _ = ResultConstruction.Construct(value, Shape(shapes.Integer, shapes.Text), ResultCase.Failure, log, TypeReading.Instance);

        Assert.Equal(steps, string.Join(", ", log.Taken));
        Assert.Same(shapes.Text, log.Target);
        Assert.Same(value, log.Anchor);
    }

    [Theory]
    [InlineData(false, true, 1, "project")]
    [InlineData(true, false, 1, "project, own")]
    [InlineData(true, true, 2, "project, own")]
    [InlineData(true, true, 1, "project, own, form wrapped")]
    public void OnlyAnOwningProjectionWithOneConstructorIsFormedFromItsReceiver(bool wraps, bool owns, int constructors, string steps)
    {
        var type = shapes.Projection(shapes.Text, success: true);
        var definition = (ClassType)type.Definition;
        while(definition.ConstructorsList.Count < constructors)
        {
            definition.ConstructorsList.Add(new Constructor(definition.Name, definition, [], default));
        }

        var call = new Value("call", type);
        var log = new Steps { Wrapped = wraps ? new Value("wrapped", shapes.Text) : null, Owns = owns };

        var formed = ResultConstruction.Formed(call, log);

        Assert.Equal(steps, string.Join(", ", log.Taken));
        Assert.Equal(!steps.Contains("form", StringComparison.Ordinal), ReferenceEquals(call, formed));
    }

    [Theory]
    [InlineData("plain operand", "keep")]
    [InlineData("result return", "error String, convert to Boolean, construct as Failure, propagate Failure")]
    [InlineData("plain return", "error String, convert to Int64, propagate converted")]
    [InlineData("uninferred return", "error String, convert to none, propagate converted")]
    public void PropagationReadsTheErrorOnceAndConstructsAFailureOnlyForAResultReturn(string shape, string steps)
    {
        var operand = new Value("operand", shape == "plain operand" ? shapes.Integer : shapes.Result(shapes.Integer, shapes.Text));
        IMistType? returned = shape switch
        {
            "plain return" => shapes.Built.Type("Int64"),
            "uninferred return" => null,
            _ => shapes.Result(shapes.Integer, shapes.Boolean),
        };
        var log = new Propagations();

        _ = ResultPropagation.Bind(operand, returned, log, TypeReading.Instance);

        Assert.Equal(steps, string.Join(", ", log.Taken));
        Assert.Same(shape == "result return" ? returned : null, log.Constructed);
    }

    [Theory]
    [InlineData("(void)!", true)]
    [InlineData("void!", true)]
    [InlineData("value!", false)]
    [InlineData("(void)!.Value", false)]
    public void OnlyAPropagatedTypeLiteralOrParenthesisKeepsTheWholeTarget(string expression, bool keeps)
    {
        var target = ResultPropagation.ProjectionTarget(ParsedSyntax.Postfix(expression), shapes.Integer, TypeReading.Instance);

        Assert.Same(keeps ? shapes.Integer : null, target);
    }

    private ResultShape Shape(IMistType success, IMistType error)
    {
        return new ResultShape(shapes.Result(success, error), success, error);
    }

    private static IMistType[] Chosen(bool chosen, IMistType type)
    {
        return chosen ? [type] : [];
    }

    private sealed class Value(string name, IMistType type) : IFailureValue
    {
        public string Name { get; } = name;

        public IMistType Type { get; } = type;
    }

    private sealed class Conversions : IResultConversions
    {
        public List<string> Asked { get; } = [];

        public IMistType[] Converting { get; init; } = [];

        public IMistType[] Elements { get; init; } = [];

        public IMistType? Constant { get; init; }

        public bool IsIdentity(IMistType from, IMistType to)
        {
            return ReferenceEquals(from, to);
        }

        public bool Converts(IMistType from, IMistType to)
        {
            Asked.Add($"convert {to.Name}");
            return Converting.Contains(to);
        }

        public bool ConstantFits(IMistType from, IMistType to)
        {
            Asked.Add($"constant {to.Name}");
            return ReferenceEquals(Constant, to);
        }

        public bool AcceptsElements(IMistType target)
        {
            return Elements.Contains(target);
        }
    }

    private sealed class Steps : IResultConstructionSteps
    {
        public List<string> Taken { get; } = [];

        public Value? Wrapped { get; init; }

        public bool Owns { get; init; }

        public IMistType? Target { get; private set; }

        public IFailureValue? Anchor { get; private set; }

        public IFailureValue? Projected(IFailureValue value)
        {
            Taken.Add("project");
            return Wrapped;
        }

        public bool IsOwned(IMistType subject)
        {
            Taken.Add("own");
            return Owns;
        }

        public IFailureValue ReadPayload(IFailureValue projection, IConcreteType definition, IMistType payload, bool moves)
        {
            Taken.Add(moves ? "read moving" : "read");
            return new Value("read", payload);
        }

        public IFailureValue Convert(IFailureValue value, IMistType target)
        {
            Taken.Add($"convert {((Value)value).Name}");
            Target = target;
            return value;
        }

        public IFailureValue Construct(IFailureValue value, IFailureValue payload, ResultCase selected)
        {
            Taken.Add($"construct {((Value)payload).Name} as {selected}");
            Anchor = value;
            return payload;
        }

        public IFailureValue Own(IFailureValue call, IConstructedType projection, IConstructor constructor, IFailureValue payload)
        {
            Taken.Add($"form {((Value)payload).Name}");
            return payload;
        }
    }

    private sealed class Propagations : IResultPropagationSteps
    {
        private readonly Value kept = new("kept", HandBuiltModel.Class("Kept"));

        public List<string> Taken { get; } = [];

        public IConstructedType? Constructed { get; private set; }

        public IFailureValue Keep()
        {
            Taken.Add("keep");
            return kept;
        }

        public IFailureValue ReadError(IMistType error)
        {
            Taken.Add($"error {error.Name}");
            return new Value("error", error);
        }

        public IFailureValue Convert(IFailureValue value, IMistType? target)
        {
            Taken.Add($"convert to {target?.Name ?? "none"}");
            return new Value("converted", value.Type);
        }

        public IFailureValue Construct(IFailureValue payload, IConstructedType result, ResultCase selected)
        {
            Taken.Add($"construct as {selected}");
            Constructed = result;
            return new Value(selected.ToString(), result);
        }

        public IFailureValue Propagate(ResultShape result, IFailureValue error, IFailureValue returned)
        {
            Taken.Add($"propagate {((Value)returned).Name}");
            return returned;
        }
    }
}