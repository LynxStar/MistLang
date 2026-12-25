using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramModel.Construction.Members;

/// <summary>
/// The intrinsic rules fields, properties and indexers share, for a member that carries
/// <c>intrinsic</c>; each builder checks its own kind's rules (auto accessors, no body).
/// </summary>
internal static class IntrinsicMemberValidation
{
    /// <summary>
    /// A Standard type written in Mist may state a promise its body cannot prove: the body then serves the targets that
    /// supply no member of their own. A member it marks without a body is one such a target has to supply.
    /// </summary>
    public static bool AdmitsBody(IMethodHost host)
    {
        if(host is not ConcreteType { IsIntrinsic: false })
        {
            return false;
        }

        for(var scope = host.Scope; scope is not null; scope = scope.Parent)
        {
            if(scope is AssemblyScope assembly)
            {
                return assembly.Assembly.Kind == MistAssemblyKind.Standard;
            }
        }

        return false;
    }

    public static void Validate(
        bool containerIsIntrinsic,
        string containerName,
        bool isPublic,
        SyntaxNode locationNode,
        DiagnosticBag diagnostics)
    {
        if(!containerIsIntrinsic)
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicRequiresIntrinsicType, locationNode, null, new NameValue(containerName));
        }

        if(!isPublic)
        {
            diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.IntrinsicMemberMustBePublic, locationNode, null);
        }
    }
}