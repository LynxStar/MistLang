using System.Globalization;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Types;

/// <summary>
/// Exploration (MIST-4210). Turns a packed group into one private storage field and one bodiless property per
/// field; layout and its refusals are Stage 5's, in <c>PackedLayout</c>.
/// </summary>
internal static class PackedGroupBuilder
{
    public static void Resolve(PackedGroupDeclarationNode node, ConcreteType typeDef, BuilderContext context, ScopeResolver scopeResolver)
    {
        if(node.Word.Lexeme != "packed")
        {
            Report(context, node, $"'{node.Word.Lexeme}(...) {{ ... }}' is not a member; a group of fields that share storage is written 'packed(type) {{ ... }}'.");
            return;
        }

        if(typeDef is not StructType)
        {
            Report(context, node, $"A packed group belongs in a struct, and '{typeDef.Name}' is not one.");
            return;
        }

        var scope = new MemberScope(typeDef.Scope);
        var storageType = scopeResolver.ResolveWithFailure(node.Storage, scope);
        var index = typeDef.PackedGroups.Count;
        var storage = new Field($"__packed{typeDef.Name}{index}", storageType.Type, OwnershipKind.Unrestricted, new MemberModifiers { Accessibility = Accessibility.Private })
        {
            TypeIsFailed = storageType.IsFailed,
            DeclaringType = typeDef,
            DeclarationNode = node,
            Scope = scope,
        };
        var group = new PackedGroup(storage, node.Name?.Lexeme, node);
        typeDef.FieldsList.Add(storage);
        typeDef.PackedGroups.Add(group);

        foreach(var entryNode in node.Entries)
        {
            switch(entryNode)
            {
                case PackedGapPackedEntryNode gap:
                    if(gap.Word.Lexeme != "reserved")
                    {
                        Report(context, gap, $"'{gap.Word.Lexeme} {gap.Count.Lexeme};' is not a packed field; unused bits are written 'reserved {gap.Count.Lexeme};'.");
                    }

                    group.Entries.Add(new PackedEntry(group, null, null, Number(gap.Count.Lexeme), gap));
                    break;

                case PackedFieldPackedEntryNode field:
                    ResolveField(field, group, typeDef, context, scopeResolver);
                    break;
            }
        }

        if(group.Name is { } rawName)
        {
            MemberNameValidation.Validate(rawName, typeDef, node, context.Diagnostics);
            typeDef.PropertiesList.Add(new Property(rawName, storageType.Type, new MemberModifiers { Accessibility = Accessibility.Public })
            {
                Scope = scope,
                DeclaringType = typeDef,
                DeclarationNode = node,
                TypeIsFailed = storageType.IsFailed,
                PackedRaw = group,
                Getter = new PropertyAccessor { HasNativeBody = true },
            });

            var absent = scopeResolver.LookupWellKnown(WellKnownTypes.Void);
            var optional = scopeResolver.Interner.GetOrCreateUnionType([typeDef, absent]);
            typeDef.MethodsList.Add(new Method($"From{rawName}", optional, [new Parameter("number", storageType.Type)], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
            {
                DeclaringType = typeDef,
                Scope = new MethodScope(typeDef.Scope),
                PackedSource = group,
            });
        }
    }

    private static void ResolveField(PackedFieldPackedEntryNode node, PackedGroup group, ConcreteType typeDef, BuilderContext context, ScopeResolver scopeResolver)
    {
        var name = node.Name.Lexeme;
        var scope = new MemberScope(typeDef.Scope);
        var resolution = scopeResolver.ResolveWithFailure(node.Type, scope);
        var modifiers = ModifierBuilder.ForMember(node, context.Diagnostics, typeDef);
        MemberNameValidation.Validate(name, typeDef, node, context.Diagnostics);

        if(node.Place is { } place && place.Word.Lexeme != "at")
        {
            Report(context, place, $"'{place.Word.Lexeme} {place.Bit.Lexeme}' is not a position; the lowest bit of a packed field is written 'at {place.Bit.Lexeme}'.");
        }

        if(modifiers.IsStatic)
        {
            Report(context, node, $"Packed field '{name}' cannot be static: a packed group is part of each value.");
        }

        if(node.Initializer is not null)
        {
            Report(context, node, $"Packed field '{name}' has an initializer, which the exploration does not build. All bits clear is the default of a packed group.");
        }

        var entry = new PackedEntry(group, node.Width is { } width ? Number(width.Bits.Lexeme) : null, node.Place is { } at ? Number(at.Bit.Lexeme) : null, 0, node);
        var property = new Property(name, resolution.Type, modifiers)
        {
            Scope = scope,
            DeclaringType = typeDef,
            DeclarationNode = node,
            TypeIsFailed = resolution.IsFailed,
            Packed = entry,
            Getter = new PropertyAccessor { HasNativeBody = true },
            Setter = new PropertyAccessor { HasNativeBody = true },
        };
        entry.Property = property;
        group.Entries.Add(entry);
        typeDef.PropertiesList.Add(property);
    }

    private static int Number(string lexeme)
    {
        return int.TryParse(lexeme.Replace("_", "", StringComparison.Ordinal), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;
    }

    private static void Report(BuilderContext context, Storm.Runtime.SyntaxNode node, string text)
    {
        context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.PackedGroup, node, null, new TextValue(text));
    }
}
