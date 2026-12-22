using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool ReadsClosingProperty(PropertySubpattern subpattern)
    {
        return subpattern.Member is PropertyResult found && ClosingProperties.IsKeyed(found.Property);
    }

    private static string? ClosingPropertyAccess(MemberAccessExpression access, DiagnosticBag diagnostics)
    {
        return access is { Receiver: not (TypeReferenceExpression or ThisExpression), Member: PropertyResult found }
            ? ClosingProperties.Access(found.Property, BaseMembers.Present(access), diagnostics)
            : null;
    }

    private static string? ClosingPropertyOnThis(Expression read, DiagnosticBag diagnostics)
    {
        return read switch
        {
            PropertyReferenceExpression own => ClosingProperties.AccessOnThis(own.Property, EnclosingType, diagnostics),
            MemberAccessExpression { Receiver: ThisExpression receiver, IsConditional: false, Member: PropertyResult found } =>
                ClosingProperties.AccessOnThis(found.Property, EnclosingType ?? receiver.Type, diagnostics),
            _ => null,
        };
    }

    private static string PatternMemberAccess(PropertyPattern property, PropertySubpattern subpattern, DiagnosticBag diagnostics)
    {
        return (subpattern.Member is PropertyResult found ? ClosingProperties.Access(found.Property, property.NarrowedType, diagnostics) : null)
            ?? $".{BaseMembers.PatternForwarder(property, subpattern) ?? IdentifierSpelling.Of(subpattern.MemberName)}";
    }

    private static void HoistClosingProperty(
        PropertyPattern property, PropertySubpattern subpattern, string bound, List<HoistedTest>? hoisted, DiagnosticBag diagnostics)
    {
        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "property pattern on a closing", subpattern.MemberName, property.Node);
            return;
        }

        using var member = Subject(subpattern.MemberType);
        hoisted.Add(new HoistedTest(RenderPatternCondition(subpattern.Pattern, $"{bound}{PatternMemberAccess(property, subpattern, diagnostics)}", diagnostics)));
    }
}