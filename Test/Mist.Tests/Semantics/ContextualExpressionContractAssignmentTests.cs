using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ContextualExpressionContractAssignmentTests
{
    [Theory]
    [InlineData("local")]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("index")]
    public void NumericAssignmentProducesTheStorageTypeForEveryStorageShape(string shape)
    {
        var f = new BindingFragments();
        var storageType = f.Built.Type("Int64");
        var holder = HandBuiltModel.Class("Holder");
        holder.FieldsList.Add(new Field("Field", storageType, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = holder });
        holder.PropertiesList.Add(new Property("Property", storageType, DeclarationFragments.Public) { DeclaringType = holder });
        holder.IndexersList.Add(new Indexer(storageType, [new Parameter("position", f.Built.Type("Int32"))], DeclarationFragments.Public) { DeclaringType = holder });
        _ = f.Local("holder", holder);
        _ = f.Local("stored", storageType);
        var target = shape switch
        {
            "field" => "holder.Field",
            "property" => "holder.Property",
            "index" => "holder[1]",
            _ => "stored",
        };

        var assignment = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(ParsedSyntax.Expression($"{target} = 1"), f.Binding, f.Builder));

        Assert.Same(storageType, assignment.Type);
        Assert.Same(storageType, assignment.Target.Type);
        Assert.Same(f.Built.Type("Int32"), assignment.Value.Type);
        if(shape == "index")
        {
            Assert.Same(holder.IndexersList[0], Assert.IsType<IndexExpression>(assignment.Target).Indexer);
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Null(f.Binding.TargetType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADeclaredImplicitConversionIsRetainedInsideTheStorageTypedAssignment(bool returnsDerived)
    {
        var f = new BindingFragments();
        var source = HandBuiltModel.Class("Source");
        var destination = HandBuiltModel.Class("Destination");
        var produced = returnsDerived ? HandBuiltModel.Class("Derived", destination) : destination;
        var conversion = HandBuiltModel.Conversion(source, source, produced);
        _ = f.Local("source", source);
        _ = f.Local("stored", destination);

        var assignment = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("stored = source"),
            f.Binding, f.Builder));

        Assert.Same(destination, assignment.Type);
        var converted = Assert.IsType<ImplicitConversionExpression>(assignment.Value);
        Assert.Same(conversion, converted.Operator);
        Assert.Same(source, Assert.IsType<LocalReferenceExpression>(converted.Operand).Type);
        Assert.Same(produced, converted.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AnIncompatibleValueKeepsItsTypeAndSourceForTheAssignabilityOwner()
    {
        var f = new BindingFragments();
        _ = f.Local("stored", f.Built.Type("Int64"));
        var syntax = ParsedSyntax.Expression("stored = \"bad\"");
        var right = Assert.IsType<AssignmentFormExpressionNode>(syntax).Assignment.Group0!.Value.Value;
        var value = Assert.IsType<PostfixExpressionUnaryNode>(MistAstGenerator.ExtractUnary(right)).Primary.Target;

        var assignment = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(syntax, f.Binding, f.Builder));

        Assert.Same(f.Built.Type("Int64"), assignment.Type);
        Assert.Same(f.Built.Type("String"), assignment.Value.Type);
        Assert.Same(value, assignment.Value.Node);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void CoalescingAssignmentProducesItsPresentValueAndNarrowsLaterReads()
    {
        var f = new BindingFragments();
        var text = f.Built.Type("String");
        var optional = f.Built.Interner.GetOrCreateUnionType([text, f.Built.Type("Void")]);
        _ = f.Local("stored", optional);
        var statement = Assert.IsType<ExpressionStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("""stored ??= "present";"""), f.Binding, f.Builder));

        var assignment = Assert.IsType<AssignmentExpression>(statement.Expression);
        Assert.True(assignment.IsCoalescing);
        Assert.Same(optional, assignment.Target.Type);
        Assert.Same(text, assignment.Type);
        var read = Assert.IsType<LocalReferenceExpression>(f.BindPostfix("stored", f.Binding));
        Assert.True(read.IsNarrowed);
        Assert.Same(text, read.Type);

        var reset = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("stored = \"present\""), f.Binding, f.Builder));
        Assert.Same(optional, reset.Target.Type);
        Assert.Same(optional, reset.Type);
        Assert.False(Assert.IsType<LocalReferenceExpression>(reset.Target).IsNarrowed);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void APositivelyFailedAssignmentValueDoesNotAcquireAnOverloadComplaint()
    {
        var f = new BindingFragments();
        _ = f.Local("stored", f.Built.Type("Int64"));
        var take = f.Function("Take", f.Built.Type("Void"), f.Built.Type("Boolean"));
        f.Scope.DeclareLocalFunction(new LocalFunctionDeclarationNode(), take, f.Diagnostics);

        var call = f.BindPostfix("Take(stored = missing)", f.Binding);

        Assert.True(PriorFailure.Of(call));
        Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("local", "=")]
    [InlineData("local", "??=")]
    [InlineData("local", "=:")]
    [InlineData("local", "+=")]
    [InlineData("bare field", "=")]
    [InlineData("bare property", "=")]
    [InlineData("field", "=")]
    [InlineData("property", "=")]
    [InlineData("backing field", "=")]
    [InlineData("index", "=")]
    public void AReportedStorageTypeFailureSuppliesTheAssignmentContext(string shape, string operation)
    {
        var f = new BindingFragments();
        var error = ErrorType.Instance;
        var holder = HandBuiltModel.Class("Holder");
        var property = new Property("Property", error, DeclarationFragments.Public) { DeclaringType = holder, TypeIsFailed = true };
        holder.PropertiesList.Add(property);
        holder.FieldsList.Add(new Field("Field", error, OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = holder,
            TypeIsFailed = true,
        });
        holder.IndexersList.Add(new Indexer(error, [new Parameter("position", f.Built.Type("Int32"))], DeclarationFragments.Public)
        {
            DeclaringType = holder,
            TypeIsFailed = true,
        });
        _ = f.Local("holder", holder);
        _ = f.Local("stored", error, failed: true);
        var binding = shape switch
        {
            "bare field" or "bare property" => new BindingContext(new BodyScope(new MethodScope(holder.Scope)), null),
            "backing field" => new BindingContext(f.Scope, null) { EnclosingProperty = property },
            _ => f.Binding,
        };
        var target = shape switch
        {
            "bare field" => "Field",
            "bare property" => "Property",
            "field" => "holder.Field",
            "property" => "holder.Property",
            "backing field" => "field",
            "index" => "holder[1]",
            _ => "stored",
        };

        var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression($"{target} {operation} x => x"), binding, f.Builder);

        var value = bound switch
        {
            AssignmentExpression assignment => assignment.Value,
            ReplaceExpression replace => replace.Value,
            CompoundAssignmentExpression compound => compound.Value,
            _ => throw new InvalidOperationException($"Expected a bound assignment, got {bound.GetType().Name}."),
        };
        _ = Assert.IsType<ErrorExpression>(value);
        Assert.Empty(f.Diagnostics.Admitted);
        Assert.False(binding.TargetTypeIsFailed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingLambdaContextStillReportsWhenTheStorageTypeDidNotFail(bool failedInitializer)
    {
        var f = new BindingFragments();
        _ = f.Local("stored", failedInitializer ? f.Built.Type("Int32") : ErrorType.Instance, failed: failedInitializer);

        var assignment = Assert.IsType<AssignmentExpression>(
            ExpressionBinder.BindExpression(ParsedSyntax.Expression("stored = x => x"), f.Binding, f.Builder));

        _ = Assert.IsType<ErrorExpression>(assignment.Value);
        Assert.Same(ProgramModelDiagnostics.LambdaParameterNeedsAType, Assert.Single(f.Diagnostics.Admitted).Descriptor);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AnArrayElementNeedsAReportedElementTypeFailureToSuppressLambdaInference(bool reported, bool failedElement)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        IMistType elementType = failedElement ? ErrorType.Instance : f.Built.Type("Int32");
        _ = f.Local("slots", f.Builder.Resolver.ConstructArray(elementType, length: 1), failed: reported);

        var bound = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression("slots[1] = x => x"), f.Binding, f.Builder));

        _ = Assert.IsType<ErrorExpression>(bound.Value);
        if(reported && failedElement)
        {
            Assert.Empty(f.Diagnostics.Admitted);
        }
        else
        {
            Assert.Same(ProgramModelDiagnostics.LambdaParameterNeedsAType, Assert.Single(f.Diagnostics.Admitted).Descriptor);
        }
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 2)]
    public void IndexedAssignmentCarriesTheFailedSlotIntoTheLiteral(bool array, bool siblingLambda, int indexCount)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var integer = f.Built.Type("Int32");
        var error = ErrorType.Instance;
        var element = array ? f.Builder.Resolver.ConstructArray(error, length: 1)
            : f.Built.Interner.GetOrCreateTupleType([error, integer]);
        var receiver = element;
        for(var index = 0; index < indexCount; index++)
        {
            receiver = f.Builder.Resolver.ConstructArray(receiver, length: 1);
        }

        var local = new LocalVariable("slots", receiver) { TypeIsFailed = true };
        f.Scope.DeclareLocal(local, BindingFragments.At<UninitializedVariableDeclarationNode>(), f.Diagnostics);
        var target = "slots" + string.Concat(Enumerable.Repeat("[1]", indexCount));
        var value = array ? "[x => x]" : siblingLambda ? "(x => x, independent => independent)" : "(x => x, 1)";

        var assignment = Assert.IsType<AssignmentExpression>(
            ExpressionBinder.BindExpression(ParsedSyntax.Expression($"{target} = {value}"), f.Binding, f.Builder));

        Assert.Same(element, Assert.IsType<ErrorExpression>(assignment.Target).FailedStorageType);
        if(siblingLambda)
        {
            var diagnostic = Assert.Single(f.Diagnostics.Admitted);
            Assert.Same(ProgramModelDiagnostics.LambdaParameterNeedsAType, diagnostic.Descriptor);
            Assert.Equal(new NameValue("independent"), Assert.Single(diagnostic.Arguments));
        }
        else
        {
            Assert.Empty(f.Diagnostics.Admitted);
        }
    }

    [Fact]
    public void AssignmentToAnInferredParameterUsesItsFailedTypeSlot()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var parameterType = f.Built.Interner.GetOrCreateTupleType([ErrorType.Instance, integer]);
        var syntax = ParsedSyntax.Parse("x => x = (nested => nested, 1)", MistParser.WithPositions.ParseLambdaExpression);
        var signature = f.Built.Interner.GetOrCreateFunctionType([parameterType], parameterType);

        using(f.Binding.PushTargetType(signature, isFailed: true))
        {
            var lambda = Assert.IsType<LambdaExpression>(LambdaBinder.Bind(syntax, f.Binding, f.Builder));
            Assert.True(Assert.Single(lambda.Parameters).TypeIsFailed);
            Assert.Same(parameterType, Assert.IsType<AssignmentExpression>(lambda.Result).Target.Type);
        }

        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public void OnlyTheLambdaAssignedToAFailedSlotSharesItsReportedFailure(bool array, bool siblingLambda, bool wholeValueLambda)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var declaration = ParsedSyntax.Statement(array ? "Missing[1] stored;" : "(Missing, Int32) stored;");
        _ = StatementBinder.BindStatement(declaration, f.Binding, f.Builder);

        var value = (array, wholeValueLambda, siblingLambda) switch
        {
            (_, true, _) => "independent => independent",
            (true, false, _) => "[x => x]",
            (_, false, true) => "(x => x, independent => independent)",
            _ => "(x => x, 1)",
        };
        _ = ExpressionBinder.BindExpression(ParsedSyntax.Expression($"stored = {value}"), f.Binding, f.Builder);

        var diagnostics = f.Diagnostics.Admitted;
        var independent = siblingLambda || wholeValueLambda;
        Assert.Equal("MIST0298", diagnostics[0].Number.Value);
        Assert.Equal(independent ? 2 : 1, diagnostics.Count);
        if(independent)
        {
            Assert.Same(ProgramModelDiagnostics.LambdaParameterNeedsAType, diagnostics[1].Descriptor);
            Assert.Equal(new NameValue("independent"), Assert.Single(diagnostics[1].Arguments));
        }
    }

    [Fact]
    public void AFailedInitializerDoesNotMarkAnUnfinishedTupleTypeAsReported()
    {
        var f = new BindingFragments();
        f.Types.DeclareTopLevelType("Unfinished", ErrorType.Instance);
        var declaration = ParsedSyntax.Statement("(Unfinished, Int32) stored = missing;");
        _ = StatementBinder.BindStatement(declaration, f.Binding, f.Builder);

        _ = ExpressionBinder.BindExpression(ParsedSyntax.Expression("stored = (x => x, 1)"), f.Binding, f.Builder);

        Assert.Equal(["MIST0296", "MIST0360"], f.Diagnostics.Admitted.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("tuple")]
    [InlineData("array")]
    [InlineData("union")]
    public void AReportedTypeFailureReachesALambdaInANestedLiteral(string shape)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Array<,>"));
        var declaration = ParsedSyntax.Statement(shape switch
        {
            "array" => "((Missing, Int32))[1] stored = [(x => x, 1)];",
            "union" => "((Missing | Int32, Int32), Int32) stored = ((x => x, 1), 1);",
            _ => "((Missing, Int32), Int32) stored = ((x => x, 1), 1);",
        });

        _ = StatementBinder.BindStatement(declaration, f.Binding, f.Builder);

        Assert.Equal("MIST0298", Assert.Single(f.Diagnostics.Admitted).Number.Value);
    }
}