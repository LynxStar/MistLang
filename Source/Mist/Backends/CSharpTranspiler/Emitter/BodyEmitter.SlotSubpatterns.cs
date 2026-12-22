using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A property pattern that names a dependent parameter. The closing answers it rather than the object
/// (<see cref="InstanceSlotReads"/>), so no C# property pattern can name it: the matched value is bound and the
/// slot, read as <c>value.N</c> is, is tested beside the pattern.
/// </summary>
internal static partial class BodyEmitter
{
    private static IReadOnlyList<PropertySubpattern> NativeSubpatterns(PropertyPattern? property)
    {
        return property is null ? [] : [.. property.Subpatterns.Where(subpattern => InstanceSlotReads.Through(property, subpattern) is null)];
    }

    private static string? HoistSlotTests(PropertyPattern? property, string? bound, List<HoistedTest>? hoisted, DiagnosticBag diagnostics)
    {
        if(property is null || !InstanceSlotReads.Of(property).Any())
        {
            return bound;
        }

        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "dependent parameter pattern", TypeDisplay.Mist(property.NarrowedType), property.Node);
            return bound;
        }

        var held = bound is null or "_" ? TemporaryName() : bound;
        foreach(var subpattern in property.Subpatterns)
        {
            if(SlotRead(property, subpattern, held, diagnostics) is { } read)
            {
                using var member = Subject(subpattern.MemberType);
                hoisted.Add(new HoistedTest(RenderPatternCondition(subpattern.Pattern, read, diagnostics)));
            }
        }

        return held;
    }

    private static string? SlotRead(PropertyPattern property, PropertySubpattern subpattern, string held, DiagnosticBag diagnostics)
    {
        if(InstanceSlotReads.Through(property, subpattern) is null)
        {
            return null;
        }

        var local = new LocalVariable(held, property.NarrowedType);
        using var named = LocalNames.RenamePatternBinding(local, held);
        return Render(
            new MemberAccessExpression(
                subpattern.Node, new LocalReferenceExpression(subpattern.Node, local), subpattern.MemberName, subpattern.MemberType, member: subpattern.Member),
            diagnostics);
    }
}