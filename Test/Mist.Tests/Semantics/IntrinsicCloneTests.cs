// A newtype over a readonly intrinsic Standard type is an intrinsic contract of its own around one backing
// value (newtypes spec Requirements 3.2, 3.8 and 5.2). The model is built over the real Standard sources,
// since a shell has no declaration to clone.

using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Semantics;

public sealed class IntrinsicCloneTests
{
    private const string Newtypes = """
        public type Age = new int;
        public type Label = new string;
        public type Meters = new double;
        public type Feet = new double;

        public class Sink
        {
            public static int Take(int value) { return 1; }
            public static int Take(string value) { return 2; }

            public static int TakeAge(Age age) { return 1; }
            public static int TakeAge(string s) { return 2; }
        }
        """;

    private const string Locals = """
        var age = (Age)30;
        var label = (Label)"hello";
        var feet = (Feet)2.0;
        """;

    [Fact]
    [Trait("Tier", "4")]
    public void ANewtypeOverAnIntrinsic_IsAnIntrinsicCloneHoldingTheBackingValue()
    {
        var model = Build("", out var diagnostics);
        Assert.Empty(Errors(diagnostics));

        var age = Assert.IsType<StructType>(model.TypesByFQN["Probe.Age"]);
        Assert.Equal("Standard.Int32", age.CloneSource?.FullyQualifiedName);
        Assert.True(age.IsIntrinsic);
        Assert.Equal("Standard.Int32", age.FieldsList.Single(field => field.Name == "Value").Type.FullyQualifiedName);
        var entered = Assert.Single(age.CastOperatorsList, conversion => conversion.CopiesClone && !conversion.IsImplicit);
        var left = Assert.Single(age.CastOperatorsList, conversion => conversion.CopiesClone && conversion.IsImplicit);
        Assert.Same(age, entered.TargetType);
        Assert.Same(age.CloneSource, entered.SourceParameter.Type);
        Assert.Same(age.CloneSource, left.TargetType);
        Assert.Same(age, left.SourceParameter.Type);
        var label = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Label"]);
        var text = model.TypesByFQN["Standard.String"];
        var unwrapped = Assert.Single(label.CastOperatorsList, conversion => conversion.CopiesClone && conversion.IsImplicit);
        Assert.Same(text, unwrapped.TargetType);
        Assert.Same(label, unwrapped.SourceParameter.Type);
        var length = Assert.Single(label.PropertiesList, property => property.Name == "Length");
        Assert.Equal("Standard.Int32", length.Type.FullyQualifiedName);
        var isEven = Assert.Single(age.MethodsList, method => method.Name == "IsEven" && method.ParametersList.Count == 0);
        Assert.Equal("Standard.Boolean", isEven.ReturnType.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "4")]
    [InlineData("var older = age + age;", "Probe.Age")]
    [InlineData("var shout = label.ToUpper();", "Probe.Label")]
    public void AMemberOfTheIntrinsic_IsRenamedOnTheClone(string statement, string expected)
    {
        var model = Build(statement, out var diagnostics);
        Assert.Empty(Errors(diagnostics));

        var run = Assert.IsType<ClassType>(model.TypesByFQN["Probe.Probe"]).MethodsList.Single(method => method.Name == "Run");
        var declared = run.Body!.Statements.OfType<LocalDeclarationStatement>().Last();

        Assert.Equal(expected, declared.Local.Type.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("var length = label.Length;", "Standard.Int32")]
    [InlineData("var even = age.IsEven();", "Standard.Boolean")]
    [InlineData("var sum = age + 1;", "Standard.Int32")]
    [InlineData("var raw = age.Value;", "Standard.Int32")]
    [InlineData("var entered = (Age)7;", "Probe.Age")]
    [InlineData("var left = (int)age;", "Standard.Int32")]
    public void DeclaredMembersAndConversionsOnAnIntrinsicCloneBind(string statement, string expected)
    {
        var f = new Fixture();

        var result = f.Types.Declare(statement);

        Assert.Empty(Errors(f.Types.Binding.Diagnostics.ToImmutableArray()));
        Assert.Equal(expected, result.Local.Type.FullyQualifiedName);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("var chosen = Sink.Take(age);", "Standard.Int32")]
    [InlineData("var chosen = Sink.TakeAge(age);", "Probe.Age")]
    public void ANewtypeArgument_ReachesItsSourceAndPrefersItself(string statement, string expected)
    {
        var f = new Fixture();
        var sink = HandBuiltModel.Class("Sink");
        f.Types.Binding.Register(sink);
        var integer = f.Types.Binding.Built.Type("Int32");
        var text = f.Types.Binding.Built.Type("String");
        _ = TypeAliasResolutionTests.AddOverload(sink, "Take", integer, f.Integer);
        _ = TypeAliasResolutionTests.AddOverload(sink, "Take", integer, text);
        _ = TypeAliasResolutionTests.AddOverload(sink, "TakeAge", integer, f.Age);
        _ = TypeAliasResolutionTests.AddOverload(sink, "TakeAge", integer, text);

        var invocation = Assert.IsType<InvocationExpression>(f.Types.Declare(statement).Initializer);

        Assert.Empty(Errors(f.Types.Binding.Diagnostics.ToImmutableArray()));
        Assert.Equal(expected, Assert.Single(invocation.Method!.ParametersList).Type.FullyQualifiedName);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACastBetweenSiblingClones_SelectsTheDestinationCopy()
    {
        var f = new TypeResolutionFragments();
        var source = new StructType("Double", "Standard", null, null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsReadonly = true },
        };
        var meters = RegisterNumericClone(f, "Meters", source);
        var feet = RegisterNumericClone(f, "Feet", source);
        var copyIntoMeters = CloneFragments.CopyConversion(meters, source, meters, isImplicit: false);
        _ = CloneFragments.CopyConversion(meters, meters, source, isImplicit: true);
        _ = CloneFragments.CopyConversion(feet, source, feet, isImplicit: false);
        _ = CloneFragments.CopyConversion(feet, feet, source, isImplicit: true);
        _ = f.Binding.Local("feet", feet);

        var crossed = f.Declare("Meters crossed = (Meters)feet;");

        Assert.Empty(Errors(f.Binding.Diagnostics.ToImmutableArray()));
        var cast = Assert.IsType<CastExpression>(crossed.Initializer);
        Assert.Same(copyIntoMeters, cast.Operator);
        Assert.Same(source, cast.ParameterType);
        Assert.Same(meters, cast.Type);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABareCloneArray_RecordsItsElementTypeAndLength()
    {
        var f = new TypeResolutionFragments();
        var array = f.RegisterArray();
        var source = new StructType("Double", "Standard", null, null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsReadonly = true },
        };
        var meters = RegisterNumericClone(f, "Meters", source);

        var distances = f.Declare("var distances = new Meters[3];");

        Assert.Empty(Errors(f.Binding.Diagnostics.ToImmutableArray()));
        var allocation = Assert.IsType<ArrayCreationExpression>(distances.Initializer);
        Assert.Same(meters, allocation.ElementType);
        Assert.False(allocation.ElementTypeIsFailed);
        var type = Assert.IsType<ConstructedType>(allocation.Type);
        Assert.Same(array, type.Definition);
        Assert.Same(meters, type.TypeArguments[0]);
        Assert.Equal(3L, Assert.IsType<long>(Assert.IsType<LiftedType>(type.TypeArguments[1]).Value));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AnIntrinsicClone_IsWithinItsSourceAndNeverAnotherNewtypeOverIt()
    {
        var integer = new StructType("Int32", "Standard", null, null, null);
        var number = new StructType("Double", "Standard", null, null, null);
        var age = HandBuiltModel.Struct("Age");
        var meters = HandBuiltModel.Struct("Meters");
        var feet = HandBuiltModel.Struct("Feet");
        age.CloneSource = integer;
        age.CloneSourceType = integer;
        age.CastOperatorsList.Add(new CastOperator(integer, new Parameter("value", age), isImplicit: true,
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = age, CopiesClone = true });
        meters.CloneSource = number;
        meters.CloneSourceType = number;
        meters.CastOperatorsList.Add(new CastOperator(number, new Parameter("value", meters), isImplicit: true,
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = meters, CopiesClone = true });
        feet.CloneSource = number;
        feet.CloneSourceType = number;

        Assert.True(ConversionRelation.IsWithin(age, integer));
        Assert.False(ConversionRelation.IsWithin(integer, age));
        Assert.False(ConversionRelation.IsWithin(meters, feet));
    }

    private static StructType RegisterNumericClone(TypeResolutionFragments f, string name, StructType source)
    {
        var clone = HandBuiltModel.Struct(name);
        clone.CloneSource = source;
        clone.CloneSourceType = source;
        clone.Modifiers = source.Modifiers;
        clone.FieldsList.Add(new Field("Value", source, default, DeclarationFragments.Public) { DeclaringType = clone });
        f.Binding.Register(clone);
        return clone;
    }

    private sealed class Fixture
    {
        public TypeResolutionFragments Types { get; } = new();
        public StructType Integer { get; }
        public StructType Age { get; }

        public Fixture()
        {
            var f = Types.Binding;
            var modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsReadonly = true };
            Integer = new StructType("Int32", "Standard", f.Types, null, null) { Modifiers = modifiers };
            f.Built.Model.ReplaceType(f.Built.Type("Int32"), Integer);
            Age = HandBuiltModel.Struct("Age");
            Age.CloneSource = Integer;
            Age.CloneSourceType = Integer;
            Age.Modifiers = modifiers;
            Age.FieldsList.Add(new Field("Value", Integer, default, DeclarationFragments.Public) { DeclaringType = Age });
            _ = BindingFragments.Member(Age, "IsEven", f.Built.Type("Boolean"));
            _ = CloneFragments.CopyConversion(Age, Age, Integer, isImplicit: true);
            _ = CloneFragments.CopyConversion(Age, Integer, Age, isImplicit: false);

            var text = f.Built.Type("String");
            var label = HandBuiltModel.Class("Label");
            label.CloneSource = text;
            label.CloneSourceType = text;
            label.Modifiers = modifiers;
            ClosingFragments.AddProperty(label, "Length", Integer, automatic: true, isStatic: false);
            f.Register(Age);
            f.Register(label);

            Integer.OperatorsList.Add(new Operator(OperatorKind.Plus, Integer,
                [new Parameter("a", Integer), new Parameter("b", Integer)],
                modifiers with { IsStatic = true })
            { DeclaringType = Integer });
            Age.OperatorsList.Add(new Operator(OperatorKind.Plus, Age,
                [new Parameter("a", Age), new Parameter("b", Age)],
                modifiers with { IsStatic = true })
            { DeclaringType = Age });
            _ = f.Local("age", Age);
            _ = f.Local("label", label);
        }
    }

    private static ProgramModelClass Build(string statement, out ImmutableArray<Diagnostic> diagnostics)
    {
        return StandardModelProbe.Build($"{Locals}\n{statement}", out diagnostics, Newtypes);
    }

    private static IEnumerable<Diagnostic> Errors(IEnumerable<Diagnostic> diagnostics)
    {
        return diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }
}