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
            "field" => BindingFragments.Expression(BindingFragments.Identifier("holder"), Member("Field")),
            "property" => BindingFragments.Expression(BindingFragments.Identifier("holder"), Member("Property")),
            "index" => BindingFragments.Expression(BindingFragments.Identifier("holder"), new IndexSuffixPostfixSuffixNode { Index = Number() }),
            _ => BindingFragments.Expression(BindingFragments.Identifier("stored")),
        };

        var assignment = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(Assign(target, Number()), f.Binding, f.Builder));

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
            Assign(BindingFragments.Expression(BindingFragments.Identifier("stored")), BindingFragments.Expression(BindingFragments.Identifier("source"))),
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
        var value = BindingFragments.At<StringLiteralExpressionPrimaryNode>(47);
        value.StringLiteral = BindingFragments.Token("\"bad\"");

        var assignment = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            Assign(BindingFragments.Expression(BindingFragments.Identifier("stored")), BindingFragments.Expression(value)), f.Binding, f.Builder));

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
        var value = BindingFragments.Expression(new StringLiteralExpressionPrimaryNode { StringLiteral = BindingFragments.Token("\"present\"") });
        var statement = Assert.IsType<ExpressionStatement>(StatementBinder.BindStatement(new ExpressionStatementStatementNode
        {
            ExpressionStatement = new ExpressionStatementNode
            {
                Expression = Assign(BindingFragments.Expression(BindingFragments.Identifier("stored")), value, "??="),
            },
        }, f.Binding, f.Builder));

        var assignment = Assert.IsType<AssignmentExpression>(statement.Expression);
        Assert.True(assignment.IsCoalescing);
        Assert.Same(optional, assignment.Target.Type);
        Assert.Same(text, assignment.Type);
        var read = Assert.IsType<LocalReferenceExpression>(f.Bind(BindingFragments.Identifier("stored")));
        Assert.True(read.IsNarrowed);
        Assert.Same(text, read.Type);

        var reset = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(
            Assign(BindingFragments.Expression(BindingFragments.Identifier("stored")), value), f.Binding, f.Builder));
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
        var assignment = Assign(BindingFragments.Expression(BindingFragments.Identifier("stored")), BindingFragments.Expression(BindingFragments.Identifier("missing")));

        var call = f.Bind(BindingFragments.Identifier("Take"), new InvocationSuffixPostfixSuffixNode { Arguments = BindingFragments.Arguments(assignment) });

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
            "bare field" => BindingFragments.Expression(BindingFragments.Identifier("Field")),
            "bare property" => BindingFragments.Expression(BindingFragments.Identifier("Property")),
            "field" => BindingFragments.Expression(BindingFragments.Identifier("holder"), Member("Field")),
            "property" => BindingFragments.Expression(BindingFragments.Identifier("holder"), Member("Property")),
            "backing field" => BindingFragments.Expression(new FieldKeywordExpressionPrimaryNode()),
            "index" => BindingFragments.Expression(BindingFragments.Identifier("holder"), new IndexSuffixPostfixSuffixNode { Index = Number() }),
            _ => BindingFragments.Expression(BindingFragments.Identifier("stored")),
        };

        var bound = ExpressionBinder.BindExpression(Assign(target, ImplicitLambda(), operation), binding, f.Builder);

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
        var target = BindingFragments.Expression(BindingFragments.Identifier("stored"));

        var assignment = Assert.IsType<AssignmentExpression>(
            ExpressionBinder.BindExpression(Assign(target, ImplicitLambda()), f.Binding, f.Builder));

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
        var target = BindingFragments.Expression(BindingFragments.Identifier("slots"), new IndexSuffixPostfixSuffixNode { Index = Number() });

        var bound = Assert.IsType<AssignmentExpression>(ExpressionBinder.BindExpression(Assign(target, ImplicitLambda()), f.Binding, f.Builder));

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
        var suffixes = Enumerable.Range(0, indexCount)
            .Select(_ => (PostfixSuffixNode)new IndexSuffixPostfixSuffixNode { Index = Number() }).ToArray();
        var target = BindingFragments.Expression(BindingFragments.Identifier("slots"), suffixes);
        var value = array ? BindingFragments.Expression(new ArrayLiteralExpressionPrimaryNode
        {
            Elements = new ArrayElementListNode { First = ImplicitLambda() },
        }) : TupleLiteral(ImplicitLambda(), siblingLambda ? ImplicitLambda("independent") : Number());

        var assignment = Assert.IsType<AssignmentExpression>(
            ExpressionBinder.BindExpression(Assign(target, value), f.Binding, f.Builder));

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
        var target = BindingFragments.Expression(BindingFragments.Identifier("x"));
        var assignment = Assign(target, TupleLiteral(ImplicitLambda("nested"), Number()));
        var syntax = BindingFragments.Lambda(assignment);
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
        var failedType = BindingFragments.TypeName("Missing");
        if(array)
        {
            ((NamedSingleTypeRefSingleTypeRefNode)failedType.First).ArrayRank =
                new SizedArrayRankArrayRankSuffixNode { Size = BindingFragments.Token("1") };
        }

        var declaration = new UninitializedVariableStatementStatementNode
        {
            UninitializedVariable = new UninitializedVariableDeclarationNode
            {
                Type = array ? failedType : TupleTypeSyntax(failedType),
                Name = BindingFragments.Token("stored"),
            },
        };
        _ = StatementBinder.BindStatement(declaration, f.Binding, f.Builder);

        var value = (array, wholeValueLambda) switch
        {
            (_, true) => ImplicitLambda("independent"),
            (true, false) => BindingFragments.Expression(new ArrayLiteralExpressionPrimaryNode
            {
                Elements = new ArrayElementListNode { First = ImplicitLambda() },
            }),
            _ => TupleLiteral(ImplicitLambda(), siblingLambda ? ImplicitLambda("independent") : Number()),
        };
        var target = BindingFragments.Expression(BindingFragments.Identifier("stored"));
        _ = ExpressionBinder.BindExpression(Assign(target, value), f.Binding, f.Builder);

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
        var declaration = new VariableDeclarationStatementStatementNode
        {
            VariableDeclaration = new TypedVariableDeclarationVariableDeclarationStatementNode
            {
                Type = TupleTypeSyntax(BindingFragments.TypeName("Unfinished")),
                Name = BindingFragments.Token("stored"),
                Initializer = BindingFragments.Expression(BindingFragments.Identifier("missing")),
            },
        };
        _ = StatementBinder.BindStatement(declaration, f.Binding, f.Builder);
        var target = BindingFragments.Expression(BindingFragments.Identifier("stored"));

        _ = ExpressionBinder.BindExpression(Assign(target, TupleLiteral(ImplicitLambda(), Number())), f.Binding, f.Builder);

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
        var failedType = BindingFragments.TypeName("Missing");
        if(shape == "union")
        {
            failedType.SingleTypeRefs = [BindingFragments.TypeName("Int32").First];
        }

        var array = shape == "array";
        var tuple = TupleTypeSyntax(failedType);
        var value = TupleLiteral(ImplicitLambda(), Number());
        var declaration = new VariableDeclarationStatementStatementNode
        {
            VariableDeclaration = new TypedVariableDeclarationVariableDeclarationStatementNode
            {
                Type = array ? new TypeReferenceNode
                {
                    First = new ParenthesizedTypeRefSingleTypeRefNode
                    {
                        Inner = tuple,
                        ArrayRank = new SizedArrayRankArrayRankSuffixNode { Size = BindingFragments.Token("1") },
                    },
                } : TupleTypeSyntax(tuple),
                Name = BindingFragments.Token("stored"),
                Initializer = array
                    ? BindingFragments.Expression(new ArrayLiteralExpressionPrimaryNode { Elements = new ArrayElementListNode { First = value } })
                    : TupleLiteral(value, Number()),
            },
        };

        _ = StatementBinder.BindStatement(declaration, f.Binding, f.Builder);

        Assert.Equal("MIST0298", Assert.Single(f.Diagnostics.Admitted).Number.Value);
    }

    private static TypeReferenceNode TupleTypeSyntax(TypeReferenceNode first)
    {
        return new TypeReferenceNode
        {
            First = new TupleSingleTypeRefSingleTypeRefNode
            {
                First = new TupleTypeElementNode { Type = first },
                Rest = new TupleTypeElementNode { Type = BindingFragments.TypeName("Int32") },
            },
        };
    }

    private static ExpressionNode TupleLiteral(ExpressionNode first, ExpressionNode second)
    {
        return BindingFragments.Expression(new TupleLiteralExpressionPrimaryNode
        {
            First = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = first },
            Rest = new UnnamedTupleLiteralElementTupleLiteralElementNode { Value = second },
        });
    }

    private static ExpressionNode ImplicitLambda(string parameterName = "x")
    {
        var lambda = BindingFragments.Lambda(BindingFragments.Expression(BindingFragments.Identifier(parameterName)));
        ((SingleImplicitParamLambdaParameterListNode)lambda.Params).Name = BindingFragments.Token(parameterName);
        return new LambdaFormExpressionNode { Lambda = lambda };
    }

    private static ExpressionNode Number()
    {
        return BindingFragments.Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = BindingFragments.Token("1") });
    }

    private static AssignmentFormExpressionNode Assign(ExpressionNode target, ExpressionNode value, string operation = "=")
    {
        var assignment = (AssignmentFormExpressionNode)target;
        assignment.Assignment.Group0 = new() { Operator = BindingFragments.Token(operation), Value = value };
        return assignment;
    }

    private static MemberAccessSuffixPostfixSuffixNode Member(string name)
    {
        return new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token(name) };
    }
}