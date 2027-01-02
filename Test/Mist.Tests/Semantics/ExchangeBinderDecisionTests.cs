using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExchangeBinderDecisionTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("=:")]
    [InlineData(":=:")]
    [InlineData(":=")]
    public void AnExchangeForgetsTheNarrowingOfEveryLocalItWrites(string op)
    {
        var holder = HandBuiltModel.Class("Holder");
        f.Register(holder);
        var optional = f.Built.Interner.GetOrCreateUnionType([holder, f.Built.Type("Void")]);
        var left = Narrowed("left", optional, holder);
        var right = Narrowed("right", optional, holder);

        if(op == "=:")
        {
            _ = Replace("left =: right;");
        }
        else
        {
            _ = ExchangeBinder.BindStatement(Exchange("left", op, "right"), f.Binding, f.Builder);
        }

        Assert.Null(BodyScope.NarrowedIn(f.Scope, left));
        Assert.Same(op == "=:" ? holder : null, BodyScope.NarrowedIn(f.Scope, right));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("=:")]
    [InlineData(":=")]
    public void TheValueAnExchangeStoresTakesTheSlotsImplicitConversion(string op)
    {
        var (source, destination, conversion) = Convertible();

        Expression stored;
        if(op == "=:")
        {
            var replace = Assert.IsType<ReplaceExpression>(
                Replace("stored =: source;"));
            Assert.Same(destination, replace.Type);
            stored = replace.Value;
        }
        else
        {
            var assignment = Assert.IsType<AssignmentExpression>(
                Assert.IsType<ExpressionStatement>(ExchangeBinder.BindStatement(Exchange("stored", op, "source"), f.Binding, f.Builder)).Expression);
            Assert.Same(destination, assignment.Type);
            stored = assignment.Value;
        }

        var converted = Assert.IsType<ImplicitConversionExpression>(stored);
        Assert.Same(conversion, converted.Operator);
        var read = op == "=:" ? converted.Operand : Assert.IsType<ReplaceExpression>(converted.Operand).Slot;
        Assert.Same(source, Assert.IsType<LocalReferenceExpression>(read).Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATakeDeclarationKeepsTheTakenTypeUnconvertedForItsDeclaredOrInferredLocal(bool typed)
    {
        var (source, destination, _) = Convertible();
        var take = Declaration(typed ? "Destination" : null, "made", "source");

        var statement = ExchangeBinder.BindDeclaration(take, f.Binding, f.Builder);

        var taken = Assert.IsType<ReplaceExpression>(statement.Initializer);
        Assert.True(taken.IsTake);
        Assert.Same(source, taken.Type);
        Assert.Same(typed ? destination : source, statement.Local.Type);
        Assert.False(statement.Local.IsFailed);
        Assert.Same(take, statement.Local.DeclarationNode);
        Assert.Same(taken, statement.Local.FailureSource);
        Assert.Same(statement.Local, f.Scope.Locals["made"]);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnUnrecognizedLoopInitializerCannotDeclareATake()
    {
        var node = new ForInitializerExpressionForInitializerNode();

        var error = Assert.Throws<InvalidOperationException>(() => ExchangeBinder.BindDeclaration(node, f.Binding, f.Builder));

        Assert.Equal("ICE: no take declaration binds a ForInitializerExpressionForInitializerNode.", error.Message);
    }

    [Fact]
    public void ATakeDeclarationWithAFailedTypeDeclaresAFailedLocal()
    {
        _ = f.Local("source", f.Built.Type("Int32"));

        var statement = ExchangeBinder.BindDeclaration(Declaration("Missing", "made", "source"), f.Binding, f.Builder);

        Assert.True(statement.Local.IsFailed);
        Assert.Same(statement.Initializer, statement.Local.FailureSource);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATakeDeclarationDeclaresAFailedLocalExactlyWhenItsSourceFailed(bool failed)
    {
        _ = f.Local("source", f.Built.Type("Int32"), failed);

        var statement = ExchangeBinder.BindDeclaration(Declaration(null, "made", "source"), f.Binding, f.Builder);

        Assert.Equal(failed, statement.Local.IsFailed);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("readonly", null, "made")]
    [InlineData(null, "owned", "made")]
    [InlineData(null, "ref", "made")]
    [InlineData(null, null, "_")]
    public void ATakeDeclarationCarriesItsWrittenModifiersAndName(string? modifier, string? specifier, string name)
    {
        _ = f.Local("source", f.Built.Type("Int32"));
        var prefix = string.Join(' ', new[] { modifier, specifier, "var" }.OfType<string>());
        var take = Assert.IsType<InferredTakeDeclarationTakeDeclarationStatementNode>(Declaration(prefix, name, "source"));
        var written = take.OwnershipSpecifier;
        var tier = specifier == "owned" ? OwnershipKind.Owned : OwnershipKind.Unrestricted;

        var local = ExchangeBinder.BindDeclaration(take, f.Binding, f.Builder).Local;

        Assert.Equal(modifier is not null, local.IsReadonly);
        Assert.Equal(written is null, local.InfersOwnership);
        Assert.Equal(tier, local.Ownership);
        Assert.Equal(tier, local.WrittenOwnership);
        Assert.Equal(name == "_", local.IsDiscard);
        Assert.Equal(specifier == "ref", local.IsRef);
    }

    [Theory]
    [InlineData("=:")]
    [InlineData(":=:")]
    [InlineData(":=")]
    public void AnOperandIsWrittenSoAWriteTheUnknownViewHidesIsRefused(string op)
    {
        var box = UnknownViewDecisionTests.Generic("Box<>", null, "T");
        box.FieldsList.Add(new Field("Value", box.TypeParametersList[0], OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box });
        f.Register(box);
        _ = f.Local("widened", f.Built.Interner.GetOrCreateConstructedType(box, [UnknownType.Instance]));
        _ = f.Local("held", UnknownType.Instance);

        Expression operand;
        if(op == "=:")
        {
            operand = Assert.IsType<ReplaceExpression>(
                Replace("widened.Value =: held;")).Slot;
        }
        else
        {
            var exchange = Exchange("held", op, "widened.Value");
            var bound = Assert.IsType<ExpressionStatement>(ExchangeBinder.BindStatement(exchange, f.Binding, f.Builder)).Expression;
            operand = op == ":=:"
                ? Assert.IsType<SwapExpression>(bound).Right
                : Assert.IsType<ReplaceExpression>(Assert.IsType<AssignmentExpression>(bound).Value).Slot;
        }

        Assert.True(Assert.IsType<MemberAccessExpression>(operand).IsFailed);
        var refusal = Assert.Single(f.Diagnostics.ToImmutableArray(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal("MIST0395", refusal.Number.Value);
        Assert.StartsWith("'Value' cannot be assigned on 'Box<unknown>'", refusal.Message, StringComparison.Ordinal);
    }

    private LocalVariable Narrowed(string name, IMistType declared, IMistType narrowed)
    {
        var local = Assert.IsType<LocalReferenceExpression>(f.Local(name, declared)).Local;
        f.Scope.Narrow(local, narrowed);
        return local;
    }

    private (ClassType Source, ClassType Destination, CastOperator Conversion) Convertible()
    {
        var source = HandBuiltModel.Class("Source");
        var destination = HandBuiltModel.Class("Destination");
        f.Register(source);
        f.Register(destination);
        var conversion = HandBuiltModel.Conversion(source, source, destination);
        _ = f.Local("source", source);
        _ = f.Local("stored", destination);
        return (source, destination, conversion);
    }

    private Expression Replace(string text)
    {
        var statement = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseExpressionStatement);
        var assignment = Assert.IsType<AssignmentFormExpressionNode>(statement.Expression).Assignment;
        return ExchangeBinder.BindReplace(statement, assignment.Target, assignment.Group0!.Value.Value, f.Binding, f.Builder);
    }

    private static ExchangeStatementNode Exchange(string left, string op, string right)
    {
        return ParsedSyntax.Parse($"{left} {op} {right};", MistParser.WithPositions.ParseExchangeStatement);
    }

    private static TakeDeclarationStatementNode Declaration(string? type, string name, string source)
    {
        return ParsedSyntax.Parse($"{type ?? "var"} {name} := {source};", MistParser.WithPositions.ParseTakeDeclarationStatement);
    }
}