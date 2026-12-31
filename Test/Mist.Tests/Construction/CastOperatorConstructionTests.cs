using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

/// <summary>
/// The shape a cast operator declaration must have (cast-operators spec Requirements 6.3 and 6.4, design
/// Property 4: exactly one parameter, one refusal whatever the wrong count) and the 'static' its
/// descriptor requires. Each declaration still becomes a cast operator (Requirement 5.1) unless it has
/// no parameter to convert from.
/// </summary>
[Trait("Tier", "2")]
public sealed class CastOperatorConstructionTests
{
    private readonly BindingFragments f = new();

    [Fact]
    public void ACastOperatorWithoutStaticIsRefusedAndStillRecorded()
    {
        var holder = Build("implicit operator Int32(Int32 value) { }");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0333", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(16, diagnostic.Position().Start.Column);
        var recorded = Assert.Single(holder.CastOperatorsList);
        Assert.False(recorded.Modifiers.IsStatic);
        Assert.Equal("value", recorded.SourceParameter.Name);
    }

    [Fact]
    public void ACastOperatorWithNoParameterIsRefusedAndNotRecorded()
    {
        var holder = Build("static implicit operator Int32() { }");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0331", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(16, diagnostic.Position().Start.Column);
        Assert.Empty(holder.CastOperatorsList);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void ACastOperatorWithExtraParametersIsRefusedOnceAndConvertsFromTheFirst(int count)
    {
        var parameters = string.Join(", ", Enumerable.Range(0, count).Select(i => $"Int32 p{i}"));

        var holder = Build($"static implicit operator Int32({parameters}) {{ }}");

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0332", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(16, diagnostic.Position().Start.Column);
        Assert.Equal("p0", Assert.Single(holder.CastOperatorsList).SourceParameter.Name);
    }

    [Fact]
    public void ANonStaticCastOperatorWithNoParameterIsRefusedForBoth()
    {
        var holder = Build("implicit operator Int32() { }");

        var refusals = f.Diagnostics.ToImmutableArray();
        Assert.Equal(["MIST0331", "MIST0333"], refusals.Select(diagnostic => diagnostic.Number.Value).Order());
        Assert.All(refusals, diagnostic => Assert.Equal(16, diagnostic.Position().Start.Column));
        Assert.Empty(holder.CastOperatorsList);
    }

    [Fact]
    public void AStaticCastOperatorWithOneParameterIsAdmitted()
    {
        var holder = Build("static implicit operator Int32(Int32 value) { }");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var recorded = Assert.Single(holder.CastOperatorsList);
        Assert.True(recorded.Modifiers.IsStatic);
        Assert.True(recorded.IsImplicit);
        Assert.Equal("value", recorded.SourceParameter.Name);
        Assert.Equal("Int32", recorded.TargetType.Name);
    }

    [Theory]
    [InlineData("Gauge", "g", "Position", "public static implicit operator Position(Gauge g) { return (Position)new Point(2); }")]
    [InlineData("Reading", "r", "Point", "public static implicit operator Point(Reading r) { return new Point(1); }")]
    [InlineData("Wrapper", "held", "Wrapper", "public static implicit operator Wrapper(Held<int> held) { return new Wrapper(); }")]
    public void ADeclaredImplicitCastKeepsItsSignatureAndBoundReturn(string ownerName, string parameterName, string targetName, string text)
    {
        var owner = f.BuildClass(ownerName, $"public class {ownerName} {{ public {ownerName}() {{ }} }}");
        var point = f.BuildStruct("Point", "public struct Point { private int hidden; public int X; public Point(int x) { this.X = x; this.hidden = x; } }");
        var position = HandBuiltModel.Struct("Position");
        position.CloneSource = point;
        position.CloneSourceType = point;
        NewtypeConversions.Synthesize(position, f.Built.Interner);
        var held = f.BuildClass("Held<>", "public readonly class Held<T> { public T Item { get; } public Held(T item) { this.Item = item; } }");
        f.Register(position);
        var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseCastOperatorDeclaration);
        var resolver = f.Builder.Resolver;
        var delegates = new DelegateResolver(f.Builder, new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics), resolver);

        new CastOperatorBuilder(f.Builder, resolver, delegates).Resolve(syntax, owner);
        var recorded = Assert.Single(owner.CastOperatorsList);
        BodyBinder.BindDelegate(recorded, f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.True(recorded.IsImplicit);
        Assert.True(recorded.Modifiers.IsStatic);
        Assert.Equal(parameterName, recorded.SourceParameter.Name);
        Assert.Same(targetName switch { "Position" => position, "Point" => point, _ => (ConcreteType)owner }, recorded.TargetType);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(recorded.Body!.Statements));
        Assert.Same(recorded.TargetType, returned.TargetType);
        var value = returned.Value;
        if(ownerName == "Gauge")
        {
            var cast = Assert.IsType<CastExpression>(value);
            Assert.Same(position, cast.TargetType);
            Assert.Same(position, cast.Type);
            Assert.Same(point, cast.ParameterType);
            Assert.Same(Assert.Single(position.CastOperatorsList, op => op.CopiesClone && !op.IsImplicit), cast.Operator);
            value = cast.Operand;
        }

        var created = Assert.IsType<NewExpression>(value);
        if(ownerName == "Wrapper")
        {
            var source = Assert.IsType<ConstructedType>(recorded.SourceParameter.Type);
            Assert.Same(held, source.Definition);
            Assert.Same(f.Built.Type("Int32"), Assert.Single(source.TypeArguments));
            Assert.Same(owner, created.Type);
            Assert.Same(Assert.Single(owner.ConstructorsList), created.Constructor);
            Assert.Empty(created.Arguments);
        }
        else
        {
            Assert.Same(owner, recorded.SourceParameter.Type);
            Assert.Same(point, created.Type);
            Assert.Same(Assert.Single(point.ConstructorsList), created.Constructor);
            var literal = Assert.IsType<LiteralExpression>(Assert.Single(created.Arguments));
            Assert.Same(f.Built.Type("Int32"), literal.Type);
            Assert.Equal(ownerName == "Gauge" ? 2 : 1, Assert.IsType<int>(literal.Value));
        }
    }

    private ClassType Build(string cast)
    {
        var declaration = ParsedSyntax.Parse($"class Holder {{ {cast} }}", MistParser.WithPositions.ParseTypeDeclaration);
        var holder = new ClassType("Holder", "Probe", f.Types, null, declaration);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(holder);
        return holder;
    }
}