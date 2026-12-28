using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// A type as it leaves the body that made its captures. That body runs many times and each run makes
/// a new value, so a type the binder infers for the body's result cannot hold one. What is provable about
/// it is the same each time, and a nested body starts from no facts, so the slot is the capture's
/// initializer type narrowed by the slot's contract, as a <see cref="RefinementArgument"/>
/// (runtime-dependent-values Requirement 1.6).
/// </summary>
internal static class CaptureScope
{
    public static IMistType Leaving(IMistType type, object body, TypeInterner interner)
    {
        var made = BodyWalker.DescendantsAndSelf(body).SelectMany(SlotCapture.Of).ToHashSet<SlotCapture>(ReferenceEqualityComparer.Instance);

        return made.Count == 0 ? type : Without(type, made, interner);
    }

    private static IMistType Without(IMistType type, HashSet<SlotCapture> made, TypeInterner interner)
    {
        return TypeParts.Rewrite(type, TypePart.Structure, interner, part =>
            part is CapturedValue captured && made.Contains(captured.Capture)
                ? interner.GetOrCreateRefinement(captured.Domain, Written(captured.Capture.Initializer).Type, captured.Capture.Type)
                : part);
    }

    private static Expression Written(Expression initializer)
    {
        return initializer is ImplicitConversionExpression conversion ? Written(conversion.Operand) : initializer;
    }

    public static bool Mentions(IMistType type, SlotCapture capture)
    {
        return TypeParts.Any(type, TypePart.Structure, part => part is CapturedValue captured && ReferenceEquals(captured.Capture, capture));
    }
}