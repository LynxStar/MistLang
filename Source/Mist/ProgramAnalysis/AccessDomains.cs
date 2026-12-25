using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class AccessDomains
{
    public static bool Admits(MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring)
    {
        return MemberAccess.Admits(owner, assembly, accessibility, declaring);
    }

    /// <summary>
    /// Where the member is accessible, when this use is outside it, or null where the use is admitted.
    /// </summary>
    public static string? Refusal(MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring, IMistType? receiver)
    {
        if(!Admits(owner, assembly, accessibility, declaring))
        {
            return Where(accessibility);
        }

        return MemberAccess.ReceiverRefuses(owner, assembly, accessibility, declaring, receiver)
            ? "within the declaring type, or within a type derived from it through a value of that derived type"
            : null;
    }

    public static string? CreationRefusal(MistType? owner, MistAssembly? assembly, Accessibility accessibility, MistType declaring)
    {
        return MemberAccess.CreationRefuses(owner, assembly, accessibility, declaring)
            ? "within the declaring type or through the constructor chain of a type derived from it"
            : Refusal(owner, assembly, accessibility, declaring, receiver: null);
    }

    public static bool Reaches(AnalysisContext context, object use, IMistType type)
    {
        return Reaches(context.OwnerOf(use), context.AssemblyOf(use), type);
    }

    public static bool Reaches(MistType? owner, MistAssembly? assembly, IMistType type)
    {
        return type is DeclaredType declared
            ? Blocking(owner, assembly, declared) is null
            : Declarations.Parts(type).All(part => Reaches(owner, assembly, part));
    }

    public static MistType? Unreached(MistType? owner, MistAssembly? assembly, IMistType type)
    {
        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => Unreached(owner, assembly, aliased),
            DeclaredType declared => Blocking(owner, assembly, declared),
            IQualifiedType qualified => Unreached(owner, assembly, qualified.ReferentType),
            _ => Declarations.Parts(type).Select(part => Unreached(owner, assembly, part)).FirstOrDefault(hidden => hidden is not null),
        };
    }

    /// <summary>
    /// Requirement 11.1 intersects nested accessibility with every enclosing domain. Name the
    /// outermost blocker, as C# does; judge non-public top-level types against the compilation
    /// and leave declaration validity to declaration rules.
    /// </summary>
    public static MistType? Blocking(MistType? owner, MistAssembly? assembly, MistType type)
    {
        MistType? blocking = null;

        for(var current = type; current is not null; current = current.DeclaringType)
        {
            var accessibility = Declarations.ModifiersOf(current)?.Accessibility ?? Accessibility.Public;
            var admitted = current.DeclaringType is { } declaring
                ? Admits(owner, assembly, accessibility, declaring)
                : accessibility == Accessibility.Public || current.Assembly == assembly;

            if(!admitted)
            {
                blocking = current;
            }
        }

        return blocking;
    }

    public static string Where(Accessibility accessibility)
    {
        return accessibility switch
        {
            Accessibility.Private => "within the declaring type",
            Accessibility.Protected => "within the declaring type or a type derived from it",
            _ => "within the same compilation",
        };
    }

    public static MistType? Definition(IMistType? type)
    {
        return type switch
        {
            ConstructedType constructed => constructed.Definition as MistType,
            MistType mist => mist,
            _ => null,
        };
    }
}