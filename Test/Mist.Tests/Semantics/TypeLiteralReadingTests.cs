using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Storm.Runtime;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class TypeLiteralReadingTests
{
    private static readonly ClassType Text = HandBuiltModel.Class("String");
    private static readonly ClassType Unit = HandBuiltModel.Class("Void");
    private static readonly UnionType Optional = new([Text, Unit]);
    private static readonly ClassType Result = new("Result<,>", "Standard", null, null, null);

    private readonly TypeLiteralExpressionPrimaryNode node = new() { TypeRef = new TypeReferenceNode() };

    [Fact]
    public void OnlyTheSelectedAssemblySuppliesTheReading()
    {
        var target = typeof(TypeLiteralReadingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        var compiler = typeof(TypeNameValues).Assembly;
        foreach(var type in new[] { typeof(TypeLiteralReading), typeof(ITypeLiteralSteps) })
        {
            Assert.Equal(target, type.Assembly.GetName().Name);
            Assert.Equal(target == compiler.GetName().Name, compiler.GetType(type.FullName!) is not null);
        }
    }

    public static TheoryData<string, string?, string> Readings => new()
    {
        { "void", null, "attribute type" },
        { "void", "text", "attribute type" },
        { "void", "result text text", "attribute type" },
        { "void", "result void text", "singleton written" },
        { "void", "result text void", "singleton written" },
        { "void", "result optional text", "singleton written" },
        { "void", "result text optional", "singleton written" },
        { "void", "void", "singleton target" },
        { "void", "optional", "absence target" },
        { "text", "void", "attribute type" },
        { "text", "optional", "attribute type" },
    };

    [Theory]
    [MemberData(nameof(Readings))]
    public void TheTargetChoosesAmongTheReadingsOfVoidAlone(string written, string? target, string expected)
    {
        // A second unit type tells the written one from the target's.
        var referenced = written == "void" ? HandBuiltModel.Class("Void") : Text;
        var slot = target is null ? null : TypeOf(target);
        var steps = new Steps(referenced, slot);

        var bound = TypeLiteralReading.Bind(node, slot, steps, TypeReading.Instance);

        Assert.Equal($"resolve {expected}", string.Join(' ', steps.Events));
        Assert.Same(node, Assert.IsType<Bound>(bound).Node);
    }

    [Fact]
    public void ATypeThatFailedToResolveIsReadNoFurther()
    {
        var steps = new Steps(ErrorType.Instance, Unit);

        var bound = TypeLiteralReading.Bind(node, Unit, steps, TypeReading.Instance);

        Assert.Equal("resolve failure", string.Join(' ', steps.Events));
        Assert.Same(node, Assert.IsType<Bound>(bound).Node);
    }

    [Fact]
    public void AnOpenAttributeTypeIsAFailureInsteadOfATypeValue()
    {
        var steps = new Steps(Text, null) { RefusesAttribute = true };

        var bound = TypeLiteralReading.Literal(node, Text, steps);

        Assert.Equal("attribute failure", string.Join(' ', steps.Events));
        Assert.Same(node, Assert.IsType<Bound>(bound).Node);
    }

    public static TheoryData<string, bool> Named => new()
    {
        { "nothing", false },
        { "class", true },
        { "plain parameter", true },
        { "unbracketed pack", false },
        { "bracketed pack", false },
        { "dependent parameter", false },
        { "lifted value", false },
        { "lifted pack", false },
    };

    [Theory]
    [MemberData(nameof(Named))]
    public void AFinishedNameIsATypeValueUnlessItIsAValueAlready(string named, bool expected)
    {
        IMistType? referenced = named switch
        {
            "class" => Text,
            "plain parameter" => Parameter(TypePackKind.None, isDependent: false),
            "unbracketed pack" => Parameter(TypePackKind.Unbracketed, isDependent: false),
            "bracketed pack" => Parameter(TypePackKind.Bracketed, isDependent: false),
            "dependent parameter" => Parameter(TypePackKind.None, isDependent: true),
            "lifted value" => new LiftedType(Text, 1L),
            "lifted pack" => new LiftedType(Text, new TypePackValue([Text])),
            _ => null,
        };

        Assert.Equal(expected, TypeLiteralReading.IsTypeValue(referenced, TypeReading.Instance));
    }

    private static TypeParameter Parameter(TypePackKind kind, bool isDependent)
    {
        return new TypeParameter("T", 0, new Scope(null), null) { PackKind = kind, IsDependent = isDependent };
    }

    private static IMistType TypeOf(string name)
    {
        return name.Split(' ') switch
        {
            ["result", var success, var error] => new ConstructedType(Result, [TypeOf(success), TypeOf(error)]),
            ["void"] => Unit,
            ["optional"] => Optional,
            _ => Text,
        };
    }

    private sealed class Bound(SyntaxNode node, IMistType type) : IFailureValue
    {
        public SyntaxNode Node { get; } = node;

        public IMistType Type { get; } = type;
    }

    private sealed class Steps(IMistType referenced, IMistType? target) : ITypeLiteralSteps
    {
        public List<string> Events { get; } = [];

        public bool RefusesAttribute { get; init; }

        public IMistType Resolve(TypeReferenceNode written)
        {
            Events.Add("resolve");
            return referenced;
        }

        public bool IsFailed(IMistType resolved)
        {
            return resolved is ErrorType;
        }

        public bool IsVoid(IMistType subject)
        {
            return subject.Name == "Void";
        }

        public bool ContainsVoid(IMistType subject)
        {
            return subject == Optional;
        }

        public bool RefuseOpenAttribute(SyntaxNode node, IMistType subject)
        {
            Assert.Same(referenced, subject);
            Events.Add("attribute");
            return RefusesAttribute;
        }

        public IFailureValue Failure(SyntaxNode node)
        {
            Events.Add("failure");
            return new Bound(node, ErrorType.Instance);
        }

        public IFailureValue Singleton(SyntaxNode node, IMistType unit)
        {
            Events.Add($"singleton {Role(unit)}");
            return new Bound(node, unit);
        }

        public IFailureValue Absence(SyntaxNode node, IMistType optional)
        {
            Events.Add($"absence {Role(optional)}");
            return new Bound(node, optional);
        }

        public IFailureValue TypeValue(SyntaxNode node, IMistType subject)
        {
            Assert.Same(referenced, subject);
            Events.Add("type");
            return new Bound(node, subject);
        }

        private string Role(IMistType type)
        {
            return ReferenceEquals(type, referenced) ? "written" : ReferenceEquals(type, target) ? "target" : "other";
        }
    }
}