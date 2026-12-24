using System.Globalization;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

/// <summary>
/// Turns a <c>packed(T) { ... }</c> member into one hidden storage field and one property for each packed field.
/// Only the two words are judged here, since the grammar reads them as names; where the fields sit and what a group
/// may hold is Stage 5's to say, from <c>PackedLayout</c>. The storage is named by <see cref="Mark"/>, a letter no
/// source name holds, and by its owner's whole name, since a derived struct holds its base's storage beside its own.
/// </summary>
internal static class PackedGroupBuilder
{
    public const string Word = "packed";

    public const string GapWord = "reserved";

    public const string Mark = "ǀ";

    public static void Resolve(PackedGroupDeclarationNode node, ConcreteType typeDef, BuilderContext context, ScopeResolver scopeResolver)
    {
        if(node.Word.Lexeme != Word)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.NotAPackedGroup, node, null, new NameValue(node.Word.Lexeme));
            return;
        }

        var scope = new MemberScope(typeDef.Scope);
        var resolution = scopeResolver.ResolveWithFailure(node.Storage, scope);
        var storage = new Field(StorageName(typeDef, typeDef.PackedGroups.Count), resolution.Type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            TypeIsFailed = resolution.IsFailed,
            DeclaringType = typeDef,
            DeclarationNode = node,
            Scope = scope,
        };
        var group = new PackedGroup(storage, node, node.Storage);
        typeDef.FieldsList.Add(storage);
        typeDef.PackedGroups.Add(group);

        foreach(var entry in node.Entries)
        {
            switch(entry)
            {
                case PackedGapPackedEntryNode gap when gap.Word.Lexeme != GapWord:
                    context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.NotReservedBits, gap, null, new NameValue(gap.Word.Lexeme), new TextValue(gap.Count.Lexeme));
                    break;

                case PackedGapPackedEntryNode gap:
                    _ = group.Reserve(Number(gap.Count.Lexeme), gap);
                    break;

                case PackedFieldPackedEntryNode field:
                    ResolveField(field, group, typeDef, context, scopeResolver);
                    break;
            }
        }
    }

    public static string StorageName(ConcreteType owner, int index)
    {
        var path = string.Concat(owner.FullyQualifiedName.Select(character => character == '_' || char.IsAsciiLetterOrDigit(character)
            ? character.ToString()
            : Mark + ((int)character).ToString("X4", CultureInfo.InvariantCulture)));
        return $"{Mark}packed{index.ToString(CultureInfo.InvariantCulture)}{Mark}{path}";
    }

    private static void ResolveField(PackedFieldPackedEntryNode node, PackedGroup group, ConcreteType typeDef, BuilderContext context, ScopeResolver scopeResolver)
    {
        var name = node.Name.Lexeme;
        var scope = new MemberScope(typeDef.Scope);
        var resolution = scopeResolver.ResolveWithFailure(node.Type, scope);
        var written = ModifierBuilder.ForMember(node, context.Diagnostics, typeDef);
        MemberNameValidation.Validate(name, typeDef.Name, node, context.Diagnostics);

        var property = new Property(name, resolution.Type, new MemberModifiers { Accessibility = written.Accessibility })
        {
            Scope = scope,
            DeclaringType = typeDef,
            DeclarationNode = node,
            TypeIsFailed = resolution.IsFailed,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
            Initializer = node.Initializer is { } initializer ? new UnresolvedExpression(initializer) : null,
        };
        var entry = group.Add(property, node.Width is { } width ? Number(width.Bits.Lexeme) : null, node);
        entry.Refused.AddRange(node.Modifiers.IsDefault ? [] : node.Modifiers.Select(Spelling).OfType<string>());
        if(node.OwnershipSpecifier is { } ownership)
        {
            entry.Refused.Add(Spelled(ownership, "SpecifierOwnershipSpecifierNode") is "readonlyref" ? "readonly ref" : Spelled(ownership, "SpecifierOwnershipSpecifierNode"));
        }

        typeDef.PropertiesList.Add(property);
    }

    private static string? Spelling(ModifierNode modifier)
    {
        return modifier is PublicModifierModifierNode or PrivateModifierModifierNode or ProtectedModifierModifierNode or InternalModifierModifierNode
            ? null
            : Spelled(modifier, "ModifierModifierNode");
    }

    private static string Spelled(Storm.Runtime.SyntaxNode node, string suffix)
    {
        var name = node.GetType().Name;
        return (name.EndsWith(suffix, StringComparison.Ordinal) ? name[..^suffix.Length] : name).ToLowerInvariant();
    }

    private static int Number(string lexeme)
    {
        return int.TryParse(lexeme.Replace("_", "", StringComparison.Ordinal), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;
    }
}