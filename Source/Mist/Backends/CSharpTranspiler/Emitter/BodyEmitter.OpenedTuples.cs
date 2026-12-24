using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A test of an object against a tuple holding a struct whose slot is written with <c>unknown</c>, a refinement, a literal or a
/// name. The struct is a C# type per refinement and a tuple's C# type names it, while the interface that every refinement
/// shares is no part of the tuple's type, so C# has no pattern for the question. The object's own type is asked instead
/// (runtime-dependent-values Requirements 9.2 and 9.7), and what is bound or matched further is the tuple rebuilt with
/// each struct re-encoded to the tested type.
/// </summary>
internal static partial class BodyEmitter
{
    internal static ITupleType? OpenedTuple(IMistType? tested, IMistType? subject, bool erases = false)
    {
        return subject is not null && HoldsObject(subject)
            && tested is not null && Unaliased(TypeNameEmitter.Closed(tested)) is ITupleType tuple && LeavesSlotOpen(tuple, erases)
                ? tuple
                : null;
    }

    internal static bool HoldsObject(IMistType type)
    {
        return Unaliased(TypeNameEmitter.Closed(OptionalUnion.InnerType(type) ?? type)) is UnknownType;
    }

    private static bool LeavesSlotOpen(ITupleType tuple, bool erases)
    {
        return TypeNameEmitter.Expand(tuple.ElementTypes).Any(element => ErasedShape.Unwrapped(element) switch
        {
            ITupleType nested => LeavesSlotOpen(nested, erases),
            ConstructedType closing when SlotBases.Answered(closing) is { Definition: StructType } => true,
            ConstructedType { Definition: MemberType definition } closing => TypeNameEmitter.HasView(closing)
                && closing.TypeArguments.Zip(definition.TypeParametersList)
                    .Any(pair => pair.Second.IsDependent && (pair.First is LiftedType ? !erases || !TypeNameEmitter.IsWholeCase(closing) : pair.First is UnknownType or UnknownValueType or CapturedValue)),
            _ => false,
        });
    }

    private static string? EmitOpenedTuple(ITupleType? tuple, SyntaxNode node, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(tuple is null)
        {
            return null;
        }

        if(hoisted is null)
        {
            EmissionDiagnostics.Report(diagnostics, "opened tuple test", TypeDisplay.Mist(tuple), node);
            return null;
        }

        var held = TemporaryName();
        writer.Append($"{{ }} {held}");
        // Conditional because C# leaves the fields of a variable bound to a tuple literal unassigned.
        return $"({UnknownClosings.Test(tuple, held)} ? ({TypeNameEmitter.EmitUnannotated(tuple)}?){Rebuilt(tuple, held)} : null)";
    }

    private static bool EmitOpenedTupleTest(TypeTestPattern typeTest, List<HoistedTest>? hoisted, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(typeTest.Refinement is not null || EmitOpenedTuple(OpenedTuple(typeTest.NarrowedType, patternSubject ?? matchedSubject, Erases(patternSubject)), typeTest.Node, hoisted, writer, diagnostics) is not { } rebuilt)
        {
            return false;
        }

        ReportUnstatedElements(typeTest.NarrowedType, typeTest.Node, diagnostics);
        var bound = typeTest.Binding is { } binding ? LocalNames.Of(binding) : TemporaryName();
        hoisted!.Add(new HoistedTest($"{rebuilt} is {{ }} {bound}"));
        hoisted.AddRange(SharedEntryComparisons(typeTest.NarrowedType, bound).Select(test => new HoistedTest(test)));
        return true;
    }

    private static string Rebuilt(ITupleType tuple, string held)
    {
        var read = $"(({TypeNames.Of("System.Runtime.CompilerServices.ITuple")}){held})";
        var elements = TypeNameEmitter.Expand(tuple.ElementTypes).Select((element, i) => RebuiltElement(element, $"{read}[{i}]")).ToList();
        return elements.Count < 2 ? $"{TypeNames.Of("System.ValueTuple")}.Create({string.Concat(elements)})" : $"({string.Join(", ", elements)})";
    }

    private static string RebuiltElement(IMistType element, string held)
    {
        switch(ErasedShape.Unwrapped(element))
        {
            case ITupleType nested:
                return Rebuilt(nested, held);

            case ConstructedType closing when TypeNameEmitter.HasView(closing):
                return UnknownClosings.Of(closing) is { } unknown ? CopiedView(unknown, held) : Reencoding($"(({TypeNameEmitter.EmitView(closing)}){held})", closing);

            default:
                var read = $"(({TypeNameEmitter.EmitErased(element)}){held})";
                return Reencoded(read, element, erasing: false) ?? read;
        }
    }
}