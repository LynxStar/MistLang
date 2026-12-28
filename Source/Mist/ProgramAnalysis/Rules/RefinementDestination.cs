using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal readonly record struct RefinementCandidate(IMistType Type, Requirement? Required)
{
    public static RefinementCandidate Of(IMistType type)
    {
        return new(type, Requirement.OfType(type));
    }
}

internal readonly record struct RefinementDestination(
    IMistType Source, Expression? Value, IMistType Target, UnionConversion? Conversion, IReadOnlyList<RefinementCandidate> Candidates, bool Closed)
{
    public static RefinementDestination ForCandidate(Expression value, IMistType slot)
    {
        return new(value.Type, value, slot, null, [RefinementCandidate.Of(slot)], Closed: false);
    }

    public static RefinementDestination Bind(Expression value, IMistType target, IUnionRepresentation? representation = null)
    {
        return Bind(value.Type, target, value, representation);
    }

    public static RefinementDestination Bind(IMistType source, IMistType target)
    {
        return Bind(source, target, null, null);
    }

    private static RefinementDestination Bind(IMistType source, IMistType target, Expression? value, IUnionRepresentation? representation)
    {
        if(target is not UnionType union)
        {
            return bound(null, considered(target) ? [RefinementCandidate.Of(target)] : []);
        }

        // A runtime winner can erase a refinement. An explicitly named alternative can still discharge the obligation.
        var conversion = UnionConversion.Bind(representation, source, union, value);
        var candidates = conversion.Entries.Select(entry => entry.Constituent).Where(considered).Select(RefinementCandidate.Of);
        return bound(conversion, [.. candidates]);

        RefinementDestination bound(UnionConversion? unionConversion, IReadOnlyList<RefinementCandidate> entries)
        {
            var closed = value is not null && entries.All(candidate => candidate.Required is not { Bounds.Length: > 0 });
            return new(source, value, target, unionConversion, entries, closed);
        }

        bool considered(IMistType member)
        {
            return Requirement.Refined(member) is not null && Accepts(source, member, value);
        }
    }

    public static bool Accepts(IMistType source, IMistType target, Expression? value)
    {
        return ConversionClassifier.Classify(Requirement.Unrefined(source), Requirement.Unrefined(target)) is ConversionKind.Identity or ConversionKind.Implicit
            || (value is not null && ConstantConversion.Fits(value, target));
    }
}