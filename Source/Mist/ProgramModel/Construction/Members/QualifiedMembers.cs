using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

/// <summary>
/// What a member qualified by a closing, such as <c>int ISized.Size()</c>, carries into the model: the closing,
/// resolved in the declaring type's scope as a with block resolves its abstract, and modifiers stripped of what
/// explicit-closing-implementations Requirement 4 refuses. Whether the type conforms to that closing and which
/// slot the member fills are Stage 5's to judge.
/// </summary>
internal static class QualifiedMembers
{
    public static IMistType? Closing(ClosingQualifierNode? qualifier, Scope scope, ScopeResolver resolver)
    {
        if(qualifier is null)
        {
            return null;
        }

        var name = qualifier.AbstractName.Lexeme;

        if(qualifier.AbstractTypeArgs is not { } arguments)
        {
            return resolver.ResolveNamedType(name, scope, qualifier);
        }

        var definition = resolver.ResolveNamedType(ScopeResolver.BuildArityName(name, 1 + arguments.TypeArguments.Length), scope, qualifier);
        var typeArguments = resolver.ResolveTypeArguments(arguments, scope, definition);

        return definition is ErrorType ? definition : resolver.Interner.GetOrCreateConstructedType(definition, typeArguments);
    }

    public static MemberModifiers Admit(
        ImmutableArray<ModifierNode> written, MemberModifiers modifiers, string member, SyntaxNode at, DiagnosticBag diagnostics)
    {
        foreach(var modifier in written.IsDefault ? [] : written)
        {
            if(Refused(modifier) is { } spelled)
            {
                diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.QualifiedMemberModifier, at, null, new EnumValue(spelled), new NameValue(member));
            }
        }

        return modifiers with { Accessibility = Accessibility.Private, IsStatic = false, IsSealed = false, IsIntrinsic = false };
    }

    private static string? Refused(ModifierNode modifier)
    {
        return modifier switch
        {
            PublicModifierModifierNode => "public",
            PrivateModifierModifierNode => "private",
            ProtectedModifierModifierNode => "protected",
            InternalModifierModifierNode => "internal",
            StaticModifierModifierNode => "static",
            SealedModifierModifierNode => "sealed",
            IntrinsicModifierModifierNode => "intrinsic",
            _ => null,
        };
    }
}