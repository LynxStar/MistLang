using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

/// <summary>
/// The one mapping from parsed modifiers to <see cref="MemberModifiers"/>; every member builder
/// delegates here so the mapping cannot drift.
/// </summary>
internal static class ModifierBuilder
{
    public static MemberModifiers Build<TNode>(TNode node, DiagnosticBag diagnostics, MistType? declaringType)
        where TNode : SyntaxNode, IHasModifiersNode
    {
        return Declare(new WrittenModifiers(node, node.Modifiers), node, diagnostics, declaringType);
    }

    /// <summary>
    /// A MEMBER's modifiers, which inherit the declaring type's <c>readonly</c>: the readonly-contexts
    /// spec makes every member of a readonly type readonly (Req 8.1), and a member that did not record
    /// it could not be judged as the context it is. A pure type's <c>pure</c> and a local type's
    /// <c>local</c> reach members the same way (purity spec Req 15.2), combined with what the member
    /// wrote as though both were written on it. Kept apart from <see cref="Build"/> because that one
    /// also builds a nested TYPE's modifiers, where the same parameter is the ENCLOSING type and
    /// none of these reaches through it.
    /// </summary>
    public static MemberModifiers ForMember<TNode>(TNode node, DiagnosticBag diagnostics, IMethodHost host)
        where TNode : SyntaxNode, IHasModifiersNode
    {
        var written = new WrittenModifiers(node, node.Modifiers);
        _ = Declare(written, node, diagnostics, host as MemberType);

        var inherited = written.Inherited((IGenericDeclaration)host);
        Report(inherited.Findings, node, diagnostics);
        return Project(written, inherited);
    }

    internal static bool DeclaresIntrinsic(TypeBodyDeclarationNode declaration)
    {
        return new WrittenModifiers(declaration, declaration.Modifiers).IsIntrinsic;
    }

    private static MemberModifiers Declare<TNode>(WrittenModifiers written, TNode node, DiagnosticBag diagnostics, MistType? declaringType)
        where TNode : SyntaxNode, IHasModifiersNode
    {
        var declared = written.Declared(declaringType);
        Report(declared.Findings, node, diagnostics);
        foreach(var refusal in DeclarationModifierPlacement.Refusals(node, node.Modifiers))
        {
            diagnostics.ReportAtNodeTyped(refusal, node, null);
        }

        return Project(written, declared);
    }

    private static void Report(IReadOnlyList<ModifierFinding> findings, SyntaxNode node, DiagnosticBag diagnostics)
    {
        foreach(var finding in findings)
        {
            var descriptor = DeclarationModifierPlacement.Descriptor(finding.Refusal);
            if(finding.Refusal == ModifierRefusal.MisplacedPurity)
            {
                diagnostics.ReportAtNodeTyped(descriptor, node, null, new EnumValue(finding.Written), new TextValue(finding.Place), new TextValue(finding.Hint));
            }
            else
            {
                diagnostics.ReportAtNodeTyped(descriptor, node, null);
            }
        }
    }

    private static MemberModifiers Project(WrittenModifiers written, ModifierJudgment judgment)
    {
        return new MemberModifiers
        {
            Accessibility = judgment.Accessibility,
            IsSealed = written.IsSealed,
            IsStatic = written.IsStatic,
            IsReadonly = judgment.IsReadonly,
            IsPure = judgment.IsPure,
            IsLocal = judgment.IsLocal,
            IsStampable = written.IsStampable,
            IsAsync = written.IsAsync,
            IsIntrinsic = written.IsIntrinsic,
            IsOwned = written.IsOwned,
            IsRef = written.IsRef,
            ReturnsReadonlyRef = judgment.ReturnsReadonlyRef,
            Discipline = written.Discipline,
        };
    }
}