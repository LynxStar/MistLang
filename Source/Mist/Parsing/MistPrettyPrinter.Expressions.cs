using System.Collections.Immutable;
using System.Text;
using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private string EmitExpression(ExpressionNode expr)
    {
        return expr switch
        {
            AssignmentFormExpressionNode assignmentForm => EmitAssignment(assignmentForm.Assignment),
            LambdaFormExpressionNode lambdaForm => EmitLambda(lambdaForm.Lambda),
            _ => throw new InvalidOperationException(
                $"Unknown ExpressionNode variant: {expr.GetType().Name}"),
        };
    }

    private string EmitLambda(LambdaExpressionNode lambda)
    {
        return lambda switch
        {
            ExpressionLambdaLambdaExpressionNode exprLambda =>
                $"{EmitLambdaModifiers(exprLambda.Modifiers)}{EmitLambdaParameterList(exprLambda.Params)} => {EmitExpression(exprLambda.Body)}",
            BlockLambdaLambdaExpressionNode blockLambda =>
                $"{EmitLambdaModifiers(blockLambda.Modifiers)}{EmitLambdaParameterList(blockLambda.Params)} => {EmitInlineBlock(blockLambda.Body)}",
            _ => throw new InvalidOperationException(
                $"Unknown LambdaExpressionNode variant: {lambda.GetType().Name}"),
        };
    }

    private static string EmitLambdaModifiers(ImmutableArray<LambdaModifierNode> modifiers)
    {
        if(modifiers.IsDefaultOrEmpty)
        {
            return "";
        }

        var parts = new List<string>();
        foreach(var modifier in modifiers)
        {
            parts.Add(modifier switch
            {
                StaticLambdaModifierLambdaModifierNode => "static",
                AsyncLambdaModifierLambdaModifierNode => "async",
                PureLambdaModifierLambdaModifierNode => "pure",
                LocalLambdaModifierLambdaModifierNode => "local",
                _ => "",
            });
        }

        return string.Join(" ", parts) + " ";
    }

    private string EmitLambdaParameterList(LambdaParameterListNode paramList)
    {
        return paramList switch
        {
            SingleImplicitParamLambdaParameterListNode singleParam => singleParam.Name.Lexeme,
            ParenthesizedLambdaParamsLambdaParameterListNode parenParams => EmitParenthesizedLambdaParams(parenParams),
            _ => throw new InvalidOperationException(
                $"Unknown LambdaParameterListNode variant: {paramList.GetType().Name}"),
        };
    }

    private string EmitParenthesizedLambdaParams(ParenthesizedLambdaParamsLambdaParameterListNode parenParams)
    {
        if(parenParams.Params is null)
        {
            return "()";
        }

        var parts = new List<string>
        {
            EmitLambdaParam(parenParams.Params.LambdaParam)
        };
        foreach(var param in parenParams.Params.LambdaParams)
        {
            parts.Add(EmitLambdaParam(param));
        }

        return $"({string.Join(", ", parts)})";
    }

    private string EmitLambdaParam(LambdaParamNode param)
    {
        return param switch
        {
            TypedLambdaParamLambdaParamNode typed => $"{EmitTypeReference(typed.Type)} {typed.Name.Lexeme}",
            UntypedLambdaParamLambdaParamNode untyped => untyped.Name.Lexeme,
            _ => throw new InvalidOperationException(
                $"Unknown LambdaParamNode variant: {param.GetType().Name}"),
        };
    }

    private string EmitAssignment(AssignmentNode assignment)
    {
        var target = EmitVoidCoalescing(assignment.Target);

        if(assignment.Group0 is { } group && group.Value is not null
            && !ReferenceEquals(GetAssignmentValueTarget(group.Value), assignment.Target))
        {
            var value = EmitExpression(group.Value);
            var op = string.IsNullOrEmpty(group.Operator.Lexeme) ? "=" : group.Operator.Lexeme;
            return $"{target} {op} {value}";
        }

        return target;
    }

    private static VoidCoalescingNode? GetAssignmentValueTarget(ExpressionNode value)
    {
        return value.AsAssignmentOrNull()?.Target;
    }

    private string EmitVoidCoalescing(VoidCoalescingNode voidCoalescing)
    {
        var left = EmitLogicalOr(voidCoalescing.Left);

        if(voidCoalescing.LogicalOrs.Length > 0)
        {
            var parts = new List<string> { left };
            foreach(var right in voidCoalescing.LogicalOrs)
            {
                parts.Add(EmitLogicalOr(right));
            }

            return string.Join(" ?? ", parts);
        }

        return left;
    }

    private string EmitLogicalOr(LogicalOrNode logicalOr)
    {
        var left = EmitLogicalAnd(logicalOr.Left);

        if(logicalOr.LogicalAnds.IsDefaultOrEmpty)
        {
            return left;
        }

        var parts = new List<string> { left };
        foreach(var right in logicalOr.LogicalAnds)
        {
            parts.Add(EmitLogicalAnd(right));
        }

        return string.Join(" || ", parts);
    }

    private string EmitLogicalAnd(LogicalAndNode logicalAnd)
    {
        var left = EmitEquality(logicalAnd.Left);

        if(logicalAnd.Equalitys.IsDefaultOrEmpty)
        {
            return left;
        }

        var parts = new List<string> { left };
        foreach(var right in logicalAnd.Equalitys)
        {
            parts.Add(EmitEquality(right));
        }

        return string.Join(" && ", parts);
    }

    private string EmitEquality(EqualityNode equality)
    {
        var result = EmitRelational(equality.Left);

        foreach(var group in equality.Group0)
        {
            var op = group.Operator.Lexeme;
            var right = EmitRelational(group.Right);
            result = $"{result} {op} {right}";
        }

        return result;
    }

    private string EmitRelational(RelationalNode relational)
    {
        switch(relational)
        {
            case RelationalComparisonRelationalNode cmp:
                {
                    var result = EmitBitwiseOr(cmp.Left);

                    foreach(var group in cmp.Group0)
                    {
                        var op = group.Operator.Lexeme;
                        var right = EmitBitwiseOr(group.Right);
                        result = $"{result} {op} {right}";
                    }

                    return result;
                }

            case IsExpressionRelationalNode isExpr:
                {
                    var scrutinee = EmitBitwiseOr(isExpr.Left);
                    var pattern = EmitPattern(isExpr.Pattern);
                    return $"{scrutinee} is {pattern}";
                }

            case AsExpressionRelationalNode asExpr:
                return $"{EmitBitwiseOr(asExpr.Left)} as {EmitTypeReference(asExpr.TargetType)}";

            default:
                return "";
        }
    }

    private string EmitAdditive(AdditiveNode additive)
    {
        var result = EmitMultiplicative(additive.Left);

        foreach(var group in additive.Group0)
        {
            var op = group.Operator.Lexeme;
            var right = EmitMultiplicative(group.Right);
            result = $"{result} {op} {right}";
        }

        return result;
    }

    private string EmitMultiplicative(MultiplicativeNode multiplicative)
    {
        var result = EmitRange(multiplicative.Left);

        foreach(var group in multiplicative.Group0)
        {
            var op = group.Operator.Lexeme;
            var right = EmitRange(group.Right);
            result = $"{result} {op} {right}";
        }

        return result;
    }

    private string EmitRange(RangeNode range)
    {
        switch(range)
        {
            case NonRangeRangeNode nonRange:
                return EmitUnary(nonRange.Operand);
            case RangeExpressionRangeNode rangeExpr:
                {
                    var start = rangeExpr.Start is not null ? EmitUnary(rangeExpr.Start) : string.Empty;
                    var end = rangeExpr.End is not null ? EmitUnary(rangeExpr.End) : string.Empty;
                    return $"{start}..{end}";
                }

            default:
                return string.Empty;
        }
    }

    private string EmitUnary(UnaryNode unary)
    {
        return unary switch
        {
            AsyncBlockExpressionUnaryNode asyncBlock => $"async {EmitInlineBlock(asyncBlock.Body)}",
            AsyncHintBlockExpressionUnaryNode hintedBlock => $"async {hintedBlock.Hint.Lexeme} {EmitInlineBlock(hintedBlock.Body)}",
            AsyncExpressionUnaryNode asyncExpr => $"async {EmitUnary(asyncExpr.Operand)}",
            AwaitExpressionUnaryNode awaitExpr => $"await {EmitUnary(awaitExpr.Operand)}",
            CastExpressionUnaryNode castExpr => $"({EmitTypeReference(castExpr.TargetType)}){EmitUnary(castExpr.Operand)}",
            BitwiseNotUnaryNode complemented => $"~{EmitUnary(complemented.Operand)}",
            LogicalNotUnaryNode logicalNot => $"!{EmitUnary(logicalNot.Operand)}",
            PrefixIncrementUnaryNode prefix => $"{prefix.Operator.Lexeme}{EmitUnary(prefix.Operand)}",
            NegateUnaryNode negate => EmitNegation(negate),
            // Mist source spells this without the parentheses the C# emitter adds, `^(k)`.
            FromEndExpressionUnaryNode fromEnd => $"^{EmitUnary(fromEnd.Operand)}",
            PostfixExpressionUnaryNode postfix => EmitPostfix(postfix.Primary),
            _ => "",
        };
    }

    private string EmitNegation(NegateUnaryNode negate)
    {
        var operand = EmitUnary(negate.Operand);
        return operand.StartsWith('-') ? $"- {operand}" : $"-{operand}";
    }

    private string EmitPostfix(PostfixNode postfix)
    {
        var result = EmitPrimary(postfix.Target);

        foreach(var suffix in postfix.Suffix)
        {
            result = EmitPostfixSuffix(result, suffix);
        }

        return result;
    }

    private string EmitPostfixSuffix(string target, PostfixSuffixNode suffix)
    {
        switch(suffix)
        {
            case MethodCallSuffixPostfixSuffixNode methodCall:
                {
                    var name = methodCall.Name.Lexeme;
                    var typeArgs = EmitTypeArgumentList(methodCall.TypeArgs);
                    var args = EmitArgumentList(methodCall.Arguments);
                    return $"{target}.{name}{typeArgs}({args})";
                }
            case GenericMethodGroupSuffixPostfixSuffixNode methodGroup:
                return $"{target}.{methodGroup.Name.Lexeme}{EmitTypeArgumentList(methodGroup.TypeArgs)}";
            case MemberAccessSuffixPostfixSuffixNode memberAccess:
                {
                    var name = memberAccess.Name.Lexeme;
                    return $"{target}.{name}";
                }
            case IndexSuffixPostfixSuffixNode indexSuffix:
                {
                    var index = EmitExpression(indexSuffix.Index);
                    if(!indexSuffix.More.IsDefaultOrEmpty)
                    {
                        index += ", " + string.Join(", ", indexSuffix.More.Select(argument => EmitExpression(argument.Expression)));
                    }

                    return $"{target}[{index}]";
                }
            case InvocationSuffixPostfixSuffixNode invocation:
                {
                    var args = EmitArgumentList(invocation.Arguments);
                    return $"{target}({args})";
                }
            case PropagationSuffixPostfixSuffixNode:
                return $"{target}!";
            case OptionalMemberAccessSuffixPostfixSuffixNode optional:
                return $"{target}?.{optional.Name.Lexeme}";
            case OptionalMethodCallSuffixPostfixSuffixNode optionalCall:
                return $"{target}?.{optionalCall.Name.Lexeme}{EmitTypeArgumentList(optionalCall.TypeArgs)}({EmitArgumentList(optionalCall.Arguments)})";
            case IncrementSuffixPostfixSuffixNode increment:
                return $"{target}{increment.Operator.Lexeme}";
            case SpreadSuffixPostfixSuffixNode:
                return $"{target}...";
            case SwitchExpressionSuffixPostfixSuffixNode switchExpr:
                {
                    var sb = new StringBuilder();
                    _ = sb.Append($"{target} switch {{");

                    if(switchExpr.Arms is not null)
                    {
                        void appendArm(StringBuilder builder, SwitchArmNode arm)
                        {
                            _ = builder.Append(' ');
                            _ = builder.Append(EmitPattern(arm.Pattern));
                            if(arm.Guard is not null)
                            {
                                _ = builder.Append($" when {EmitVoidCoalescing(arm.Guard.Condition)}");
                            }

                            _ = builder.Append($" => {EmitExpression(arm.Result)}");
                            _ = builder.Append(',');
                        }

                        appendArm(sb, switchExpr.Arms.SwitchArm);
                        foreach(var arm in switchExpr.Arms.SwitchArms)
                        {
                            appendArm(sb, arm);
                        }
                    }

                    _ = sb.Append(" }");
                    return sb.ToString();
                }
            default:
                return target;
        }
    }

    private string EmitPrimary(PrimaryNode primary)
    {
        switch(primary)
        {
            case IntegerLiteralExpressionPrimaryNode intLit:
                return intLit.IntegerLiteral.Lexeme;
            case HexLiteralExpressionPrimaryNode hexLit:
                return hexLit.HexLiteral.Lexeme;
            case BinaryLiteralExpressionPrimaryNode binLit:
                return binLit.BinaryLiteral.Lexeme;
            case FloatLiteralExpressionPrimaryNode floatLit:
                return floatLit.FloatLiteral.Lexeme;
            case StringLiteralExpressionPrimaryNode stringLit:
                return stringLit.StringLiteral.Lexeme;
            case RegexLiteralExpressionPrimaryNode regexLit:
                return regexLit.RegexLiteral.Lexeme;
            case InterpolatedStringExpressionPrimaryNode interpolated:
                return EmitInterpolatedString(interpolated.InterpolatedString);
            case CharLiteralExpressionPrimaryNode charLit:
                return charLit.CharLiteral.Lexeme;
            case TrueLiteralExpressionPrimaryNode:
                return "true";
            case FalseLiteralExpressionPrimaryNode:
                return "false";
            case ThisExpressionPrimaryNode:
                return "this";
            case ArrayCreationExpressionPrimaryNode arrayCreation:
                {
                    var type = EmitElementTypeRef(arrayCreation.Type);
                    var size = EmitExpression(arrayCreation.Size);
                    return $"new {type}[{size}]";
                }
            case StackallocExpressionPrimaryNode stackallocExpr:
                {
                    var type = EmitElementTypeRef(stackallocExpr.Type);
                    var size = EmitExpression(stackallocExpr.Size);
                    return $"stackalloc {type}[{size}]";
                }
            case PrimitiveObjectCreationExpressionPrimaryNode primitiveCreation:
                {
                    var initializer = primitiveCreation.Initializer is { } block ? $" {{ {EmitPropertyAssignmentList(block)} }}" : "";
                    return $"new {EmitPrimitiveType(primitiveCreation.Type)}({EmitArgumentList(primitiveCreation.Arguments)}){initializer}";
                }
            case ObjectCreationExpressionPrimaryNode objCreation:
                {
                    var type = ExtractQualifiedName(objCreation.Type);
                    var typeArgs = EmitTypeArgumentList(objCreation.TypeArgs) + EmitNestedTypeSuffix(objCreation.Nested);

                    var args = EmitArgumentList(objCreation.Arguments);
                    if(objCreation.Initializer is not null)
                    {
                        var assignments = EmitPropertyAssignmentList(objCreation.Initializer);
                        return $"new {type}{typeArgs}({args}) {{ {assignments} }}";
                    }

                    return $"new {type}{typeArgs}({args})";
                }
            case ObjectCreationExpressionNoArgsPrimaryNode objCreationNoArgs:
                {
                    var type = ExtractQualifiedName(objCreationNoArgs.Type);
                    var typeArgs = EmitTypeArgumentList(objCreationNoArgs.TypeArgs) + EmitNestedTypeSuffix(objCreationNoArgs.Nested);

                    var assignments = EmitPropertyAssignmentList(objCreationNoArgs.Initializer);
                    return $"new {type}{typeArgs} {{ {assignments} }}";
                }
            case TargetTypedNewExpressionPrimaryNode targetNew:
                {
                    var args = EmitArgumentList(targetNew.Arguments);
                    if(targetNew.Initializer is not null)
                    {
                        var assignments = EmitPropertyAssignmentList(targetNew.Initializer);
                        return $"new({args}) {{ {assignments} }}";
                    }

                    return $"new({args})";
                }
            case TargetTypedNewExpressionNoArgsPrimaryNode targetNewNoArgs:
                {
                    var assignments = EmitPropertyAssignmentList(targetNewNoArgs.Initializer);
                    return $"new {{ {assignments} }}";
                }
            case AnonymousTypeExpressionPrimaryNode anonType:
                {
                    var parts = new List<string>();

                    string formatAnonymousProperty(AnonymousPropertyNode prop)
                    {
                        return prop switch
                        {
                            ExplicitAnonymousPropertyAnonymousPropertyNode explicit_ =>
                                $"{explicit_.Name.Lexeme} = {EmitExpression(explicit_.Value)}",
                            ProjectedAnonymousPropertyAnonymousPropertyNode projected =>
                                EmitPostfix(projected.Projection),
                            _ => ""
                        };
                    }

                    parts.Add(formatAnonymousProperty(anonType.Properties.AnonymousProperty));
                    foreach(var additional in anonType.Properties.AnonymousPropertys)
                    {
                        parts.Add(formatAnonymousProperty(additional));
                    }

                    return $"new {{ {string.Join(", ", parts)} }}";
                }
            case ParenthesizedExpressionPrimaryNode paren:
                return $"({EmitExpression(paren.Inner)})";
            case TupleLiteralExpressionPrimaryNode tupleLit:
                {
                    var parts = new List<string>();

                    string formatTupleLiteralElement(TupleLiteralElementNode element)
                    {
                        return element switch
                        {
                            NamedTupleLiteralElementTupleLiteralElementNode named =>
                                $"{named.Name.Lexeme}: {EmitExpression(named.Value)}",
                            UnnamedTupleLiteralElementTupleLiteralElementNode unnamed =>
                                EmitExpression(unnamed.Value),
                            _ => ""
                        };
                    }

                    parts.Add(formatTupleLiteralElement(tupleLit.First));
                    parts.Add(formatTupleLiteralElement(tupleLit.Rest));
                    foreach(var additional in tupleLit.TupleLiteralElements)
                    {
                        parts.Add(formatTupleLiteralElement(additional));
                    }

                    return $"({string.Join(", ", parts)})";
                }
            case GenericInvocationExpressionPrimaryNode genInvoke:
                {
                    var name = genInvoke.Name.Lexeme;
                    var typeArgs = EmitTypeArgumentList(genInvoke.TypeArgs);
                    var args = EmitArgumentList(genInvoke.Arguments);
                    return $"{name}{typeArgs}({args})";
                }
            case GenericTypeMethodCallExpressionPrimaryNode constructedCall:
                return EmitConstructedReceiver(constructedCall.Type, constructedCall.TypeArgs, constructedCall.Nested)
                    + $".{constructedCall.Member.Lexeme}{EmitTypeArgumentList(constructedCall.MethodTypeArgs)}({EmitArgumentList(constructedCall.Arguments)})";
            case GenericTypeMemberAccessExpressionPrimaryNode constructedAccess:
                return EmitConstructedReceiver(constructedAccess.Type, constructedAccess.TypeArgs, constructedAccess.Nested)
                    + $".{constructedAccess.Member.Lexeme}";
            case GenericNameExpressionPrimaryNode genericName:
                return $"{genericName.Name.Lexeme}{EmitTypeArgumentList(genericName.TypeArgs)}";
            case IdentifierExpressionPrimaryNode ident:
                return ident.Name.Lexeme;
            case FieldKeywordExpressionPrimaryNode:
                return "field";
            case TypeLiteralExpressionPrimaryNode typeLiteral:
                return EmitTypeReference(typeLiteral.TypeRef);
            case DefaultExpressionPrimaryNode defaultExpr:
                return $"default({EmitTypeReference(defaultExpr.Type)})";
            case DefaultLiteralExpressionPrimaryNode:
                return "default";
            case ArrayLiteralExpressionPrimaryNode arrayLiteral:
                {
                    var elements = new List<string>();
                    foreach(var elem in arrayLiteral.GetElements())
                    {
                        elements.Add(EmitExpression(elem));
                    }

                    return $"[{string.Join(", ", elements)}]";
                }
            default:
                return "";
        }
    }

    private string EmitConstructedReceiver(QualifiedIdentifierNode outer, TypeArgumentListNode arguments, ImmutableArray<ConstructedTypeQualifierNode> nested)
    {
        return $"{ExtractQualifiedName(outer)}{EmitTypeArgumentList(arguments)}"
            + string.Concat(nested.Select(part => $".{ExtractQualifiedName(part.Name)}{EmitTypeArgumentList(part.TypeArgs)}"));
    }

    private string EmitInterpolatedString(InterpolatedStringNode interpolated)
    {
        var sb = new StringBuilder();
        _ = sb.Append("$\"");

        foreach(var part in interpolated.Parts)
        {
            switch(part)
            {
                case TextPartInterpolatedPartNode textPart:
                    _ = sb.Append(textPart.Text.Lexeme);
                    break;
                case ExpressionPartInterpolatedPartNode exprPart:
                    _ = sb.Append('{');
                    _ = sb.Append(EmitExpression(exprPart.Expression));
                    _ = sb.Append('}');
                    break;
            }
        }

        _ = sb.Append('"');
        return sb.ToString();
    }

    private string EmitPropertyAssignmentList(PropertyInitializerBlockNode block)
    {
        if(block.Assignments is null)
        {
            return "";
        }

        var parts = new List<string>
        {
            EmitSinglePropertyAssignment(block.Assignments.PropertyAssignment)
        };
        foreach(var assignment in block.Assignments.PropertyAssignments)
        {
            parts.Add(EmitSinglePropertyAssignment(assignment));
        }

        return string.Join(", ", parts);
    }

    private string EmitSinglePropertyAssignment(PropertyAssignmentNode assignment)
    {
        return assignment switch
        {
            NamedPropertyAssignmentPropertyAssignmentNode named => $"{named.Name.Lexeme} = {EmitExpression(named.Value)}",
            CollectionElementAssignmentPropertyAssignmentNode element => EmitExpression(element.Value),
            _ => ""
        };
    }
}