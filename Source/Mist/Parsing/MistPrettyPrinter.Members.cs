using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private void EmitFieldDeclaration(FieldDeclarationNode fieldDecl)
    {
        var modifiers = EmitModifiers(fieldDecl.Modifiers);
        var ownership = EmitOwnershipSpecifier(fieldDecl.OwnershipSpecifier);
        var type = EmitTypeReference(fieldDecl.Type);
        var name = fieldDecl.Name.Lexeme;

        if(fieldDecl.Initializer is not null)
        {
            AppendLine($"{modifiers}{ownership}{type} {name} = {EmitExpression(fieldDecl.Initializer)};");
        }
        else
        {
            AppendLine($"{modifiers}{ownership}{type} {name};");
        }
    }

    private void EmitConstructorDeclaration(ConstructorDeclarationNode ctorDecl)
    {
        var modifiers = EmitModifiers(ctorDecl.Modifiers);
        var name = ctorDecl.Name.Lexeme;
        var parameters = EmitParameterList(ctorDecl.Parameters);
        var withClauses = EmitWithClauses(ctorDecl.WithClauses);
        var constraints = EmitConstraintClauses(ctorDecl.Constraints);

        var chain = "";
        if(ctorDecl.Chain is ThisChainConstructorChainNode thisChain)
        {
            chain = " : this(" + EmitArgumentList(thisChain.Arguments) + ")";
        }
        else if(ctorDecl.Chain is BaseChainConstructorChainNode baseChain)
        {
            chain = " : base(" + EmitArgumentList(baseChain.Arguments) + ")";
        }

        AppendLine($"{modifiers}{name}({parameters}){withClauses}{constraints}{chain} {{");
        indentLevel++;

        if(ctorDecl.Body.GetBlock() is BlockNode ctorBlock)
        {
            foreach(var stmt in ctorBlock.Statements)
            {
                EmitStatement(stmt);
            }
        }

        indentLevel--;
        AppendLine("}");
    }

    private void EmitMethodDeclaration(MethodDeclarationNode methodDecl)
    {
        var modifiers = EmitModifiers(methodDecl.Modifiers);
        var returnOwnership = EmitOwnershipSpecifier(methodDecl.ReturnOwnership);
        var returnType = EmitTypeReference(methodDecl.ReturnType);
        var name = EmitClosingQualifier(methodDecl.Closing) + methodDecl.Name.Lexeme;
        var typeParams = EmitTypeParameterList(methodDecl.TypeParams);
        var parameters = EmitParameterList(methodDecl.Parameters);
        var withClauses = EmitWithClauses(methodDecl.WithClauses);
        var constraints = EmitConstraintClauses(methodDecl.Constraints);

        if(methodDecl.Body is CallableNoBodyCallableBodyNode)
        {
            AppendLine($"{modifiers}{returnOwnership}{returnType} {name}{typeParams}({parameters}){withClauses}{constraints};");
            return;
        }

        AppendLine($"{modifiers}{returnOwnership}{returnType} {name}{typeParams}({parameters}){withClauses}{constraints} {{");
        indentLevel++;

        if(methodDecl.Body.GetBlock() is BlockNode methodBlock)
        {
            foreach(var stmt in methodBlock.Statements)
            {
                EmitStatement(stmt);
            }
        }

        indentLevel--;
        AppendLine("}");
    }

    private void EmitPropertyDeclaration(PropertyDeclarationNode propertyDecl)
    {
        switch(propertyDecl)
        {
            case BlockPropertyPropertyDeclarationNode blockProp:
                EmitBlockPropertyDeclaration(blockProp);
                break;
            case ExpressionBodiedPropertyPropertyDeclarationNode exprProp:
                EmitExpressionBodiedPropertyDeclaration(exprProp);
                break;
        }
    }

    private void EmitBlockPropertyDeclaration(BlockPropertyPropertyDeclarationNode blockProp)
    {
        var modifiers = EmitModifiers(blockProp.Modifiers);
        var type = EmitTypeReference(blockProp.Type);
        var name = EmitClosingQualifier(blockProp.Closing) + blockProp.Name.Lexeme;

        var accessorParts = new List<string>();
        foreach(var accessor in blockProp.Accessors)
        {
            accessorParts.Add(EmitAccessorDeclaration(accessor));
        }

        var accessorBody = string.Join(" ", accessorParts);

        if(blockProp.Initializer is not null)
        {
            var init = EmitExpression(blockProp.Initializer);
            AppendLine($"{modifiers}{type} {name} {{ {accessorBody} }} = {init};");
        }
        else
        {
            AppendLine($"{modifiers}{type} {name} {{ {accessorBody} }}");
        }
    }

    private string EmitClosingQualifier(ClosingQualifierNode? closing)
    {
        return closing is null ? "" : closing.AbstractName.Lexeme + EmitTypeArgumentList(closing.AbstractTypeArgs) + ".";
    }

    private void EmitExpressionBodiedPropertyDeclaration(ExpressionBodiedPropertyPropertyDeclarationNode exprProp)
    {
        var modifiers = EmitModifiers(exprProp.Modifiers);
        var type = EmitTypeReference(exprProp.Type);
        var name = EmitClosingQualifier(exprProp.Closing) + exprProp.Name.Lexeme;
        var body = EmitExpression(exprProp.Body);

        AppendLine($"{modifiers}{type} {name} => {body};");
    }

    private string EmitAccessorDeclaration(AccessorDeclarationNode accessor)
    {
        switch(accessor)
        {
            case AutoGetAccessorAccessorDeclarationNode autoGet:
                {
                    var mod = EmitAccessorPromise(autoGet.Promise) + EmitAccessorModifier(autoGet.AccessorModifier);
                    return $"{mod}get;";
                }
            case BlockGetAccessorAccessorDeclarationNode blockGet:
                {
                    var mod = EmitAccessorPromise(blockGet.Promise) + EmitAccessorModifier(blockGet.AccessorModifier);
                    var body = EmitBlockBody(blockGet.Body);
                    return $"{mod}get {body}";
                }
            case ExpressionGetAccessorAccessorDeclarationNode exprGet:
                {
                    var mod = EmitAccessorPromise(exprGet.Promise) + EmitAccessorModifier(exprGet.AccessorModifier);
                    var expr = EmitExpression(exprGet.Expression);
                    return $"{mod}get => {expr};";
                }

            case AutoSetAccessorAccessorDeclarationNode autoSet:
                {
                    var mod = EmitAccessorPromise(autoSet.Promise) + EmitAccessorModifier(autoSet.AccessorModifier);
                    return $"{mod}set;";
                }
            case BlockSetAccessorAccessorDeclarationNode blockSet:
                {
                    var mod = EmitAccessorPromise(blockSet.Promise) + EmitAccessorModifier(blockSet.AccessorModifier);
                    var body = EmitBlockBody(blockSet.Body);
                    return $"{mod}set {body}";
                }
            case ExpressionSetAccessorAccessorDeclarationNode exprSet:
                {
                    var mod = EmitAccessorPromise(exprSet.Promise) + EmitAccessorModifier(exprSet.AccessorModifier);
                    var expr = EmitExpression(exprSet.Expression);
                    return $"{mod}set => {expr};";
                }

            case AutoInitAccessorAccessorDeclarationNode autoInit:
                {
                    var mod = EmitAccessorPromise(autoInit.Promise) + EmitAccessorModifier(autoInit.AccessorModifier);
                    return $"{mod}init;";
                }
            case BlockInitAccessorAccessorDeclarationNode blockInit:
                {
                    var mod = EmitAccessorPromise(blockInit.Promise) + EmitAccessorModifier(blockInit.AccessorModifier);
                    var body = EmitBlockBody(blockInit.Body);
                    return $"{mod}init {body}";
                }
            case ExpressionInitAccessorAccessorDeclarationNode exprInit:
                {
                    var mod = EmitAccessorPromise(exprInit.Promise) + EmitAccessorModifier(exprInit.AccessorModifier);
                    var expr = EmitExpression(exprInit.Expression);
                    return $"{mod}init => {expr};";
                }

            default:
                return "";
        }
    }

    private static string EmitAccessorPromise(AccessorPromiseNode? promise)
    {
        return promise switch
        {
            LocalReadonlyAccessorPromiseAccessorPromiseNode => "local readonly ",
            LocalAccessorPromiseAccessorPromiseNode => "local ",
            PureAccessorPromiseAccessorPromiseNode => "pure ",
            _ => "",
        };
    }

    private static string EmitAccessorModifier(ModifierNode? modifier)
    {
        if(modifier is null)
        {
            return "";
        }

        return modifier switch
        {
            PublicModifierModifierNode => "public ",
            PrivateModifierModifierNode => "private ",
            StaticModifierModifierNode => "static ",
            _ => "",
        };
    }

    private string EmitBlockBody(BlockNode block)
    {
        if(block.Statements.IsEmpty)
        {
            return "{ }";
        }

        var parts = new List<string>();
        foreach(var stmt in block.Statements)
        {
            parts.Add(EmitStatementInline(stmt));
        }

        return $"{{ {string.Join(" ", parts)} }}";
    }

    private string EmitStatementInline(StatementNode stmt)
    {
        switch(stmt)
        {
            case ReturnStatementStatementNode returnStmt:
                {
                    if(returnStmt.ReturnStatement.Value is not null)
                    {
                        return $"return {EmitExpression(returnStmt.ReturnStatement.Value)};";
                    }

                    return "return;";
                }
            case ExpressionStatementStatementNode exprStmt:
                return $"{EmitExpression(exprStmt.ExpressionStatement.Expression)};";
            case VariableDeclarationStatementStatementNode varDeclStmt:
                {
                    switch(varDeclStmt.VariableDeclaration)
                    {
                        case TypedVariableDeclarationVariableDeclarationStatementNode typed:
                            {
                                var readonlyPrefix = typed.ReadonlyModifier is not null ? "readonly " : "";
                                var type = EmitTypeReference(typed.Type);
                                var name = typed.Name.Lexeme;
                                var init = EmitExpression(typed.Initializer);
                                return $"{readonlyPrefix}{type} {name} = {init};";
                            }
                        case InferredVariableDeclarationVariableDeclarationStatementNode inferred:
                            {
                                var readonlyPrefix = inferred.ReadonlyModifier is not null ? "readonly " : "";
                                var name = inferred.Name.Lexeme;
                                var init = EmitExpression(inferred.Initializer);
                                return $"{readonlyPrefix}var {name} = {init};";
                            }
                        default:
                            return "";
                    }
                }
            case IfStatementStatementNode ifStmt:
                {
                    var condition = EmitExpression(ifStmt.IfStatement.Condition);
                    return $"if ({condition}) {{ ... }}";
                }
            case WhileStatementStatementNode whileStmt:
                {
                    var condition = EmitExpression(whileStmt.WhileStatement.Condition);
                    return $"while ({condition}) {{ ... }}";
                }
            case BreakStatementStatementNode:
                return "break;";
            default:
                return "";
        }
    }

    private void EmitIndexerDeclaration(IndexerDeclarationNode indexerDecl)
    {
        var modifiers = EmitModifiers(indexerDecl.Modifiers);
        var type = EmitTypeReference(indexerDecl.Type);
        var parameters = EmitParameterList(indexerDecl.Parameters);
        var constraints = EmitConstraintClauses(indexerDecl.Constraints);

        if(indexerDecl.Body is BlockIndexerBodyIndexerBodyNode blockBody)
        {
            var accessorParts = new List<string>();
            foreach(var accessor in blockBody.Accessors)
            {
                accessorParts.Add(EmitAccessorDeclaration(accessor));
            }

            var accessorBody = string.Join(" ", accessorParts);
            AppendLine($"{modifiers}{type} this[{parameters}]{constraints} {{ {accessorBody} }}");
        }
        else
        {
            AppendLine($"{modifiers}{type} this[{parameters}]{constraints};");
        }
    }

    private void EmitOperatorDeclaration(OperatorDeclarationNode opDecl)
    {
        var modifiers = EmitModifiers(opDecl.Modifiers);
        var returnType = EmitTypeReference(opDecl.ReturnType);
        var symbol = opDecl.Symbol switch
        {
            PlusOpOperatorSymbolNode => "+",
            MinusOpOperatorSymbolNode => "-",
            StarOpOperatorSymbolNode => "*",
            SlashOpOperatorSymbolNode => "/",
            ModuloOpOperatorSymbolNode => "%",
            EqualEqualOpOperatorSymbolNode => "==",
            NotEqualOpOperatorSymbolNode => "!=",
            LessThanOpOperatorSymbolNode => "<",
            GreaterThanOpOperatorSymbolNode => ">",
            LessThanOrEqualOpOperatorSymbolNode => "<=",
            GreaterThanOrEqualOpOperatorSymbolNode => ">=",
            LogicalAndOpOperatorSymbolNode => "&&",
            LogicalOrOpOperatorSymbolNode => "||",
            ExclamationOpOperatorSymbolNode => "!",
            _ => "?",
        };
        var parameters = EmitParameterList(opDecl.Parameters);
        var typeParameters = EmitTypeParameterList(opDecl.TypeParams);
        var constraints = EmitConstraintClauses(opDecl.Constraints);

        if(opDecl.Body is CallableBlockBodyCallableBodyNode blockBody)
        {
            AppendLine($"{modifiers}{returnType} operator {symbol}{typeParameters}({parameters}){constraints} {{");
            indentLevel++;

            foreach(var stmt in blockBody.Block.Statements)
            {
                EmitStatement(stmt);
            }

            indentLevel--;
            AppendLine("}");
        }
        else
        {
            AppendLine($"{modifiers}{returnType} operator {symbol}{typeParameters}({parameters}){constraints};");
        }
    }

    private void EmitCastOperatorDeclaration(CastOperatorDeclarationNode castOpDecl)
    {
        var modifiers = EmitModifiers(castOpDecl.Modifiers);
        var castKind = castOpDecl.CastKind is ImplicitCastCastOperatorKindNode
            ? "implicit" : "explicit";
        var targetType = EmitTypeReference(castOpDecl.TargetType);
        var parameters = EmitParameterList(castOpDecl.Parameters);

        if(castOpDecl.Body is CallableBlockBodyCallableBodyNode blockBody)
        {
            AppendLine($"{modifiers}{castKind} operator {targetType}({parameters}) {{");
            indentLevel++;

            foreach(var stmt in blockBody.Block.Statements)
            {
                EmitStatement(stmt);
            }

            indentLevel--;
            AppendLine("}");
        }
        else
        {
            AppendLine($"{modifiers}{castKind} operator {targetType}({parameters});");
        }
    }
}