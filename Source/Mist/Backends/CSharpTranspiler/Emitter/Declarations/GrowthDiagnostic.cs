using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.Backends.CSharpTranspiler.Emitter.Declarations;

internal static class GrowthDiagnostic
{
    public static Admission Create(object target, SyntaxNode? site, TypeParameter? pack)
    {
        var (symbol, declaration) = Declaration(target);
        var origin = site is null
            ? new OriginResolution(new Absent(AbsenceReason.Unavailable), [])
            : DiagnosticHelper.ResolveLocation(site, UseSpan(site));
        var use = new NameValue(origin.Location is SourceRange range
            ? string.Join(" ", range.File.Text.Contents[range.Offset..range.End].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            : symbol.Spelling);
        var related = declaration is null ? null : DiagnosticHelper.ResolveLocation(declaration).Location;
        return DiagnosticFactory.Create(
            pack is null ? BackendDiagnostics.UnboundedSpecialization : BackendDiagnostics.UnboundedPackSpecialization,
            origin, PipelineStage.Backend,
            pack is null ? [symbol, use] : [symbol, use, new NameValue(pack.Name)],
            related is null ? [] : [new RelatedLocation(RelatedRole.PreviousDeclaration, related)]);
    }

    private static SourceSpan UseSpan(SyntaxNode site)
    {
        static SourceSpan name(SourceSpan identifier, TypeArgumentListNode? arguments)
        {
            return arguments is null ? identifier : new SourceSpan(identifier.Start, arguments.Span.End - identifier.Start);
        }

        return site switch
        {
            GenericInvocationExpressionPrimaryNode call => name(call.Name.Span, call.TypeArgs),
            MethodCallSuffixPostfixSuffixNode call => name(call.Name.Span, call.TypeArgs),
            OptionalMethodCallSuffixPostfixSuffixNode call => name(call.Name.Span, call.TypeArgs),
            GenericMethodGroupSuffixPostfixSuffixNode group => name(group.Name.Span, group.TypeArgs),
            MemberAccessSuffixPostfixSuffixNode access => access.Name.Span,
            OptionalMemberAccessSuffixPostfixSuffixNode access => access.Name.Span,
            _ => site.Span,
        };
    }

    private static (SymbolValue Symbol, SyntaxNode? Node) Declaration(object target)
    {
        if(target is MemberBody { Origin: Property property })
        {
            var name = MemberName(property.DeclaringBlock?.ResolvedReceiverType ?? property.DeclaringType, property.Name);
            return (DiagnosticSnapshot.Symbol(property, name), property.DeclarationNode);
        }

        if(target is Method method)
        {
            var name = MemberName(method.DeclaringBlock?.ResolvedReceiverType ?? method.DeclaringType, method.Name);
            return (DiagnosticSnapshot.Symbol(method, name), method.DeclarationNode);
        }

        var type = (IMistType)target;
        var snapshot = DiagnosticSnapshot.Type(type);
        var node = (type as MemberType)?.DeclarationNode;
        return (new SymbolValue(snapshot.Identity, snapshot.Spelling), node is BodyTypeTypeDeclarationNode body ? body.TypeBody : node);
    }

    private static string MemberName(IMistType? owner, string name)
    {
        return owner is null ? name : $"{TypeDisplay.Mist(owner)}.{name}";
    }
}