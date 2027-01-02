using System.Reflection;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OptionalUnionDecisionTests
{
    private static readonly ClassType Present = Type("Item", "Probe");
    private static readonly ClassType Other = Type("Other", "Probe");
    private static readonly ClassType Void = Type("Void", "Standard");

    [Theory]
    [InlineData("Void", "Standard", true)]
    [InlineData("void", "Standard", false)]
    [InlineData("Void", "standard", false)]
    [InlineData("Void", "Probe", false)]
    [InlineData("Void", "", false)]
    public void VoidRecognitionUsesTheOrdinalQualifiedName(string name, string space, bool expected)
    {
        Assert.Equal(expected, OptionalUnion.IsVoid(Type(name, space)));
    }

    [Theory]
    [InlineData("present", false, false)]
    [InlineData("void", false, false)]
    [InlineData("empty", false, false)]
    [InlineData("one void", true, false)]
    [InlineData("no void", false, false)]
    [InlineData("first void", true, true)]
    [InlineData("last void", true, true)]
    [InlineData("wide", true, false)]
    [InlineData("nested", false, false)]
    [InlineData("contract only", false, false)]
    public void OnlyAnExactTwoArmConcreteUnionIsOptional(string shape, bool contains, bool optional)
    {
        var type = Shape(shape);

        Assert.Equal(contains, OptionalUnion.ContainsVoid(type));
        Assert.Equal(optional, OptionalUnion.IsOptional(type));
        Assert.Same(optional ? Present : null, OptionalUnion.InnerType(type));
    }

    [Fact]
    public void MalformedTwoVoidInnerExtractionRetainsItsFailure()
    {
        var type = new UnionType([Void, Type("Void", "Standard")]);

        Assert.True(OptionalUnion.IsOptional(type));
        _ = Assert.Throws<InvalidOperationException>(() => OptionalUnion.InnerType(type));
    }

    [Theory]
    [InlineData("unknown", true)]
    [InlineData("unknown value", true)]
    [InlineData("captured", true)]
    [InlineData("parameter", true)]
    [InlineData("error", true)]
    [InlineData("not projected", true)]
    [InlineData("source", false)]
    [InlineData("external", true)]
    [InlineData("constructed source", false)]
    [InlineData("constructed external", true)]
    [InlineData("constructed error", false)]
    [InlineData("wide", true)]
    [InlineData("void", false)]
    [InlineData("no void", false)]
    public void ConditionalAccessKeepsSpecialFormsAndUsesTheConstructedDefinition(string form, bool expected)
    {
        var type = Receiver(form);

        Assert.Equal(expected, OptionalUnion.AdmitsConditionalAccess(type));
    }

    [Theory]
    [InlineData("error")]
    [InlineData("void")]
    [InlineData("first void")]
    [InlineData("wide")]
    public void LiftRetainsFastPathIdentityWithoutUsingAnInterner(string shape)
    {
        var type = shape == "error" ? ErrorType.Instance : Shape(shape);
        Assert.Same(type, OptionalLifting.Lift(type, Void, null!));
    }

    [Fact]
    public void LiftSelectsTheOriginalTypeAndVoidInOrder()
    {
        var pair = OptionalDecisions.LiftConstituents(Present, Void, OptionalTypeFacts.Instance);

        Assert.Equal([Present, Void], pair!);
    }

    [Theory]
    [InlineData("present")]
    [InlineData("void")]
    [InlineData("empty")]
    [InlineData("one void")]
    [InlineData("no void")]
    public void RemovalRetainsIdentityWhenThereIsNoPresentRemainderToNormalize(string shape)
    {
        var type = Shape(shape);

        Assert.Same(type, OptionalLifting.NonVoidPortion(type, null!));
    }

    [Fact]
    public void RemovalKeepsEveryPresentArmInItsOriginalOrder()
    {
        IReadOnlyList<IMistType> input = [Other, Void, Present, Void, Other];
        var type = new UnionType(input);

        var remainder = OptionalDecisions.NonVoidConstituents(type, OptionalTypeFacts.Instance);

        Assert.Equal([Other, Present, Other], remainder!);
        Assert.Same(input, type.Constituents);
        Assert.Equal([Other, Void, Present, Void, Other], input);
    }

    [Theory]
    [InlineData("wide", "definition,union")]
    [InlineData("unknown", "definition,union,form")]
    [InlineData("source", "definition,union,form,external")]
    public void ConditionalEligibilityReadsFactsInOrderAndShortCircuits(string form, string expected)
    {
        var facts = new TracedFacts();

        _ = OptionalDecisions.AdmitsConditionalAccess(Receiver(form), facts);

        Assert.Equal(expected, string.Join(",", facts.Calls));
    }

    [Fact]
    public void TheForwardingApiUsesTheBuildSelectedDecisionAssembly()
    {
        var target = typeof(OptionalUnionDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.Equal(target, typeof(OptionalDecisions).Assembly.GetName().Name);
        Assert.Equal("Mist.Core", typeof(OptionalUnion).Assembly.GetName().Name);
    }

    private static IMistType Shape(string shape)
    {
        return shape switch
        {
            "present" => Present,
            "void" => Void,
            "empty" => new UnionType([]),
            "one void" => new UnionType([Void]),
            "no void" => new UnionType([Present, Other]),
            "first void" => new UnionType([Void, Present]),
            "last void" => new UnionType([Present, Void]),
            "wide" => new UnionType([Other, Void, Present]),
            "nested" => new UnionType([Present, new UnionType([Other, Void])]),
            "contract only" => new ContractUnion(),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
    }

    private static IMistType Receiver(string form)
    {
        var external = Type("External", "Probe");
        external.Assembly = MistAssembly.Ambient;
        return form switch
        {
            "unknown" => UnknownType.Instance,
            "unknown value" => new UnknownValueType(Present),
            "captured" => new SlotCapture("n", Present, Present, HandBuiltModel.Literal(Present, 1), 0).Value,
            "parameter" => new TypeParameter("T", 0, new Scope(null), Present),
            "error" => ErrorType.Instance,
            "not projected" => NotProjectedType.Instance,
            "source" => Present,
            "external" => external,
            "constructed source" => new ConstructedType(Present, [Other]) { Assembly = MistAssembly.Ambient },
            "constructed external" => new ConstructedType(external, [Other]) { Assembly = Present.Assembly },
            "constructed error" => new ConstructedType(ErrorType.Instance, []),
            _ => Shape(form),
        };
    }

    private static ClassType Type(string name, string space)
    {
        return new ClassType(name, space, new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
        };
    }

    private sealed class TracedFacts : IOptionalTypeFacts
    {
        public List<string> Calls { get; } = [];

        public IUnionType? Union(IMistType type)
        {
            Calls.Add("union");
            return OptionalTypeFacts.Instance.Union(type);
        }

        public IMistType Definition(IMistType type)
        {
            Calls.Add("definition");
            return OptionalTypeFacts.Instance.Definition(type);
        }

        public bool IsNonSourceDeclared(IMistType definition)
        {
            Calls.Add("external");
            return OptionalTypeFacts.Instance.IsNonSourceDeclared(definition);
        }

        public OptionalReceiverForm Form(IMistType type)
        {
            Calls.Add("form");
            return OptionalTypeFacts.Instance.Form(type);
        }

        public IMistType MissingPresent()
        {
            return OptionalTypeFacts.Instance.MissingPresent();
        }
    }

    private sealed class ContractUnion : IUnionType
    {
        public string Name => "contract";
        public string FullyQualifiedName => Name;
        public IMistType? DeclaringType => null;
        public IReadOnlyList<IMistType> NestedTypes => [];
        public IAssembly Assembly => MistAssembly.Synthetic;
        public IReadOnlyList<IMistType> Constituents => [Present, Void];
    }
}