using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static (string Opening, string Closing)? EnteringChain(IMistType from, IMistType? slot)
    {
        if(OperatorChains.Steps(from, slot) is not { Count: > 0 } steps)
        {
            return null;
        }

        var casts = string.Concat(steps.Reverse().Select(step => $"({TypeNameEmitter.Emit(step)})"));

        return OperatorChains.EntersAbstract(slot) && EnteringBase(steps[^1], slot) is var (opening, closing)
            ? ($"{opening}{casts}", closing)
            : ($"{UnionEntry.Factory(steps[^1], slot)}({casts}", ")");
    }

    /// <summary>
    /// C# joins text with any object, so an enum several operators from a string is joined as the name its
    /// <c>ToString</c> answers. Writing the steps out would join the value and change what the program prints.
    /// </summary>
    private static bool JoinsText(Operator? declared, IMistType? slot)
    {
        return declared is { Modifiers.IsIntrinsic: true, Kind: OperatorKind.Plus } && slot?.FullyQualifiedName == WellKnownTypes.String.FullyQualifiedName;
    }

    private static string? SteppedVariantTest(string value, ComparisonPattern comparison, Expression variant, DiagnosticBag diagnostics)
    {
        var compared = Unaliased(TypeNameEmitter.Closed(comparison.NarrowedType));
        var present = OptionalUnion.InnerType(compared);
        var held = ConversionRelation.Unrefined(Unaliased(present ?? compared));

        if(held is not UnionType && !OperatorChains.EntersAbstract(held) && EnteringChain(variant.Type, held) is var (entering, entered))
        {
            return $"{value} == (({TypeNameEmitter.Emit(held)}){entering}{RenderAt(variant, PrefixPrecedence, diagnostics)}{entered})";
        }

        var leaving = EnteringChain(held, variant.Type);
        if(leaving is null && (present is null || !LeavesByOneOperator(held, variant.Type)))
        {
            return null;
        }

        var read = present is null ? $"({value})" : TemporaryName();
        var reached = leaving is var (opening, closing) ? $"(({TypeNameEmitter.Emit(variant.Type)}){opening}{read}{closing})" : read;
        var test = $"{reached} == {Render(variant, diagnostics)}";

        return present is null ? test : $"{value} is {{ }} {read} && {test}";
    }

    private static bool LeavesByOneOperator(IMistType held, IMistType variant)
    {
        return EnumClosings.Declared(held) is { Assembly.HasMistSource: true } && EnumClosings.Underlying(held) is { } underlying
            && ConversionRelation.IsIdentity(Unaliased(TypeNameEmitter.Closed(underlying)), variant);
    }
}