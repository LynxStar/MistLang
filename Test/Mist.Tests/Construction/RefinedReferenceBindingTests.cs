using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
        var host = new ClassType(generic ? "Base<>" : "Holder", "Probe", f.Types, null, null);
        var parameter = new TypeParameter("T", 0, host.Scope, host);
        var refined = HandBuiltModel.Refined(integer, written);
        if(generic)
        {
            host.TypeParametersList.Add(parameter);
        }
        else if(written != "int")
        {
            f.Types.DeclareTopLevelType(written, refined);
        }

        MistType expected = written switch
        {
            "T" => parameter,
            "int" => integer,
            _ => refined,
        };
        var methodDeclaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseMethodDeclaration);
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        var delegates = new DelegateResolver(f.Builder, parameters, resolver);
        var builder = new MethodBuilder(f.Builder, resolver, delegates, new ConstraintResolver(f.Builder, resolver));

        builder.Resolve(methodDeclaration, host);

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var method = Assert.Single(host.MethodsList);
        if(returns)
        {
            Assert.True(method.Modifiers.IsRef);
            Assert.Same(expected, method.ReturnType);
            var held = new Field("held", expected, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = host };
            host.FieldsList.Add(held);
            BodyBinder.BindDelegate(method, f.Builder);

            Assert.Empty(f.Diagnostics.ToImmutableArray());
            var returned = Assert.IsType<ReturnStatement>(Assert.Single(method.Body!.Statements));
            Assert.True(returned.IsRef);
            Assert.Same(expected, returned.TargetType);
            var slot = Assert.IsType<FieldReferenceExpression>(returned.Value);
            Assert.Same(held, slot.Field);
            Assert.Same(expected, slot.Type);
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
                BodyBinder.BindDelegate(method, f.Builder);

                Assert.Empty(f.Diagnostics.ToImmutableArray());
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
    [InlineData("IFactory<Positive>", "Base<Positive>", "Positive")]
    [InlineData("IWriter<Positive>", "Base<Positive>", "Positive")]
    [InlineData("IFactory<Positive>", "Base<Strong>", "Strong")]
    [InlineData("IWriter<Positive>", "Base<NonNegative>", "NonNegative")]
    public void WrittenGenericInheritanceRetainsEachRefinedStorageArgument(string promised, string implemented, string argument)
    {
        var f = new BindingFragments();
        var parent = HandBuiltModel.Class("Base<>");
        _ = DeclarationFragments.Parameter(parent, parent.Scope, "T");
        var contract = new AbstractType(promised.StartsWith("IFactory", StringComparison.Ordinal) ? "IFactory<>" : "IWriter<>",
            "Probe", f.Types, null, null);
        _ = DeclarationFragments.Parameter(contract, contract.Scope, "T");
        f.Register(parent);
        f.Register(contract);
        var integer = f.Built.Type("Int32");
        var positive = HandBuiltModel.Refined(integer, "Positive");
        var actual = argument == "Positive" ? positive : HandBuiltModel.Refined(integer, argument);
        f.Types.DeclareTopLevelType("Positive", positive);
        if(argument != "Positive")
        {
            f.Types.DeclareTopLevelType(argument, actual);
        }

        var ancestor = Assert.IsType<ConstructedType>(f.Builder.Resolver.Resolve(
            ParsedSyntax.Parse(implemented, MistParser.WithPositions.ParseTypeReference), f.Scope));
        var implementedContract = Assert.IsType<ConstructedType>(f.Builder.Resolver.Resolve(
            ParsedSyntax.Parse(promised, MistParser.WithPositions.ParseTypeReference), f.Scope));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(parent, ancestor.Definition);
        Assert.Same(actual, Assert.Single(ancestor.TypeArguments));
        Assert.Same(contract, implementedContract.Definition);
        Assert.Same(positive, Assert.Single(implementedContract.TypeArguments));
    }
}