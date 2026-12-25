using System.Collections.Immutable;
using Mist.Generated;

namespace Mist.Parsing;

public sealed partial class MistPrettyPrinter
{
    private void EmitCompilationUnit(CompilationUnitNode cu)
    {
        foreach(var usingDecl in cu.Usings)
        {
            EmitUsingDeclaration(usingDecl);
        }

        if(cu.Usings.Length > 0 && cu.Items.Length > 0)
        {
            AppendLine();
        }

        foreach(var item in cu.Items)
        {
            switch(item)
            {
                case NamespaceItemTopLevelItemNode nsItem:
                    EmitNamespaceDeclaration(nsItem.NamespaceDeclaration);
                    break;
                case TypeItemTopLevelItemNode typeItem:
                    EmitTypeDeclaration(typeItem.TypeDeclaration);
                    break;
                case ExtensionItemTopLevelItemNode extensionItem:
                    EmitExtensionBlockDeclaration(extensionItem.ExtensionDeclaration);
                    break;
                case WithItemTopLevelItemNode withItem:
                    EmitWithDeclaration(withItem.WithDeclaration);
                    break;
                case UsingItemTopLevelItemNode usingItem:
                    EmitUsingDeclaration(usingItem.UsingDeclaration);
                    break;
                case StatementItemTopLevelItemNode stmtItem:
                    EmitStatement(stmtItem.Statement);
                    break;
            }
        }
    }

    private void EmitUsingDeclaration(UsingDeclarationNode usingDecl)
    {
        var name = ExtractQualifiedName(usingDecl.Name);
        AppendLine($"using {name};");
    }

    private void EmitNamespaceDeclaration(NamespaceDeclarationNode ns)
    {
        switch(ns)
        {
            case FileScopedNamespaceNamespaceDeclarationNode fileScopedNs:
                {
                    var name = ExtractQualifiedName(fileScopedNs.Name);
                    AppendLine($"namespace {name};");
                    AppendLine();

                    foreach(var bodyItem in fileScopedNs.Body)
                    {
                        EmitNamespaceBodyItem(bodyItem);
                    }

                    break;
                }
            case BlockNamespaceNamespaceDeclarationNode blockNs:
                {
                    var name = ExtractQualifiedName(blockNs.Name);
                    AppendLine($"namespace {name} {{");
                    indentLevel++;

                    foreach(var bodyItem in blockNs.Body)
                    {
                        EmitNamespaceBodyItem(bodyItem);
                    }

                    indentLevel--;
                    AppendLine("}");
                    break;
                }
        }
    }

    private void EmitNamespaceBodyItem(NamespaceBodyItemNode bodyItem)
    {
        switch(bodyItem)
        {
            case NamespaceTypeItemNamespaceBodyItemNode typeItem:
                EmitTypeDeclaration(typeItem.TypeDeclaration);
                break;
            case NamespaceExtensionItemNamespaceBodyItemNode extensionItem:
                EmitExtensionBlockDeclaration(extensionItem.ExtensionDeclaration);
                break;
            case NamespaceNamespaceItemNamespaceBodyItemNode nsItem:
                EmitNamespaceDeclaration(nsItem.NamespaceDeclaration);
                break;
            case MisplacedFileScopeNamespaceBodyItemNode misplaced:
                AppendLine($"namespace {ExtractQualifiedName(misplaced.Header.Name)};");
                break;
        }
    }

    private void EmitWithDeclaration(WithDeclarationNode declaration)
    {
        var type = declaration.TypeName.Lexeme;
        var abstractType = declaration.AbstractName.Lexeme + EmitTypeArgumentList(declaration.AbstractTypeArgs);
        AppendLine($"with {type} : {abstractType} {{");
        indentLevel++;

        foreach(var mapping in declaration.Mappings)
        {
            AppendLine($"{mapping.SourceName.Lexeme} as {mapping.TargetName.Lexeme};");
        }

        indentLevel--;
        AppendLine("}");
    }

    private void EmitTypeAliasDeclaration(TypeAliasDeclarationNode aliasDecl)
    {
        var modifiers = EmitModifiers(aliasDecl.Modifiers);
        var name = aliasDecl.Name.Lexeme;
        var typeParams = EmitTypeParameterList(aliasDecl.TypeParams);
        var typeExpr = EmitRefinableTypeExpression(aliasDecl.Type);
        var constraints = EmitConstraintClauses(aliasDecl.Constraints);
        AppendLine($"{modifiers}type {name}{typeParams} = {typeExpr}{constraints};");
    }

    private string EmitRefinableTypeExpression(RefinableTypeExpressionNode node)
    {
        if(node.RefinableSingleTypeExprs.Length > 0)
        {
            var parts = new List<string>
            {
                EmitRefinableSingle(node.First)
            };
            foreach(var constituent in node.RefinableSingleTypeExprs)
            {
                parts.Add(EmitRefinableSingle(constituent));
            }

            return string.Join(" | ", parts);
        }

        return EmitRefinableSingle(node.First);
    }

    private string EmitRefinableSingle(RefinableSingleTypeExprNode expr)
    {
        var type = EmitSingleTypeRef(expr.Type);
        if(expr.Refinement is null)
        {
            return type;
        }

        var predicate = EmitRefinementPredicate(expr.Refinement);
        return $"{type} {predicate}";
    }

    private void EmitNewtypeDeclaration(NewtypeDeclarationNode newtypeDecl)
    {
        var modifiers = EmitModifiers(newtypeDecl.Modifiers);
        var name = newtypeDecl.Name.Lexeme;
        var typeParams = EmitTypeParameterList(newtypeDecl.TypeParams);
        var sourceType = EmitTypeReference(newtypeDecl.SourceType);
        AppendLine($"{modifiers}type {name}{typeParams} = new {sourceType};");
    }

    private void EmitTypeDeclaration(TypeDeclarationNode typeDecl)
    {
        switch(typeDecl)
        {
            case BodyTypeTypeDeclarationNode bodyType:
                EmitTypeBodyDeclaration(bodyType.TypeBody);
                break;
            case EnumTypeTypeDeclarationNode enumType:
                EmitEnumDeclaration(enumType.EnumDeclaration);
                break;
            case NewtypeTypeTypeDeclarationNode newtypeType:
                EmitNewtypeDeclaration(newtypeType.NewtypeDeclaration);
                break;
            case TypeAliasTypeTypeDeclarationNode typeAliasType:
                EmitTypeAliasDeclaration(typeAliasType.TypeAliasDeclaration);
                break;
        }
    }

    private void EmitTypeBodyDeclaration(TypeBodyDeclarationNode typeBody)
    {
        var prefix = EmitAttributeLists(typeBody.Attributes) + EmitModifiers(typeBody.Modifiers);
        var keyword = typeBody.Keyword switch
        {
            ClassKeywordTypeKeywordNode => "class",
            StructKeywordTypeKeywordNode => "struct",
            AbstractKeywordTypeKeywordNode => "abstract",
            _ => throw new InvalidOperationException($"Unknown type keyword: {typeBody.Keyword.GetType().Name}"),
        };
        var name = typeBody.Name.Lexeme;
        var typeParams = EmitTypeParameterList(typeBody.TypeParams);
        var baseClause = "";
        if(typeBody.BaseList is not null)
        {
            baseClause = $" : {EmitBaseList(typeBody.BaseList)}";
        }

        var constraints = EmitConstraintClauses(typeBody.Constraints);
        AppendLine($"{prefix}{(typeBody.Projection is null ? "" : "@discipline ")}{(typeBody.Packed is { } packed ? EmitPackedSpecifier(packed) + " " : "")}{keyword} {name}{typeParams}{baseClause}{constraints} {{");
        indentLevel++;

        EmitMembers(typeBody.Members);

        indentLevel--;
        AppendLine("}");
    }

    private void EmitMembers(ImmutableArray<MemberDeclarationNode> members)
    {
        for(var i = 0; i < members.Length; i++)
        {
            if(i > 0)
            {
                AppendLine();
            }

            EmitMemberDeclaration(members[i]);
        }
    }

    private void EmitMemberDeclaration(MemberDeclarationNode memberDecl)
    {
        switch(memberDecl)
        {
            case PackedGroupMemberMemberDeclarationNode group:
                AppendLine(EmitPackedSpecifier(group.PackedGroup.Packed) + " {");
                indentLevel++;
                EmitMembers(group.PackedGroup.Members);
                indentLevel--;
                AppendLine("}");
                break;
            case PackedSkipMemberMemberDeclarationNode skip:
                AppendLine($"_ : {EmitExpression(skip.PackedSkip.Count)};");
                break;
            case FieldMemberMemberDeclarationNode fieldMember:
                EmitFieldDeclaration(fieldMember.Field);
                break;
            case ConstructorMemberMemberDeclarationNode ctorMember:
                EmitConstructorDeclaration(ctorMember.Constructor);
                break;
            case MethodMemberMemberDeclarationNode methodMember:
                EmitMethodDeclaration(methodMember.Method);
                break;
            case PropertyMemberMemberDeclarationNode propertyMember:
                EmitPropertyDeclaration(propertyMember.Property);
                break;
            case IndexerMemberMemberDeclarationNode indexerMember:
                EmitIndexerDeclaration(indexerMember.Indexer);
                break;
            case OperatorMemberMemberDeclarationNode operatorMember:
                EmitOperatorDeclaration(operatorMember.Operator);
                break;
            case CastOperatorMemberMemberDeclarationNode castOpMember:
                EmitCastOperatorDeclaration(castOpMember.CastOperator);
                break;
            case DefaultBlockMemberMemberDeclarationNode defaultBlockMember:
                EmitDefaultBlockDeclaration(defaultBlockMember.DefaultBlock);
                break;
            case NestedBodyTypeMemberMemberDeclarationNode nestedBodyMember:
                EmitTypeBodyDeclaration(nestedBodyMember.NestedBody);
                break;
            case NestedEnumMemberMemberDeclarationNode nestedEnumMember:
                EmitEnumDeclaration(nestedEnumMember.NestedEnum);
                break;
            case NestedNewtypeMemberMemberDeclarationNode nestedNewtypeMember:
                EmitNewtypeDeclaration(nestedNewtypeMember.NestedNewtype);
                break;
            case NestedTypeAliasMemberMemberDeclarationNode nestedTypeAliasMember:
                EmitTypeAliasDeclaration(nestedTypeAliasMember.NestedTypeAlias);
                break;
            case AssociatedTypeMemberMemberDeclarationNode associatedTypeMember:
                EmitAssociatedTypeSlotDeclaration(associatedTypeMember.AssociatedType);
                break;
        }
    }

    private void EmitDefaultBlockDeclaration(DefaultBlockDeclarationNode defaultBlock)
    {
        if(defaultBlock.Entries.IsEmpty)
        {
            AppendLine("default { }");
            return;
        }

        AppendLine("default {");
        indentLevel++;

        foreach(var entry in defaultBlock.Entries)
        {
            switch(entry)
            {
                case DefaultFieldOverrideDefaultFieldInitializerNode fieldOverride:
                    {
                        var fieldName = fieldOverride.FieldName.Lexeme;
                        var value = EmitExpression(fieldOverride.Value);
                        AppendLine($"{fieldName} = {value}");
                        break;
                    }
                case DefaultTypeBindingDefaultFieldInitializerNode typeBinding:
                    {
                        var fieldName = typeBinding.FieldName.Lexeme;
                        var typeName = EmitTypeReference(typeBinding.TypeName);

                        if(typeBinding.NestedEntries.IsDefaultOrEmpty)
                        {
                            AppendLine($"{fieldName}: {typeName}");
                        }
                        else
                        {
                            var overrides = new List<string>();
                            foreach(var nested in typeBinding.NestedEntries)
                            {
                                var nestedFieldName = nested.FieldName.Lexeme;
                                var nestedValue = EmitExpression(nested.Value);
                                overrides.Add($"{nestedFieldName} = {nestedValue}");
                            }

                            AppendLine($"{fieldName}: {typeName} {{ {string.Join(" ", overrides)} }}");
                        }

                        break;
                    }
            }
        }

        indentLevel--;
        AppendLine("}");
    }

    private void EmitAssociatedTypeSlotDeclaration(AssociatedTypeSlotDeclarationNode slotDecl)
    {
        var modifiers = EmitModifiers(slotDecl.Modifiers);
        var name = slotDecl.Name.Lexeme;
        var typeParams = EmitTypeParameterList(slotDecl.TypeParams);

        if(slotDecl.Group0 is { } group && group.Constraints is not null)
        {
            var constraints = EmitConstraintList(group.Constraints);
            var whereClauses = EmitConstraintClauses(group.SlotWhereConstraints);
            AppendLine($"{modifiers}type {name}{typeParams} : {constraints}{whereClauses};");
        }
        else
        {
            AppendLine($"{modifiers}type {name}{typeParams};");
        }
    }

    private void EmitEnumDeclaration(EnumDeclarationNode enumDecl)
    {
        var prefix = EmitAttributeLists(enumDecl.Attributes) + EmitModifiers(enumDecl.Modifiers) + (enumDecl.Packed is { } packed ? EmitPackedSpecifier(packed) + " " : "");
        var name = enumDecl.Name.Lexeme;

        var typeAnnotation = "";
        if(enumDecl.TypeAnnotation is not null)
        {
            typeAnnotation = $" : {EmitTypeReference(enumDecl.TypeAnnotation)}";
        }

        if(enumDecl.Members is null)
        {
            AppendLine($"{prefix}enum {name}{typeAnnotation} {{");
            AppendLine("}");
            return;
        }

        AppendLine($"{prefix}enum {name}{typeAnnotation} {{");
        indentLevel++;

        EmitEnumMemberList(enumDecl.Members);

        indentLevel--;
        AppendLine("}");
    }

    private void EmitEnumMemberList(EnumMemberListNode memberList)
    {
        var members = new List<EnumMemberNode> { memberList.EnumMember };
        foreach(var member in memberList.EnumMembers)
        {
            members.Add(member);
        }

        var hasTrailingComma = memberList.COMMA.HasValue;

        for(var i = 0; i < members.Count; i++)
        {
            var member = members[i];
            var memberText = EmitEnumMember(member);

            var isLast = i == members.Count - 1;
            if(!isLast)
            {
                AppendLine($"{memberText},");
            }
            else if(hasTrailingComma)
            {
                AppendLine($"{memberText},");
            }
            else
            {
                AppendLine(memberText);
            }
        }
    }

    private string EmitEnumMember(EnumMemberNode member)
    {
        var prefix = member.IsDefault is not null ? "default " : "";
        var name = member.Name.Lexeme;

        if(member.Count is not null)
        {
            return $"{prefix}{name} : {EmitExpression(member.Count)}";
        }

        if(member.Value is not null)
        {
            return $"{prefix}{name} = {EmitExpression(member.Value)}";
        }

        return $"{prefix}{name}";
    }

    private void EmitExtensionBlockDeclaration(ExtensionBlockDeclarationNode extDecl)
    {
        var typeParams = EmitTypeParameterList(extDecl.TypeParams);
        var receiverType = EmitTypeReference(extDecl.ReceiverType);
        var receiverName = extDecl.ReceiverName.Lexeme;

        // The grammar puts type parameters before the `extension` keyword.
        var prefix = typeParams.Length > 0 ? $"{typeParams} " : "";
        AppendLine($"{prefix}extension({receiverType} {receiverName}) {{");
        indentLevel++;

        for(var i = 0; i < extDecl.Members.Length; i++)
        {
            if(i > 0)
            {
                AppendLine();
            }

            EmitExtensionMemberDeclaration(extDecl.Members[i]);
        }

        indentLevel--;
        AppendLine("}");
    }

    private void EmitExtensionMemberDeclaration(ExtensionMemberDeclarationNode member)
    {
        switch(member)
        {
            case ExtensionMethodMemberExtensionMemberDeclarationNode methodMember:
                EmitMethodDeclaration(methodMember.Method);
                break;
            case ExtensionPropertyMemberExtensionMemberDeclarationNode propertyMember:
                EmitPropertyDeclaration(propertyMember.Property);
                break;
        }
    }

    private static string EmitModifiers(ImmutableArray<ModifierNode> modifiers)
    {
        return modifiers.IsDefaultOrEmpty ? "" : string.Concat(modifiers.Select(EmitModifier));
    }

    private static string EmitModifier(ModifierNode? modifier)
    {
        return modifier switch
        {
            PublicModifierModifierNode => "public ",
            PrivateModifierModifierNode => "private ",
            ProtectedModifierModifierNode => "protected ",
            InternalModifierModifierNode => "internal ",
            SealedModifierModifierNode => "sealed ",
            StaticModifierModifierNode => "static ",
            IntrinsicModifierModifierNode => "intrinsic ",
            ReadonlyModifierModifierNode => "readonly ",
            PureModifierModifierNode => "pure ",
            LocalModifierModifierNode => "local ",
            StampableModifierModifierNode => "stampable ",
            OwnedModifierModifierNode => "owned ",
            AffineModifierModifierNode => "affine ",
            LinearModifierModifierNode => "linear ",
            RelevantModifierModifierNode => "relevant ",
            AsyncModifierModifierNode => "async ",
            RefModifierModifierNode => "ref ",
            _ => "",
        };
    }
}