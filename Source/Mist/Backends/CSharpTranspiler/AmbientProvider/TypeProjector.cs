using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class TypeProjector
{

    private static string isReadOnlyAttribute = "System.Runtime.CompilerServices.IsReadOnlyAttribute";
    private static string isByRefLikeAttribute = "System.Runtime.CompilerServices.IsByRefLikeAttribute";

    public static DeclaredType CreateShell(Type clrType, string namespaceName)
    {
        return CreateShell(clrType, namespaceName, declaringType: null, parentScope: null);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    public static DeclaredType CreateShell(Type clrType, string namespaceName, MistType? declaringType, Scope? parentScope)
    {
        var mistName = NameFormatTranslator.ClrNameToMistName(clrType.Name);

        // Each of these owns a TypeScope, built around itself, exactly as a source-declared type
        // does: a projected type's members have to be reachable by the same lookup rules.
        var shell = clrType switch
        {
            { IsInterface: true } => (DeclaredType)new AbstractType(mistName, namespaceName, parentScope, declaringType, null),
            { IsEnum: true } => new EnumType(mistName, namespaceName, parentScope, declaringType, null),
            { IsValueType: true } => new StructType(mistName, namespaceName, parentScope, declaringType, null),
            _ => new ClassType(mistName, namespaceName, parentScope, declaringType, null) { IsAbstract = clrType.IsAbstract },
        };

        shell.ClrMetadataName = clrType.FullName;

        if(shell is StructType structure)
        {
            structure.ImportedStorage = new StorageLayout(false, []);
        }

        if(shell is MemberType memberType)
        {
            memberType.Owe(
                new ProjectedMembers(clrType, resolver: null),
                memberType is ConcreteType ? MemberParts.Names | MemberParts.Requirements : MemberParts.Names);

            var isStaticClass = clrType.IsAbstract && clrType.IsSealed;

            memberType.Modifiers = new MemberModifiers
            {
                Accessibility = clrType.IsNested
                    ? ClrAccessibilityMap.FromNestedType(clrType)
                    : clrType.IsPublic ? Accessibility.Public : Accessibility.Private,
                IsSealed = clrType.IsSealed && !isStaticClass,
                IsStatic = isStaticClass,
                IsReadonly = clrType.IsValueType && HasCustomAttribute(clrType, isReadOnlyAttribute),
                IsRef = clrType.IsValueType && HasCustomAttribute(clrType, isByRefLikeAttribute),
            };
        }

        return shell;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = MetadataOnlyReflection.Justification)]
    public static void NameDeclarations(MemberType memberType, Type clrType)
    {
        var declarations = clrType.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
        memberType.UnprojectedMemberNames.UnionWith(declarations
            .Where(member => member is not PropertyInfo property || IndexerProjector.IsIndexer(property) is not true)
            .Select(member => MistType.StripArity(NameFormatTranslator.ClrNameToMistName(member.Name))));
    }

    public static bool HasRequiredMembers(Type clrType)
    {
        for(var type = clrType; type is not null; type = type.BaseType)
        {
            if(HasCustomAttribute(type, "System.Runtime.CompilerServices.RequiredMemberAttribute"))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasCustomAttribute(Type clrType, string fullyQualifiedName)
    {
        return ClrAttributes.Contain(clrType.GetCustomAttributesData(), fullyQualifiedName);
    }
}