using System.Collections.Immutable;
using System.Text;
using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private string EmitInlineBlock(BlockNode block)
    {
        var printer = new MistPrettyPrinter(sourceText, inline: true);
        printer.EmitStatementBlock("{", block);
        return printer.sb.ToString();
    }

    private void EmitStatementBlock(string opening, BlockNode block)
    {
        AppendLine(opening);
        indentLevel++;

        foreach(var statement in block.Statements)
        {
            EmitStatement(statement);
        }

        indentLevel--;
        AppendLine("}");
    }

    private void EmitStatement(StatementNode stmt)
    {
        switch(stmt)
        {
            case VariableDeclarationStatementStatementNode varDeclStmt:
                EmitVariableDeclaration(varDeclStmt.VariableDeclaration);
                break;
            case ReturnStatementStatementNode returnStmt:
                EmitReturnStatement(returnStmt.ReturnStatement);
                break;
            case IfStatementStatementNode ifStmt:
                EmitIfStatement(ifStmt.IfStatement);
                break;
            case WhileStatementStatementNode whileStmt:
                EmitWhileStatement(whileStmt.WhileStatement);
                break;
            case ForStatementStatementNode forStmt:
                EmitForStatement(forStmt.ForStatement);
                break;
            case ForeachStatementStatementNode foreachStmt:
                EmitForeachStatement(foreachStmt.ForeachStatement);
                break;
            case BreakStatementStatementNode:
                AppendLine("break;");
                break;
            case ReadonlyBlockStatementStatementNode readonlyBlockStmt:
                EmitStatementBlock("readonly {", readonlyBlockStmt.ReadonlyBlock.Body);
                break;
            case BlockStatementStatementNode blockStmt:
                EmitStatementBlock("{", blockStmt.BlockStatement);
                break;
            case WithVarDeclarationStatementStatementNode withVarStmt:
                EmitWithVarDeclarationStatement(withVarStmt.WithVarDeclaration);
                break;
            case WithTypedDeclarationStatementStatementNode withTypedStmt:
                EmitWithTypedDeclarationStatement(withTypedStmt.WithTypedDeclaration);
                break;
            case WithDiscardDeclarationStatementStatementNode withDiscardStmt:
                EmitWithDiscardDeclarationStatement(withDiscardStmt.WithDiscardDeclaration);
                break;
            case WithPushStatementStatementNode withPushStmt:
                EmitWithPushStatement(withPushStmt.WithPushStatement);
                break;
            case WithVarBlockStatementStatementNode withVarBlockStmt:
                EmitWithVarBlockStatement(withVarBlockStmt.WithVarBlockStatement);
                break;
            case WithBlockStatementStatementNode withBlockStmt:
                EmitWithBlockStatement(withBlockStmt.WithBlockStatement);
                break;
            case UninitializedVariableStatementStatementNode uninitializedStmt:
                EmitUninitializedVariableDeclaration(uninitializedStmt.UninitializedVariable);
                break;
            case RefRebindStatementStatementNode rebind:
                AppendLine($"ref {rebind.RefRebind.Name.Identifier.Lexeme} = ref {EmitExpression(rebind.RefRebind.Source)};");
                break;
            case ExpressionStatementStatementNode exprStmt:
                var prefix = exprStmt.ExpressionStatement.Discard is null ? "" : "_ = ";
                AppendLine($"{prefix}{EmitExpression(exprStmt.ExpressionStatement.Expression)};");
                break;
            case ExchangeStatementStatementNode exchangeStmt:
                AppendLine($"{EmitVoidCoalescing(exchangeStmt.Exchange.Left)} {exchangeStmt.Exchange.Operator.Lexeme} {EmitVoidCoalescing(exchangeStmt.Exchange.Right)};");
                break;
            case TakeDeclarationStatementStatementNode takeStmt:
                AppendLine($"{EmitTakeDeclaration(takeStmt.TakeDeclaration)};");
                break;
            case LocalFunctionDeclarationStatementStatementNode localFunctionStmt:
                EmitLocalFunctionDeclaration(localFunctionStmt.LocalFunction);
                break;
        }
    }

    private void EmitLocalFunctionDeclaration(LocalFunctionDeclarationNode localFunction)
    {
        var modifiers = EmitModifiers(localFunction.Modifiers);
        var returnType = EmitTypeReference(localFunction.ReturnType);
        var name = localFunction.Name.Lexeme;
        var typeParams = EmitTypeParameterList(localFunction.TypeParams);
        var parameters = EmitParameterList(localFunction.Parameters);
        var constraints = EmitConstraintClauses(localFunction.Constraints);

        AppendLine($"{modifiers}{returnType} {name}{typeParams}({parameters}){constraints} {{");
        indentLevel++;

        foreach(var stmt in localFunction.Body.Statements)
        {
            EmitStatement(stmt);
        }

        indentLevel--;
        AppendLine("}");
    }

    private void EmitWithVarDeclarationStatement(WithVarDeclarationStatementNode withVarDecl)
    {
        var name = withVarDecl.Name.Lexeme;
        var init = EmitExpression(withVarDecl.Initializer);
        AppendLine($"with var {name} = {init};");
    }

    private void EmitWithTypedDeclarationStatement(WithTypedDeclarationStatementNode withTypedDecl)
    {
        var type = EmitTypeReference(withTypedDecl.Type);
        var name = withTypedDecl.Name.Lexeme;
        var init = EmitExpression(withTypedDecl.Initializer);
        AppendLine($"with {type} {name} = {init};");
    }

    private void EmitWithDiscardDeclarationStatement(WithDiscardDeclarationStatementNode withDiscardDecl)
    {
        var type = EmitTypeReference(withDiscardDecl.Type);
        var init = EmitExpression(withDiscardDecl.Initializer);
        AppendLine($"with {type} _ = {init};");
    }

    private void EmitWithPushStatement(WithPushStatementNode withPushStmt)
    {
        var value = EmitExpression(withPushStmt.Value);
        AppendLine($"with {value};");
    }

    private void EmitWithBlockStatement(WithBlockStatementNode withBlockStmt)
    {
        var expr = EmitExpression(withBlockStmt.Expression);
        EmitStatementBlock($"with ({expr}) {{", withBlockStmt.Body);
    }

    private void EmitWithVarBlockStatement(WithVarBlockStatementNode withVarBlockStmt)
    {
        var name = withVarBlockStmt.Name.Lexeme;
        var initializer = EmitExpression(withVarBlockStmt.Initializer);
        EmitStatementBlock($"with (var {name} = {initializer}) {{", withVarBlockStmt.Body);
    }

    private void EmitUninitializedVariableDeclaration(UninitializedVariableDeclarationNode declaration)
    {
        var ownership = EmitOwnershipSpecifier(declaration.OwnershipSpecifier);
        var type = EmitTypeReference(declaration.Type);
        AppendLine($"{ownership}{type} {declaration.Name.Lexeme};");
    }

    private string EmitWithClauses(ImmutableArray<WithClauseNode> withClauses)
    {
        if(withClauses.IsDefaultOrEmpty)
        {
            return "";
        }

        var sb = new StringBuilder();
        foreach(var clause in withClauses)
        {
            switch(clause)
            {
                case ProjectedCaptureClauseWithClauseNode projected:
                    _ = sb.Append($" with @discipline({projected.Parameter.Lexeme})");
                    break;
                case LiveCaptureClauseWithClauseNode live:
                    _ = sb.Append($" with readonly ref({live.Parameter.Lexeme})");
                    break;
                case ReceiverCaptureClauseWithClauseNode capture:
                    _ = sb.Append($" with {capture.CaptureKind.Lexeme}({capture.Parameter.Lexeme})");
                    break;
                case ThisTierWithClauseWithClauseNode tierClause:
                    _ = sb.Append(" with ");
                    _ = sb.Append(EmitOwnershipSpecifier(tierClause.Tier));
                    break;
                case ContextWithClauseWithClauseNode contextClause:
                    _ = sb.Append(" with ");
                    _ = sb.Append(EmitTypeReference(contextClause.Type));
                    _ = sb.Append(' ');
                    _ = sb.Append(contextClause.Name.Lexeme);
                    break;
            }
        }

        return sb.ToString();
    }

    private void EmitVariableDeclaration(VariableDeclarationStatementNode varDecl)
    {
        switch(varDecl)
        {
            case TypedVariableDeclarationVariableDeclarationStatementNode typed:
                {
                    var readonlyPrefix = typed.ReadonlyModifier is not null ? "readonly " : "";
                    var ownership = EmitOwnershipSpecifier(typed.OwnershipSpecifier);
                    var type = EmitTypeReference(typed.Type);
                    var name = typed.Name.Lexeme;
                    var init = EmitExpression(typed.Initializer);
                    AppendLine($"{readonlyPrefix}{ownership}{type} {name} = {init};");
                    break;
                }
            case InferredVariableDeclarationVariableDeclarationStatementNode inferred:
                {
                    var readonlyPrefix = inferred.ReadonlyModifier is not null ? "readonly " : "";
                    var ownership = EmitOwnershipSpecifier(inferred.OwnershipSpecifier);
                    var name = inferred.Name.Lexeme;
                    var init = EmitExpression(inferred.Initializer);
                    AppendLine($"{readonlyPrefix}{ownership}var {name} = {init};");
                    break;
                }
            case VarTupleDeconstructionVariableDeclarationStatementNode varTuple:
                {
                    var readonlyPrefix = varTuple.ReadonlyModifier is not null ? "readonly " : "";
                    var names = new List<string> { varTuple.FirstName.Lexeme };
                    foreach(var restName in varTuple.RestNames)
                    {
                        names.Add(restName.Lexeme);
                    }

                    var init = EmitExpression(varTuple.Initializer);
                    AppendLine($"{readonlyPrefix}var ({string.Join(", ", names)}) = {init};");
                    break;
                }
            case TypedTupleDeconstructionVariableDeclarationStatementNode typedTuple:
                {
                    var readonlyPrefix = typedTuple.ReadonlyModifier is not null ? "readonly " : "";
                    var parts = new List<string>();

                    string formatDeconstructionElement(TupleDeconstructionElementNode element)
                    {
                        var type = EmitTypeReference(element.Type);
                        return $"{type} {element.Name.Lexeme}";
                    }

                    parts.Add(formatDeconstructionElement(typedTuple.First));
                    parts.Add(formatDeconstructionElement(typedTuple.Rest));
                    foreach(var additional in typedTuple.TupleDeconstructionElements)
                    {
                        parts.Add(formatDeconstructionElement(additional));
                    }

                    var init = EmitExpression(typedTuple.Initializer);
                    AppendLine($"{readonlyPrefix}({string.Join(", ", parts)}) = {init};");
                    break;
                }
        }
    }

    private void EmitReturnStatement(ReturnStatementNode returnStmt)
    {
        if(returnStmt.Value is not null)
        {
            var refPrefix = returnStmt.RefKeyword is not null ? "ref " : "";
            AppendLine($"return {refPrefix}{EmitExpression(returnStmt.Value)};");
        }
        else
        {
            AppendLine("return;");
        }
    }

    private void EmitIfStatement(IfStatementNode ifStmt)
    {
        var condition = EmitExpression(ifStmt.Condition);
        AppendLine($"if ({condition}) {{");
        indentLevel++;

        foreach(var stmt in ifStmt.ThenBranch.Statements)
        {
            EmitStatement(stmt);
        }

        indentLevel--;

        if(ifStmt.ElseBranch is not null)
        {
            EmitElseClause(ifStmt.ElseBranch);
        }
        else
        {
            AppendLine("}");
        }
    }

    private void EmitElseClause(ElseClauseNode elseClause)
    {
        switch(elseClause)
        {
            case ElseIfElseClauseNode elseIf:
                {
                    var condition = EmitExpression(elseIf.ElseIf.Condition);
                    AppendLine($"}} else if ({condition}) {{");
                    indentLevel++;

                    foreach(var stmt in elseIf.ElseIf.ThenBranch.Statements)
                    {
                        EmitStatement(stmt);
                    }

                    indentLevel--;

                    if(elseIf.ElseIf.ElseBranch is not null)
                    {
                        EmitElseClause(elseIf.ElseIf.ElseBranch);
                    }
                    else
                    {
                        AppendLine("}");
                    }

                    break;
                }
            case ElseBlockElseClauseNode elseBlock:
                {
                    AppendLine("} else {");
                    indentLevel++;

                    foreach(var stmt in elseBlock.ElseBlock.Statements)
                    {
                        EmitStatement(stmt);
                    }

                    indentLevel--;
                    AppendLine("}");
                    break;
                }
        }
    }

    private void EmitWhileStatement(WhileStatementNode whileStmt)
    {
        var condition = EmitExpression(whileStmt.Condition);
        AppendLine($"while ({condition}) {{");
        indentLevel++;

        foreach(var stmt in whileStmt.Body.Statements)
        {
            EmitStatement(stmt);
        }

        indentLevel--;
        AppendLine("}");
    }

    private void EmitForStatement(ForStatementNode forStmt)
    {
        var init = EmitForInitializer(forStmt.Initializer);
        var condition = forStmt.Condition is not null ? EmitExpression(forStmt.Condition) : "";
        var iterator = forStmt.Iterator is not null ? EmitExpression(forStmt.Iterator) : "";

        AppendLine($"for ({init}; {condition}; {iterator}) {{");
        indentLevel++;

        foreach(var stmt in forStmt.Body.Statements)
        {
            EmitStatement(stmt);
        }

        indentLevel--;
        AppendLine("}");
    }

    private string EmitForInitializer(ForInitializerNode? initializer)
    {
        if(initializer is null)
        {
            return "";
        }

        switch(initializer)
        {
            case ForInitializerVariableDeclarationForInitializerNode varDecl:
                {
                    var type = EmitTypeReference(varDecl.VariableDeclaration);
                    var name = varDecl.Name.Lexeme;
                    var init = EmitExpression(varDecl.Initializer);
                    return $"{type} {name} = {init}";
                }
            case ForInitializerVarDeclarationForInitializerNode varDeclInit:
                {
                    var name = varDeclInit.Name.Lexeme;
                    var init = EmitExpression(varDeclInit.Initializer);
                    return $"var {name} = {init}";
                }
            case ForInitializerTypedTakeForInitializerNode typedTake:
                return $"{EmitTypeReference(typedTake.Type)} {typedTake.Name.Lexeme} := {EmitVoidCoalescing(typedTake.Source)}";
            case ForInitializerInferredTakeForInitializerNode inferredTake:
                return $"var {inferredTake.Name.Lexeme} := {EmitVoidCoalescing(inferredTake.Source)}";
            case ForInitializerExpressionForInitializerNode exprInit:
                return EmitExpression(exprInit.Expression);
            default:
                return "";
        }
    }

    private string EmitTakeDeclaration(TakeDeclarationStatementNode take)
    {
        return take switch
        {
            TypedTakeDeclarationTakeDeclarationStatementNode typed =>
                $"{(typed.ReadonlyModifier is null ? "" : "readonly ")}{EmitOwnershipSpecifier(typed.OwnershipSpecifier)}{EmitTypeReference(typed.Type)} {typed.Name.Lexeme} := {EmitVoidCoalescing(typed.Source)}",
            InferredTakeDeclarationTakeDeclarationStatementNode inferred =>
                $"{(inferred.ReadonlyModifier is null ? "" : "readonly ")}{EmitOwnershipSpecifier(inferred.OwnershipSpecifier)}var {inferred.Name.Lexeme} := {EmitVoidCoalescing(inferred.Source)}",
            _ => throw new InvalidOperationException($"Unknown TakeDeclarationStatementNode variant: {take.GetType().Name}"),
        };
    }

    private void EmitForeachStatement(ForeachStatementNode foreachStmt)
    {
        var typeRef = foreachStmt.GetTypeOrNull();
        var type = typeRef is not null ? EmitTypeReference(typeRef) : "var";
        var name = foreachStmt.GetName().Lexeme;
        var collection = EmitExpression(foreachStmt.GetCollection());

        AppendLine($"foreach ({type} {name} in {collection}) {{");
        indentLevel++;

        foreach(var stmt in foreachStmt.GetBody().Statements)
        {
            EmitStatement(stmt);
        }

        indentLevel--;
        AppendLine("}");
    }
}