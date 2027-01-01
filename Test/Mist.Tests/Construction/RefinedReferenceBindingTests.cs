using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class RefinedReferenceBindingTests
{
    [Theory]
    [InlineData("public ref Positive Make() { return ref held; }", true, "Positive")]
    [InlineData("public void Fill(ref Positive value) { value = 1; }", false, "Positive")]
    [InlineData("public ref T Make() { return ref held; }", true, "T")]
    [InlineData("public void Fill(ref T value) { }", false, "T")]
    [InlineData("public ref NonNegative Make() { return ref held; }", true, "NonNegative")]
    [InlineData("public ref Strong Make() { return ref held; }", true, "Strong")]
    [InlineData("public ref int Make() { return ref held; }", true, "int")]
    [InlineData("public void Fill(ref Strong value) { value = 2; }", false, "Strong")]
    [InlineData("public void Fill(ref NonNegative value) { value = 0; }", false, "NonNegative")]
    [InlineData("public void Fill(ref int value) { value = -1; }", false, "int")]
    public void AWrittenReferenceSignatureKeepsItsStorageType(string text, bool returns, string written)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var generic = written == "T";
        MistType? expected = written switch
        {
            "T" => null,
            "int" => integer,
            _ => BuildAlias(f, written),
        };
        var storage = (returns, written) switch
        {
            (false, _) => "",
            (true, "T") => "protected T held; public Base(T value) { held = value; }",
            (true, "Strong") => "private Strong held = 2;",
            (true, "NonNegative") => "private NonNegative held = 0;",
            (true, _) => $"private {written} held = 1;",
        };
        var host = f.BuildClass(generic ? "Base<>" : returns ? "Factory" : "Writer",
            $"public class {(generic ? "Base<T>" : returns ? "Factory" : "Writer")} {{ {storage} {text} }}");
        expected ??= Assert.Single(host.TypeParametersList);
        MemberBinder.BindAll([host], f.Builder);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var method = Assert.Single(host.MethodsList);
        if(returns)
        {
            Assert.True(method.Modifiers.IsRef);
            Assert.Same(expected, method.ReturnType);
            var held = Assert.Single(host.FieldsList);
            Assert.Same(expected, held.Type);
            var returned = Assert.IsType<ReturnStatement>(Assert.Single(method.Body!.Statements));
            Assert.True(returned.IsRef);
            Assert.Same(expected, returned.TargetType);
            var slot = Assert.IsType<FieldReferenceExpression>(returned.Value);
            Assert.Same(held, slot.Field);
            Assert.Same(expected, slot.Type);
            if(generic)
            {
                var constructor = Assert.Single(host.ConstructorsList);
                var assignment = Assert.IsType<AssignmentExpression>(
                    Assert.IsType<ExpressionStatement>(Assert.Single(constructor.Body!.Statements)).Expression);
                Assert.Same(held, Assert.IsType<FieldReferenceExpression>(assignment.Target).Field);
                Assert.Same(Assert.Single(constructor.ParametersList), Assert.IsType<LocalReferenceExpression>(assignment.Value).Local.Parameter);
            }
            else
            {
                var initializer = Assert.IsType<LiteralExpression>(held.Initializer);
                Assert.Same(integer, initializer.Type);
                Assert.Equal(written == "Strong" ? 2 : written == "NonNegative" ? 0 : 1, Assert.IsType<int>(initializer.Value));
            }
        }
        else
        {
            var input = Assert.Single(method.ParametersList);
            Assert.True(input.Modifier.IsRef);
            Assert.Equal(ByRefDirection.Ref, input.Modifier.Direction);
            Assert.False(input.Modifier.IsReadonly);
            Assert.Same(expected, input.Type);
            if(written != "T")
            {
                Assert.False(method.Modifiers.IsReadonly);
                var statement = Assert.IsType<ExpressionStatement>(Assert.Single(method.Body!.Statements));
                var assignment = Assert.IsType<AssignmentExpression>(statement.Expression);
                var destination = Assert.IsType<LocalReferenceExpression>(assignment.Target);
                Assert.True(destination.Local.IsRef);
                Assert.Same(input, destination.Local.Parameter);
                Assert.Same(expected, destination.Type);
                var value = assignment.Value;
                if(written == "int")
                {
                    var negated = Assert.IsType<UnaryExpression>(value);
                    Assert.Equal(UnaryOperatorKind.Negate, negated.OperatorKind);
                    Assert.Same(integer, negated.Type);
                    value = negated.Operand;
                }

                var literal = Assert.IsType<LiteralExpression>(value);
                Assert.Same(integer, literal.Type);
                Assert.Equal(written == "Strong" ? 2 : written == "NonNegative" ? 0 : 1, Assert.IsType<int>(literal.Value));
            }
        }
    }

    [Theory]
    [InlineData(true, "Positive", 1)]
    [InlineData(true, "Strong", 2)]
    [InlineData(true, "NonNegative", 0)]
    [InlineData(true, "int", 1)]
    [InlineData(false, "Positive", 1)]
    [InlineData(false, "Strong", 2)]
    [InlineData(false, "NonNegative", 0)]
    [InlineData(false, "int", -1)]
    public void TheWrittenReferenceContractUsesTheDeclaredRefinement(
        bool returns, string written, int value)
    {
        var f = new BindingFragments();
        var positive = BuildAlias(f, "Positive");
        var actual = written switch
        {
            "Positive" => (IMistType)positive,
            "int" => f.Built.Type("Int32"),
            _ => BuildAlias(f, written),
        };
        var contractName = returns ? "IFactory" : "IWriter";
        var implementation = returns ? "Factory" : "Writer";
        var signature = returns ? "ref Positive Make();" : "void Fill(ref Positive value);";
        var node = ParsedSyntax.Parse($"public abstract {contractName} {{ {signature} }}", MistParser.WithPositions.ParseTypeDeclaration);
        var contract = new AbstractType(contractName, "Probe", f.Types, null, node);
        f.Register(contract);
        new AbstractTypeBuilder(f.Builder, f.Builder.Resolver).Build(contract);
        var member = returns
            ? FormattableString.Invariant($"private {written} held = {value}; public ref {written} Make() {{ return ref held; }}")
            : FormattableString.Invariant($"public void Fill(ref {written} value) {{ value = {value}; }}");
        var child = f.BuildClass(implementation, $"public class {implementation} : {contractName} {{ {member} }}");

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(contract, Assert.Single(child.BaseAbstractTypes));
        assertSignature(Assert.Single(contract.MethodsList), positive);
        assertSignature(Assert.Single(child.MethodsList), actual);

        void assertSignature(Method method, IMistType storage)
        {
            if(returns)
            {
                Assert.True(method.Modifiers.IsRef);
                Assert.Same(storage, method.ReturnType);
            }
            else
            {
                var input = Assert.Single(method.ParametersList);
                Assert.True(input.Modifier.IsRef);
                Assert.Equal(ByRefDirection.Ref, input.Modifier.Direction);
                Assert.Same(storage, input.Type);
            }
        }
    }

    [Theory]
    [InlineData("IFactory", "Factory", "Positive", "public Factory() : base(1) { }", 1)]
    [InlineData("IWriter", "Writer", "Positive", "", null)]
    [InlineData("IFactory", "Factory", "Strong", "public Factory() : base(2) { }", 2)]
    [InlineData("IWriter", "Writer", "NonNegative", "", null)]
    public void WrittenGenericInheritanceRetainsEachRefinedStorageArgument(
        string promised, string implemented, string argument, string body, int? baseArgument)
    {
        var f = new BindingFragments();
        var factory = promised == "IFactory";
        var parent = f.BuildClass("Base<>", factory
            ? "public class Base<T> { protected T held; public Base(T value) { held = value; } public ref T Make() { return ref held; } }"
            : "public class Base<T> { public void Fill(ref T value) { } }");
        var contractNode = ParsedSyntax.Parse(factory
            ? "public abstract IFactory<T> { ref T Make(); }"
            : "public abstract IWriter<T> { void Fill(ref T value); }", MistParser.WithPositions.ParseTypeDeclaration);
        var contract = new AbstractType($"{promised}<>", "Probe", f.Types, null, contractNode);
        f.Register(contract);
        var contractDeclaration = Assert.IsType<BodyTypeTypeDeclarationNode>(contractNode);
        TypeParameterPopulator.Populate(contract, contract.Scope, contract, contractDeclaration.TypeBody.TypeParams, f.Diagnostics, f.Builder.Domains);
        new AbstractTypeBuilder(f.Builder, f.Builder.Resolver).Build(contract);
        var positive = BuildAlias(f, "Positive");
        var actual = argument == "Positive" ? positive : BuildAlias(f, argument);
        var child = f.BuildClass(implemented, $"public class {implemented} : Base<{argument}>, {promised}<Positive> {{ {body} }}");
        if(baseArgument is { } expected)
        {
            var constructor = Assert.Single(child.ConstructorsList);
            BodyBinder.BindDelegate(constructor, f.Builder);
            Assert.Equal(ConstructorChainKind.Base, constructor.ChainKind);
            Assert.Same(Assert.Single(parent.ConstructorsList), constructor.ChainedConstructor);
            Assert.Same(actual, Assert.Single(constructor.ChainParameterTypes!));
            var literal = Assert.IsType<LiteralExpression>(Assert.Single(constructor.ChainArgumentsList));
            Assert.Same(f.Built.Type("Int32"), literal.Type);
            Assert.Equal(expected, Assert.IsType<int>(literal.Value));
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var ancestor = Assert.IsType<ConstructedType>(child.BaseType);
        var implementedContract = Assert.IsType<ConstructedType>(Assert.Single(child.BaseAbstractTypes));
        Assert.Same(parent, ancestor.Definition);
        Assert.Same(actual, Assert.Single(ancestor.TypeArguments));
        Assert.Same(contract, implementedContract.Definition);
        Assert.Same(positive, Assert.Single(implementedContract.TypeArguments));
        AssertGenericReferenceSignature(parent, factory);
        AssertGenericReferenceSignature(contract, factory);
    }

    private static void AssertGenericReferenceSignature(MemberType owner, bool returns)
    {
        var method = Assert.Single(owner.MethodsList);
        var parameterType = Assert.Single(owner.TypeParametersList);
        if(returns)
        {
            Assert.Equal("Make", method.Name);
            Assert.True(method.Modifiers.IsRef);
            Assert.Same(parameterType, method.ReturnType);
            Assert.Empty(method.ParametersList);
        }
        else
        {
            Assert.Equal("Fill", method.Name);
            var input = Assert.Single(method.ParametersList);
            Assert.True(input.Modifier.IsRef);
            Assert.Equal(ByRefDirection.Ref, input.Modifier.Direction);
            Assert.False(input.Modifier.IsReadonly);
            Assert.Same(parameterType, input.Type);
        }
    }

    private static RefinedType BuildAlias(BindingFragments f, string name)
    {
        var (comparison, token, number) = name switch
        {
            "Positive" => (ComparisonKind.GreaterThan, ">", 0),
            "Strong" => (ComparisonKind.GreaterThanOrEqual, ">=", 2),
            "NonNegative" => (ComparisonKind.GreaterThanOrEqual, ">=", 0),
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        var alias = f.BuildAlias(name, $"type {name} = int {token} {number};");
        var refined = Assert.IsType<RefinedType>(alias.AliasedType);
        var integer = f.Built.Type("Int32");
        Assert.Same(integer, refined.BaseType);
        var predicate = Assert.IsType<ComparisonPattern>(PatternBinder.BindRefinement(refined, f.Binding, f.Builder));
        Assert.Equal(comparison, predicate.Kind);
        var bound = Assert.IsType<LiteralExpression>(predicate.Bound);
        Assert.Same(integer, bound.Type);
        Assert.Equal(number, Assert.IsType<int>(bound.Value));
        return refined;
    }
}