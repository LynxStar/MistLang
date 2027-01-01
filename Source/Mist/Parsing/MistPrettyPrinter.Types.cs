using System.Collections.Immutable;
using System.Text;
using Mist.Generated;
using Storm.Runtime;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private string EmitParameterList(ParameterListNode? paramList)
    {
        if(paramList is null)
        {
            return "";
        }

        var parameters = new List<string>
        {
            EmitParameter(paramList.Parameter)
        };

        foreach(var child in paramList.Children())
        {
            if(child is ParameterNode param && !ReferenceEquals(param, paramList.Parameter))
            {
                parameters.Add(EmitParameter(param));
            }
        }

        return string.Join(", ", parameters);
    }

    private string EmitParameter(ParameterNode param)
    {
        var prefix = EmitAttributeLists(param.Attributes);
        if(param.ParamsModifier is not null)
        {
            prefix += "params ";
        }

        if(param.Modifier is not null)
        {
            prefix += "readonly ";
        }

        if(param.RefModifier is not null)
        {
            prefix += "ref ";
        }

        prefix += param.OwnershipSpecifier switch
        {
            SlotBorrowSpecifierParameterOwnershipSpecifierNode => "borrowed ref ",
            WrittenOwnershipSpecifierParameterOwnershipSpecifierNode written => EmitOwnershipSpecifier(written.Specifier),
            _ => "",
        };
        var type = EmitTypeReference(param.Type);
        var name = param.Name.Lexeme;
        return $"{prefix}{type} {name}";
    }

    private static string EmitOwnershipSpecifier(OwnershipSpecifierNode? specifier)
    {
        return specifier switch
        {
            OwnedSpecifierOwnershipSpecifierNode => "owned ",
            FrozenSpecifierOwnershipSpecifierNode => "frozen ",
            ReadonlyRefSpecifierOwnershipSpecifierNode => "readonly ref ",
            BorrowedSpecifierOwnershipSpecifierNode => "borrowed ",
            RefSpecifierOwnershipSpecifierNode => "ref ",
            _ => ""
        };
    }

    private string EmitArgumentList(ArgumentListNode? argList)
    {
        if(argList is null)
        {
            return "";
        }

        var arguments = new List<string>
        {
            EmitArgument(argList.Argument)
        };

        foreach(var arg in argList.Arguments)
        {
            arguments.Add(EmitArgument(arg));
        }

        return string.Join(", ", arguments);
    }

    private string EmitArgument(ArgumentNode arg)
    {
        return arg switch
        {
            RefArgumentArgumentNode refArg => $"ref {EmitExpression(refArg.Expression)}",
            ValueArgumentArgumentNode valueArg => EmitExpression(valueArg.Expression),
            _ => EmitExpression(ArgumentListNodeExtensions.ExtractExpression(arg))
        };
    }

    private string EmitElementTypeRef(ElementTypeRefNode elementTypeRef)
    {
        return elementTypeRef switch
        {
            PrimitiveElementTypeRefElementTypeRefNode primitiveRef => PurePrefix(primitiveRef.Pure) + EmitPrimitiveType(primitiveRef.PrimitiveType),
            UnknownElementTypeRefElementTypeRefNode => "unknown",
            NamedElementTypeRefElementTypeRefNode namedRef => PurePrefix(namedRef.Pure) + ExtractQualifiedName(namedRef.Name)
                + EmitTypeArgumentList(namedRef.TypeArgs) + EmitNestedTypeSuffix(namedRef.Nested),
            FuncElementTypeRefElementTypeRefNode funcRef => PurePrefix(funcRef.Pure) + "func" + EmitTypeArgumentList(funcRef.TypeArgs),
            TupleElementTypeRefElementTypeRefNode tupleRef => EmitSingleTypeRef(tupleRef.Tuple),
            UnionElementTypeRefElementTypeRefNode unionRef => $"({EmitTypeReference(unionRef.Union)})",
            _ => "object"
        };
    }

    private string EmitTypeReference(TypeReferenceNode typeRef)
    {
        if(typeRef.SingleTypeRefs.Length > 0)
        {
            var parts = new List<string>
            {
                EmitSingleTypeRef(typeRef.First)
            };
            foreach(var constituent in typeRef.SingleTypeRefs)
            {
                parts.Add(EmitSingleTypeRef(constituent));
            }

            return string.Join(" | ", parts);
        }

        return EmitSingleTypeRef(typeRef.First);
    }

    private string EmitSingleTypeRef(SingleTypeRefNode singleTypeRef)
    {
        switch(singleTypeRef)
        {
            case PrimitiveSingleTypeRefSingleTypeRefNode primitiveRef:
                {
                    var keyword = PurePrefix(primitiveRef.Pure) + EmitPrimitiveType(primitiveRef.PrimitiveType);
                    return keyword + EmitTypeSuffixes(primitiveRef.ArrayRank, primitiveRef.Optional);
                }
            case VoidSingleTypeRefSingleTypeRefNode:
                return "void";
            case UnknownSingleTypeRefSingleTypeRefNode:
                return "unknown";
            case SpreadSingleTypeRefSingleTypeRefNode spreadRef:
                return $"{ExtractQualifiedName(spreadRef.Name)}...";
            case NestedGenericSingleTypeRefSingleTypeRefNode nestedRef:
                {
                    var name = $"{ExtractQualifiedName(nestedRef.Outer)}{EmitTypeArgumentList(nestedRef.OuterArgs)}.{ExtractQualifiedName(nestedRef.Nested)}";
                    var typeArgs = EmitTypeArgumentList(nestedRef.TypeArgs);
                    return $"{name}{typeArgs}{EmitNestedTypeSuffix(nestedRef.Continuation)}{EmitTypeSuffixes(nestedRef.ArrayRank, nestedRef.Optional)}";
                }
            case NamedSingleTypeRefSingleTypeRefNode namedRef:
                {
                    var name = PurePrefix(namedRef.Pure) + ExtractQualifiedName(namedRef.Name);
                    var typeArgs = EmitTypeArgumentList(namedRef.TypeArgs);
                    return $"{name}{typeArgs}{EmitTypeSuffixes(namedRef.ArrayRank, namedRef.Optional)}";
                }
            case ParenthesizedTypeRefSingleTypeRefNode parenRef:
                {
                    return $"({EmitTypeReference(parenRef.Inner)}){EmitTypeSuffixes(parenRef.ArrayRank, parenRef.Optional)}";
                }
            case TupleSingleTypeRefSingleTypeRefNode tupleRef:
                {
                    var parts = new List<string>();

                    string formatTupleElement(TupleTypeElementNode element)
                    {
                        var type = EmitTypeReference(element.Type);
                        return element.Name.HasValue ? $"{type} {element.Name.Value.Lexeme}" : type;
                    }

                    parts.Add(formatTupleElement(tupleRef.First));
                    parts.Add(formatTupleElement(tupleRef.Rest));
                    foreach(var additional in tupleRef.TupleTypeElements)
                    {
                        parts.Add(formatTupleElement(additional));
                    }

                    return $"({string.Join(", ", parts)})";
                }
            case FuncSingleTypeRefSingleTypeRefNode funcRef:
                {
                    var typeArgs = EmitTypeArgumentList(funcRef.TypeArgs);
                    return $"{PurePrefix(funcRef.Pure)}func{typeArgs}{EmitTypeSuffixes(funcRef.ArrayRank, funcRef.Optional)}";
                }
            default:
                return "object";
        }
    }

    private static string EmitTypeSuffixes(ArrayRankSuffixNode? rank, Token? optional)
    {
        var rankText = rank switch
        {
            SizedArrayRankArrayRankSuffixNode sizedRank => $"[{sizedRank.Size.Lexeme}]",
            not null => "[]",
            _ => string.Empty,
        };

        return optional is null ? rankText : rankText + "?";
    }

    private static string PurePrefix(Token? pure)
    {
        return pure is null ? string.Empty : "pure ";
    }

    private static string EmitPrimitiveType(PrimitiveTypeNode primitiveType)
    {
        return primitiveType switch
        {
            IntTypePrimitiveTypeNode => "int",
            UintTypePrimitiveTypeNode => "uint",
            LongTypePrimitiveTypeNode => "long",
            UlongTypePrimitiveTypeNode => "ulong",
            ShortTypePrimitiveTypeNode => "short",
            UshortTypePrimitiveTypeNode => "ushort",
            ByteTypePrimitiveTypeNode => "byte",
            SbyteTypePrimitiveTypeNode => "sbyte",
            FloatTypePrimitiveTypeNode => "float",
            DoubleTypePrimitiveTypeNode => "double",
            DecimalTypePrimitiveTypeNode => "decimal",
            BoolTypePrimitiveTypeNode => "bool",
            CharTypePrimitiveTypeNode => "char",
            StringTypePrimitiveTypeNode => "string",
            RegexTypePrimitiveTypeNode => "regex",
            _ => "object",
        };
    }

    private string EmitBaseList(BaseListNode baseList)
    {
        var parts = new List<string>
        {
            EmitBaseTypeRef(baseList.First)
        };
        foreach(var rest in baseList.BaseTypeRefs)
        {
            parts.Add(EmitBaseTypeRef(rest));
        }

        return string.Join(", ", parts);
    }

    private string EmitBaseTypeRef(BaseTypeRefNode baseTypeRef)
    {
        var spread = baseTypeRef.Spread is not null ? "..." : "";
        var name = ExtractQualifiedName(baseTypeRef.Name);
        if(baseTypeRef.Enclosing is { } enclosing)
        {
            name += EmitTypeArgumentList(enclosing.OuterArgs) + "." + ExtractQualifiedName(enclosing.Nested);
        }

        return name + EmitTypeArgumentList(baseTypeRef.TypeArgs) + EmitNestedTypeSuffix(baseTypeRef.Continuation) + spread;
    }

    private string EmitNestedTypeSuffix(ObjectCreationNestedNode? nested)
    {
        return nested is null
            ? ""
            : $".{ExtractQualifiedName(nested.Name)}{EmitTypeArgumentList(nested.TypeArgs)}{EmitNestedTypeSuffix(nested.Continuation)}";
    }

    private string EmitTypeParameterList(TypeParameterListNode? typeParams)
    {
        if(typeParams is null)
        {
            return "";
        }

        var parts = new List<string>
        {
            EmitTypeParameter(typeParams.TypeParameter)
        };
        foreach(var tp in typeParams.TypeParameters)
        {
            parts.Add(EmitTypeParameter(tp));
        }

        return $"<{string.Join(", ", parts)}>";
    }

    private string EmitTypeParameter(TypeParameterNode tp)
    {
        return tp switch
        {
            ParamsPackTypeParameterTypeParameterNode pack =>
                $"params {pack.Name.Lexeme}",
            ExplicitPackTypeParameterTypeParameterNode explicitPack =>
                $"{explicitPack.DomainName.Lexeme}{EmitArrayRankSuffix(explicitPack.ArrayRank)}:{explicitPack.Name.Lexeme}",
            DependentTypeParameterTypeParameterNode dep =>
                $"{dep.Name.Lexeme}:{EmitPrimitiveType(dep.ValueType)}",
            NamedConstraintDependentTypeParameterTypeParameterNode named =>
                $"{named.Name.Lexeme}:{ExtractQualifiedName(named.ConstraintName)}",
            RegularTypeParameterTypeParameterNode reg =>
                reg.Projection is null ? reg.Name.Lexeme : $"@discipline {reg.Name.Lexeme}",
            _ => tp.GetName().Lexeme,
        };
    }

    private static string EmitArrayRankSuffix(ArrayRankSuffixNode? rank)
    {
        return rank switch
        {
            SizedArrayRankArrayRankSuffixNode sized => $"[{sized.Size.Lexeme}]",
            UnsizedArrayRankArrayRankSuffixNode => "[]",
            _ => "",
        };
    }

    private string EmitTypeArgumentList(TypeArgumentListNode? typeArgs)
    {
        if(typeArgs is null)
        {
            return "";
        }

        var parts = new List<string>
        {
            EmitTypeArgument(typeArgs.TypeArgument)
        };
        foreach(var arg in typeArgs.TypeArguments)
        {
            parts.Add(EmitTypeArgument(arg));
        }

        return $"<{string.Join(", ", parts)}>";
    }

    private string EmitTypeArgument(TypeArgumentNode arg)
    {
        return arg switch
        {
            NegatedIntegerTypeArgumentTypeArgumentNode neg => $"-{neg.Literal.Lexeme}",
            IntegerLiteralTypeArgumentTypeArgumentNode intLit => intLit.Literal.Lexeme,
            HexLiteralTypeArgumentTypeArgumentNode hexLit => hexLit.Literal.Lexeme,
            BinaryLiteralTypeArgumentTypeArgumentNode binLit => binLit.Literal.Lexeme,
            TrueLiteralTypeArgumentTypeArgumentNode => "true",
            FalseLiteralTypeArgumentTypeArgumentNode => "false",
            CharLiteralTypeArgumentTypeArgumentNode charLit => charLit.Literal.Lexeme,
            BracketedPackTypeArgumentTypeArgumentNode bracketed => EmitBracketedPackTypeArgument(bracketed),
            QualifiedTypeArgumentTypeArgumentNode storage => string.Join(" | ", storage.SingleTypeRefs.Select(EmitSingleTypeRef)
                .Append(EmitAlternative(storage.First)).Concat(storage.StorageAlternatives.Select(part => part switch
                {
                    QualifiedStorageStorageAlternativeNode qualified => EmitAlternative(qualified.Qualified),
                    PlainStorageStorageAlternativeNode plain => EmitSingleTypeRef(plain.Plain),
                    _ => "",
                }))),
            TypeReferenceTypeArgumentTypeArgumentNode typeRef => EmitTypeReference(typeRef.Type),
            _ => "",
        };
    }

    private string EmitAlternative(QualifiedAlternativeNode alternative)
    {
        return EmitOwnershipSpecifier(alternative.Qualifier) + EmitSingleTypeRef(alternative.Referent);
    }

    private string EmitBracketedPackTypeArgument(BracketedPackTypeArgumentTypeArgumentNode bracketed)
    {
        if(bracketed.PackElements is null)
        {
            return "[]";
        }

        var parts = new List<string>
        {
            EmitTypeReference(bracketed.PackElements.TypeReference)
        };
        foreach(var tr in bracketed.PackElements.TypeReferences)
        {
            parts.Add(EmitTypeReference(tr));
        }

        return $"[{string.Join(", ", parts)}]";
    }

    private string ExtractQualifiedName(QualifiedIdentifierNode qualifiedId)
    {
        if(sourceText is not null)
        {
            var span = qualifiedId.Span;
            if(span.Length > 0 && span.Start + span.Length <= sourceText.Length)
            {
                return sourceText.Substring(span.Start, span.Length);
            }
        }

        // A hand-built AST has no source span to read.
        var first = qualifiedId.IDENTIFIER.Lexeme;
        if(string.IsNullOrEmpty(first))
        {
            return "";
        }

        if(qualifiedId.IDENTIFIERs.IsDefaultOrEmpty)
        {
            return first;
        }

        var sb = new StringBuilder(first);
        foreach(var token in qualifiedId.IDENTIFIERs)
        {
            if(!string.IsNullOrEmpty(token.Lexeme))
            {
                _ = sb.Append('.');
                _ = sb.Append(token.Lexeme);
            }
        }

        return sb.ToString();
    }

    private string EmitConstraintClauses(ImmutableArray<WhereClauseNode> constraints)
    {
        if(constraints.IsDefaultOrEmpty)
        {
            return "";
        }

        var sb = new StringBuilder();
        foreach(var clause in constraints)
        {
            switch(clause)
            {
                case GenericConstraintClauseWhereClauseNode generic:
                    _ = sb.Append(" where ");
                    _ = sb.Append(generic.Name.Lexeme);
                    _ = sb.Append(" : ");
                    _ = sb.Append(EmitConstraintList(generic.Constraints));
                    break;
                case EmptyStorageClauseWhereClauseNode storage:
                    _ = sb.Append($" where {storage.Field.Lexeme}[{storage.Index.Lexeme}] is void");
                    break;
                case AdhocRefinementConstraintWhereClauseNode refinement:
                    _ = sb.Append(" where ");
                    _ = sb.Append(refinement.Name.Lexeme);
                    _ = sb.Append(' ');
                    _ = sb.Append(EmitAndPattern(refinement.Predicate));
                    break;
            }
        }

        return sb.ToString();
    }

    private string EmitConstraintList(ConstraintListNode constraintList)
    {
        var parts = new List<string>
        {
            EmitConstraint(constraintList.Constraint)
        };
        foreach(var constraint in constraintList.Constraints)
        {
            parts.Add(EmitConstraint(constraint));
        }

        return string.Join(", ", parts);
    }

    private string EmitConstraint(ConstraintNode constraint)
    {
        switch(constraint)
        {
            case ClassConstraintConstraintNode:
                return "class";
            case StructConstraintConstraintNode:
                return "struct";
            case StampableConstraintConstraintNode:
                return "stampable";
            case ReadonlyConstraintConstraintNode:
                return "readonly";
            case MutableConstraintConstraintNode:
                return "mutable";
            case OwnedConstraintConstraintNode:
                return "owned";
            case LinearConstraintConstraintNode:
                return "linear";
            case AffineConstraintConstraintNode:
                return "affine";
            case RelevantConstraintConstraintNode:
                return "relevant";
            case DefaultConstraintConstraintNode:
                return "default";
            case ConstructorConstraintConstraintNode ctorConstraint:
                {
                    if(ctorConstraint.ParamTypes is null)
                    {
                        return "new()";
                    }

                    var paramTypes = new List<string>
                    {
                        EmitTypeReference(ctorConstraint.ParamTypes.TypeReference)
                    };
                    foreach(var typeRef in ctorConstraint.ParamTypes.TypeReferences)
                    {
                        paramTypes.Add(EmitTypeReference(typeRef));
                    }

                    return $"new({string.Join(", ", paramTypes)})";
                }
            case TypeConstraintConstraintNode typeConstraint:
                return EmitTypeReference(typeConstraint.Type);
            default:
                return "";
        }
    }
}