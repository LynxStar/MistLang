using Mist.Generated;
using Mist.Parsing;
using Mist.Tests.Generators;
using Mist.Tests.Helpers;

namespace Mist.Tests.Parsing;

[Trait("Tier", "2")]
public sealed class GrammarAlternativePrettyPrinterTests
{
    [Fact]
    public void LambdaPreservesNestedStatementsAndOwnership()
    {
        var lambda = new BlockLambdaLambdaExpressionNode
        {
            Params = new ParenthesizedLambdaParamsLambdaParameterListNode(),
            Body = NestedControlBlock(),
        };
        var declaration = new InferredVariableDeclarationVariableDeclarationStatementNode
        {
            Name = BindingFragments.Token("work"),
            Initializer = new LambdaFormExpressionNode { Lambda = lambda },
        };
        var program = StatementProgram(new VariableDeclarationStatementStatementNode { VariableDeclaration = declaration });

        AssertPrinted(
            "var work = () => { owned int n = 1; if (ready) { while (busy) { break; } } else { return n; } };",
            program);
    }

    [Theory]
    [InlineData("=")]
    [InlineData("=:")]
    [InlineData("??=")]
    [InlineData("+=")]
    [InlineData("-=")]
    [InlineData("*=")]
    [InlineData("/=")]
    [InlineData("%=")]
    public void NestedLambdaAssignmentPreservesItsOperator(string op)
    {
        var assignment = (AssignmentFormExpressionNode)MistAstGenerator.MakeIdentifierExpr("n");
        assignment.Assignment.Group0 = new AssignmentNodeGroup0
        {
            Operator = BindingFragments.Token(op),
            Value = MistAstGenerator.MakeIdentifierExpr("value"),
        };
        var branch = MistAstGenerator.MakeIfStatement(
            MistAstGenerator.MakeIdentifierExpr("ready"),
            [MistAstGenerator.MakeExpressionStatement(assignment)]);
        var lambda = new BlockLambdaLambdaExpressionNode
        {
            Params = new ParenthesizedLambdaParamsLambdaParameterListNode(),
            Body = new BlockNode { Statements = [branch] },
        };
        var declaration = new InferredVariableDeclarationVariableDeclarationStatementNode
        {
            Name = BindingFragments.Token("work"),
            Initializer = new LambdaFormExpressionNode { Lambda = lambda },
        };

        AssertPrinted(
            $"var work = () => {{ if (ready) {{ n {op} value; }} }};",
            StatementProgram(new VariableDeclarationStatementStatementNode { VariableDeclaration = declaration }));
    }

    [Theory]
    [InlineData(true, "var items = new (Left, Right)[n];")]
    [InlineData(false, "var items = new (Left | Right)[n];")]
    public void ParenthesizedElementTypeKeepsItsParentheses(bool isTuple, string expected)
    {
        var left = BindingFragments.TypeName("Left");
        var right = BindingFragments.TypeName("Right");
        ElementTypeRefNode element = isTuple
            ? new TupleElementTypeRefElementTypeRefNode
            {
                Tuple = new TupleSingleTypeRefSingleTypeRefNode
                {
                    First = new TupleTypeElementNode { Type = left },
                    Rest = new TupleTypeElementNode { Type = right },
                },
            }
            : new UnionElementTypeRefElementTypeRefNode { Union = new TypeReferenceNode { First = left.First, SingleTypeRefs = [right.First] } };
        var declaration = new InferredVariableDeclarationVariableDeclarationStatementNode
        {
            Name = BindingFragments.Token("items"),
            Initializer = BindingFragments.Expression(new ArrayCreationExpressionPrimaryNode { Type = element, Size = MistAstGenerator.MakeIdentifierExpr("n") }),
        };

        AssertPrinted(expected, StatementProgram(new VariableDeclarationStatementStatementNode { VariableDeclaration = declaration }));
    }

    [Theory]
    [InlineData("get")]
    [InlineData("set")]
    [InlineData("init")]
    public void BlockAccessorPreservesModifierAndNestedStatements(string accessor)
    {
        var body = NestedControlBlock();
        var modifier = new ProtectedModifierModifierNode();
        AccessorDeclarationNode declaration = accessor switch
        {
            "get" => new BlockGetAccessorAccessorDeclarationNode { AccessorModifier = modifier, Body = body },
            "set" => new BlockSetAccessorAccessorDeclarationNode { AccessorModifier = modifier, Body = body },
            _ => new BlockInitAccessorAccessorDeclarationNode { AccessorModifier = modifier, Body = body },
        };
        var property = new BlockPropertyPropertyDeclarationNode
        {
            Name = BindingFragments.Token("Value"),
            Type = IntType(),
            Accessors = [declaration],
        };
        var program = MistPropertyGenerator.MakeClassWithMembers("P", [new PropertyMemberMemberDeclarationNode { Property = property }]);

        AssertPrinted(
            $$"""
            class P {
                int Value { protected {{accessor}} { owned int n = 1; if (ready) { while (busy) { break; } } else { return n; } } }
            }
            """,
            program);
    }

    [Theory]
    [InlineData("++")]
    [InlineData("--")]
    public void IncrementOperatorsKeepTheirTokenAndPosition(string op)
    {
        var token = BindingFragments.Token(op);
        var target = BindingFragments.Identifier("n");
        var prefix = new PrefixIncrementUnaryNode
        {
            Operator = token,
            Operand = MistAstGenerator.ExtractUnary(MistAstGenerator.WrapPrimary(target)),
        };
        var postfix = BindingFragments.Expression(target, new IncrementSuffixPostfixSuffixNode { Operator = token });

        AssertPrinted(
            $"{op}n;\nn{op};",
            StatementProgram(
                MistAstGenerator.MakeExpressionStatement(BindingFragments.Expression(prefix)),
                MistAstGenerator.MakeExpressionStatement(postfix)));
    }

    [Fact]
    public void NegationKeepsItsTokenSeparateFromPrefixDecrement()
    {
        var decrement = new PrefixIncrementUnaryNode
        {
            Operator = BindingFragments.Token("--"),
            Operand = MistAstGenerator.ExtractUnary(MistAstGenerator.MakeIdentifierExpr("n")),
        };
        var negation = MistAstGenerator.MakeNegate(BindingFragments.Expression(decrement));

        AssertPrinted("- --n;", StatementProgram(MistAstGenerator.MakeExpressionStatement(negation)));
    }

    [Fact]
    public void AsyncBlocksPreserveTheirHintAndBody()
    {
        var body = new BlockNode
        {
            Statements =
            [
                MistAstGenerator.MakeIfStatement(
                    MistAstGenerator.MakeIdentifierExpr("ready"),
                    [MistAstGenerator.MakeReturnStatement(MistPropertyGenerator.MakeIntLiteral("1"))]),
            ],
        };
        var plain = new AsyncBlockExpressionUnaryNode { Body = body };
        var hinted = new AsyncHintBlockExpressionUnaryNode { Hint = BindingFragments.Token("io"), Body = body };

        AssertPrinted(
            """
            async { if (ready) { return 1; } };
            async io { if (ready) { return 1; } };
            """,
            StatementProgram(
                MistAstGenerator.MakeExpressionStatement(BindingFragments.Expression(plain)),
                MistAstGenerator.MakeExpressionStatement(BindingFragments.Expression(hinted))));
    }

    [Fact]
    public void DeclarationAttributesModifiersAndConstraintsKeepTheirSyntax()
    {
        var attribute = new AttributeNode
        {
            Name = new QualifiedIdentifierNode
            {
                IDENTIFIER = BindingFragments.Token("Meta"),
                IDENTIFIERs = [BindingFragments.Token("Tag")],
            },
            TypeArgs = BindingFragments.TypeArguments("Widget"),
            Arguments = new AttributeArgumentsNode
            {
                ArgList = new AttributeArgumentListNode
                {
                    AttributeArgument = new PositionalAttributeArgumentAttributeArgumentNode
                    {
                        Value = new RegularExpressionAttributeExpressionNode { Expr = MistPropertyGenerator.MakeIntLiteral("1") },
                    },
                    AttributeArguments =
                    [
                        new NamedAttributeArgumentAttributeArgumentNode
                        {
                            Name = BindingFragments.Token("Target"),
                            Value = new GenericTypeLiteralExpressionAttributeExpressionNode
                            {
                                Name = BindingFragments.Name("Box"),
                                TypeArgs = BindingFragments.TypeArguments("Widget"),
                            },
                        },
                    ],
                },
            },
        };
        var type = new TypeBodyDeclarationNode
        {
            Attributes =
            [
                new AttributeListNode
                {
                    Attribute = attribute,
                    Attributes = [new AttributeNode { Name = BindingFragments.Name("Other"), Arguments = new AttributeArgumentsNode() }],
                },
                new AttributeListNode { Attribute = new AttributeNode { Name = BindingFragments.Name("Marker") } },
            ],
            Keyword = new ClassKeywordTypeKeywordNode(),
            Name = BindingFragments.Token("P"),
            TypeParams = new TypeParameterListNode
            {
                TypeParameter = new RegularTypeParameterTypeParameterNode { Name = BindingFragments.Token("T") },
            },
            Modifiers = [new InternalModifierModifierNode(), new SealedModifierModifierNode()],
            Constraints =
            [
                new GenericConstraintClauseWhereClauseNode
                {
                    Name = BindingFragments.Token("T"),
                    Constraints = new ConstraintListNode
                    {
                        Constraint = new LinearConstraintConstraintNode(),
                        Constraints = [new AffineConstraintConstraintNode(), new RelevantConstraintConstraintNode()],
                    },
                },
            ],
        };

        AssertPrinted(
            """
            [Meta.Tag<Widget>(1, Target = Box<Widget>), Other()] [Marker] internal sealed class P<T> where T : linear, affine, relevant {
            }
            """, TypeProgram(type));
    }

    [Fact]
    public void WithVariableBlockKeepsItsBindingAndNestedDeclarations()
    {
        var declaration = new UninitializedVariableDeclarationNode
        {
            OwnershipSpecifier = new BorrowedSpecifierOwnershipSpecifierNode(),
            Type = IntType(),
            Name = BindingFragments.Token("count"),
        };
        var block = new WithVarBlockStatementNode
        {
            Name = BindingFragments.Token("resource"),
            Initializer = BindingFragments.Expression(BindingFragments.Identifier("Open"), new InvocationSuffixPostfixSuffixNode()),
            Body = new BlockNode
            {
                Statements = [new UninitializedVariableStatementStatementNode { UninitializedVariable = declaration }],
            },
        };

        AssertPrinted(
            """
            with (var resource = Open()) {
                borrowed int count;
            }
            """,
            StatementProgram(new WithVarBlockStatementStatementNode { WithVarBlockStatement = block }));
    }

    [Fact]
    public void WithConformanceKeepsTargetTypeArgumentsAndEveryMapping()
    {
        var declaration = new WithDeclarationNode
        {
            TypeName = BindingFragments.Token("Widget"),
            AbstractName = BindingFragments.Token("IShape"),
            AbstractTypeArgs = BindingFragments.TypeArguments("Measure"),
            Mappings =
            [
                new MemberMappingNode { SourceName = BindingFragments.Token("Area"), TargetName = BindingFragments.Token("Size") },
                new MemberMappingNode { SourceName = BindingFragments.Token("Label"), TargetName = BindingFragments.Token("Name") },
            ],
        };

        AssertPrinted(
            """
            with Widget : IShape<Measure> {
                Area as Size;
                Label as Name;
            }
            """,
            new CompilationUnitNode { Items = [new WithItemTopLevelItemNode { WithDeclaration = declaration }] });
    }

    [Fact]
    public void ConstructorsPreserveBothCallableBodyForms()
    {
        var type = new TypeBodyDeclarationNode
        {
            Keyword = new StructKeywordTypeKeywordNode(),
            Name = BindingFragments.Token("Int32"),
            Modifiers = [new IntrinsicModifierModifierNode(), new PublicModifierModifierNode()],
            Members =
            [
                new ConstructorMemberMemberDeclarationNode
                {
                    Constructor = new ConstructorDeclarationNode
                    {
                        Name = BindingFragments.Token("Int32"),
                        Modifiers = [new IntrinsicModifierModifierNode(), new PublicModifierModifierNode()],
                        Body = new CallableNoBodyCallableBodyNode(),
                    },
                },
                new ConstructorMemberMemberDeclarationNode
                {
                    Constructor = new ConstructorDeclarationNode
                    {
                        Name = BindingFragments.Token("Int32"),
                        Parameters = new ParameterListNode
                        {
                            Parameter = new ParameterNode { Type = IntType(), Name = BindingFragments.Token("n") },
                        },
                        Chain = new ThisChainConstructorChainNode(),
                        Body = new CallableBlockBodyCallableBodyNode
                        {
                            Block = new BlockNode { Statements = [MistAstGenerator.MakeReturnStatement()] },
                        },
                    },
                },
            ],
        };

        AssertPrinted(
            """
            intrinsic public struct Int32 {
                intrinsic public Int32();

                Int32(int n) : this() {
                    return;
                }
            }
            """, TypeProgram(type));
    }

    private static BlockNode NestedControlBlock()
    {
        var owned = new TypedVariableDeclarationVariableDeclarationStatementNode
        {
            Type = IntType(),
            Name = BindingFragments.Token("n"),
            OwnershipSpecifier = new OwnedSpecifierOwnershipSpecifierNode(),
            Initializer = MistPropertyGenerator.MakeIntLiteral("1"),
        };
        var condition = MistAstGenerator.MakeIdentifierExpr("ready");
        var loop = MistAstGenerator.MakeWhileStatement(MistAstGenerator.MakeIdentifierExpr("busy"),
            [new BreakStatementStatementNode { BreakStatement = new BreakStatementNode() }]);
        var branch = new IfStatementNode
        {
            Condition = condition,
            ThenBranch = new BlockNode { Statements = [loop] },
            ElseBranch = new ElseBlockElseClauseNode
            {
                ElseBlock = new BlockNode { Statements = [MistAstGenerator.MakeReturnStatement(MistAstGenerator.MakeIdentifierExpr("n"))] },
            },
        };

        return new BlockNode
        {
            Statements =
            [
                new VariableDeclarationStatementStatementNode { VariableDeclaration = owned },
                new IfStatementStatementNode { IfStatement = branch },
            ],
        };
    }

    private static TypeReferenceNode IntType()
    {
        return new TypeReferenceNode
        {
            First = new PrimitiveSingleTypeRefSingleTypeRefNode { PrimitiveType = new IntTypePrimitiveTypeNode() },
        };
    }

    private static CompilationUnitNode StatementProgram(params StatementNode[] statements)
    {
        return new CompilationUnitNode
        {
            Items = [.. statements.Select(statement => new StatementItemTopLevelItemNode { Statement = statement })],
        };
    }

    private static CompilationUnitNode TypeProgram(TypeBodyDeclarationNode type)
    {
        return new CompilationUnitNode
        {
            Items = [new TypeItemTopLevelItemNode { TypeDeclaration = new BodyTypeTypeDeclarationNode { TypeBody = type } }],
        };
    }

    private static void AssertPrinted(string expected, CompilationUnitNode program)
    {
        Assert.Equal(expected.ReplaceLineEndings("\n") + "\n", MistPrettyPrinter.Print(program).ReplaceLineEndings("\n"));
    }
}