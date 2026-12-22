using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private void EmitFieldDeclaration(FieldDeclarationNode fieldDecl)
    {
        var prefix = EmitAttributeLists(fieldDecl.Attributes) + EmitModifiers(fieldDecl.Modifiers);
        var ownership = EmitOwnershipSpecifier(fieldDecl.OwnershipSpecifier);
        var type = EmitTypeReference(fieldDecl.Type);
        var name = fieldDecl.Name.Lexeme;

        if(fieldDecl.Initializer is not null)
        {
            AppendLine($"{prefix}{ownership}{type} {name} = {EmitExpression(fieldDecl.Initializer)};");
        }
        else
        {
            AppendLine($"{prefix}{ownership}{type} {name};");
        }
    }

    private void EmitConstructorDeclaration(ConstructorDeclarationNode ctorDecl)
    {
        var prefix = EmitAttributeLists(ctorDecl.Attributes) + EmitModifiers(ctorDecl.Modifiers);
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

        var signature = $"{prefix}{name}({parameters}){withClauses}{constraints}{chain}";
        if(ctorDecl.Body is CallableNoBodyCallableBodyNode)
        {
            AppendLine($"{signature};");
            return;
        }

        if(ctorDecl.Body.GetBlock() is BlockNode ctorBlock)
        {
            EmitStatementBlock($"{signature} {{", ctorBlock);
        }
    }

    private void EmitMethodDeclaration(MethodDeclarationNode methodDecl)
    {
        var prefix = EmitAttributeLists(methodDecl.Attributes) + EmitModifiers(methodDecl.Modifiers);
        var claim = methodDecl.Loan is { } loan ? $"borrow({loan.Source.Lexeme}) " : "";
        var returnOwnership = claim + EmitOwnershipSpecifier(methodDecl.ReturnOwnership);
        var returnType = EmitTypeReference(methodDecl.ReturnType);
        var name = EmitClosingQualifier(methodDecl.Closing) + methodDecl.Name.Lexeme;
        var typeParams = EmitTypeParameterList(methodDecl.TypeParams);
        var parameters = EmitParameterList(methodDecl.Parameters);
        var withClauses = EmitWithClauses(methodDecl.WithClauses);
        var constraints = EmitConstraintClauses(methodDecl.Constraints);

        if(methodDecl.Body is CallableNoBodyCallableBodyNode)
        {
            AppendLine($"{prefix}{returnOwnership}{returnType} {name}{typeParams}({parameters}){withClauses}{constraints};");
            return;
        }

        AppendLine($"{prefix}{returnOwnership}{returnType} {name}{typeParams}({parameters}){withClauses}{constraints} {{");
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
        var prefix = EmitAttributeLists(blockProp.Attributes) + EmitModifiers(blockProp.Modifiers);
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
            AppendLine($"{prefix}{type} {name} {{ {accessorBody} }} = {init};");
        }
        else
        {
            AppendLine($"{prefix}{type} {name} {{ {accessorBody} }}");
        }
    }

    private string EmitClosingQualifier(ClosingQualifierNode? closing)
    {
        return closing is null ? "" : closing.AbstractName.Lexeme + EmitTypeArgumentList(closing.AbstractTypeArgs) + ".";
    }

    private void EmitExpressionBodiedPropertyDeclaration(ExpressionBodiedPropertyPropertyDeclarationNode exprProp)
    {
        var prefix = EmitAttributeLists(exprProp.Attributes) + EmitModifiers(exprProp.Modifiers);
        var type = EmitTypeReference(exprProp.Type);
        var name = EmitClosingQualifier(exprProp.Closing) + exprProp.Name.Lexeme;
        var body = EmitExpression(exprProp.Body);

        AppendLine($"{prefix}{type} {name} => {body};");
    }

    private string EmitAccessorDeclaration(AccessorDeclarationNode accessor)
    {
        switch(accessor)
        {
            case AutoGetAccessorAccessorDeclarationNode autoGet:
                {
                    var mod = EmitAccessorPromise(autoGet.Promise) + EmitModifier(autoGet.AccessorModifier);
                    return $"{mod}get;";
                }
            case BlockGetAccessorAccessorDeclarationNode blockGet:
                {
                    var mod = EmitAccessorPromise(blockGet.Promise) + EmitModifier(blockGet.AccessorModifier);
                    var body = EmitInlineBlock(blockGet.Body);
                    return $"{mod}get {body}";
                }
            case ExpressionGetAccessorAccessorDeclarationNode exprGet:
                {
                    var mod = EmitAccessorPromise(exprGet.Promise) + EmitModifier(exprGet.AccessorModifier);
                    var expr = EmitExpression(exprGet.Expression);
                    return $"{mod}get => {expr};";
                }

            case AutoSetAccessorAccessorDeclarationNode autoSet:
                {
                    var mod = EmitAccessorPromise(autoSet.Promise) + EmitModifier(autoSet.AccessorModifier);
                    return $"{mod}set;";
                }
            case BlockSetAccessorAccessorDeclarationNode blockSet:
                {
                    var mod = EmitAccessorPromise(blockSet.Promise) + EmitModifier(blockSet.AccessorModifier);
                    var body = EmitInlineBlock(blockSet.Body);
                    return $"{mod}set {body}";
                }
            case ExpressionSetAccessorAccessorDeclarationNode exprSet:
                {
                    var mod = EmitAccessorPromise(exprSet.Promise) + EmitModifier(exprSet.AccessorModifier);
                    var expr = EmitExpression(exprSet.Expression);
                    return $"{mod}set => {expr};";
                }

            case AutoInitAccessorAccessorDeclarationNode autoInit:
                {
                    var mod = EmitAccessorPromise(autoInit.Promise) + EmitModifier(autoInit.AccessorModifier);
                    return $"{mod}init;";
                }
            case BlockInitAccessorAccessorDeclarationNode blockInit:
                {
                    var mod = EmitAccessorPromise(blockInit.Promise) + EmitModifier(blockInit.AccessorModifier);
                    var body = EmitInlineBlock(blockInit.Body);
                    return $"{mod}init {body}";
                }
            case ExpressionInitAccessorAccessorDeclarationNode exprInit:
                {
                    var mod = EmitAccessorPromise(exprInit.Promise) + EmitModifier(exprInit.AccessorModifier);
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

    private void EmitIndexerDeclaration(IndexerDeclarationNode indexerDecl)
    {
        var prefix = EmitAttributeLists(indexerDecl.Attributes) + EmitModifiers(indexerDecl.Modifiers);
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
            AppendLine($"{prefix}{type} this[{parameters}]{constraints} {{ {accessorBody} }}");
        }
        else
        {
            AppendLine($"{prefix}{type} this[{parameters}]{constraints};");
        }
    }

    private void EmitOperatorDeclaration(OperatorDeclarationNode opDecl)
    {
        var prefix = EmitAttributeLists(opDecl.Attributes) + EmitModifiers(opDecl.Modifiers);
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
            AppendLine($"{prefix}{returnType} operator {symbol}{typeParameters}({parameters}){constraints} {{");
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
            AppendLine($"{prefix}{returnType} operator {symbol}{typeParameters}({parameters}){constraints};");
        }
    }

    private void EmitCastOperatorDeclaration(CastOperatorDeclarationNode castOpDecl)
    {
        var prefix = EmitAttributeLists(castOpDecl.Attributes) + EmitModifiers(castOpDecl.Modifiers);
        var castKind = castOpDecl.CastKind is ImplicitCastCastOperatorKindNode
            ? "implicit" : "explicit";
        var targetType = EmitTypeReference(castOpDecl.TargetType);
        var parameters = EmitParameterList(castOpDecl.Parameters);

        if(castOpDecl.Body is CallableBlockBodyCallableBodyNode blockBody)
        {
            AppendLine($"{prefix}{castKind} operator {targetType}({parameters}) {{");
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
            AppendLine($"{prefix}{castKind} operator {targetType}({parameters});");
        }
    }
}