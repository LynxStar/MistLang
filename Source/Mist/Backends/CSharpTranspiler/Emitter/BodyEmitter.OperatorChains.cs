using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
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

        var wrappers = new List<(string Opening, string Closing)>();
        var current = from;
        foreach(var step in steps)
        {
            wrappers.Add(OperatorChains.Copying(current, step) ?? ($"({TypeNameEmitter.Emit(step)})", ""));
            current = step;
        }

        var casts = string.Concat(wrappers.Select(wrapper => wrapper.Opening).Reverse());
        var tails = string.Concat(wrappers.Select(wrapper => wrapper.Closing));

        return OperatorChains.EntersInterface(slot) && EnteringBase(steps[^1], slot) is var (opening, closing)
            ? ($"{opening}{casts}", tails + closing)
            : ($"{UnionEntry.Factory(steps[^1], slot)}({casts}", tails + ")");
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

        if(ValueTest(value, held, present is not null, variant, diagnostics) is { } equated)
        {
            return equated;
        }

        if(ComparesOnlyPresent(comparison))
        {
            var narrowed = TemporaryName();
            return $"{value} is {{ }} {narrowed} && {narrowed} == {Render(variant, diagnostics)}";
        }

        if(held is not UnionType && !OperatorChains.EntersInterface(held) && EnteringChain(variant.Type, held) is var (entering, entered))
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

    /// <summary>
    /// C# finds no <c>==</c> for a class, a struct or an abstract that declares none, or finds one that compares
    /// references, where the test is one of values (enum-readonly-restriction Requirement 5.8). An operator only the
    /// variant's class declares still decides, for a value of that class. A place spelled <c>dynamic</c> is left out: it
    /// may hold the variant itself.
    /// </summary>
    private static string? ValueTest(string value, IMistType held, bool isOptional, Expression variant, DiagnosticBag diagnostics)
    {
        if(EmittedType.Definition(held) is not (ClassType or StructType or AbstractType) || EmittedType.IsPrimitive(held)
            || ConversionRelation.IsWithinAsItself(variant.Type, held)
            || TypeNameEmitter.Emit(held) == TypeNameEmitter.Dynamic
            || OperatorChains.ToValueOf(variant.Type, held) is not { } steps)
        {
            return null;
        }

        var candidates = Comparing(held, steps[^1], variant.Type).ToList();
        var isNewtype = ConversionRelation.CloneSourceOf(held) is not null;

        if((isNewtype && candidates.Count == 0) || candidates.Exists(candidate => ReachesUnaided(candidate, steps, held, isOptional, variant.Type)))
        {
            return null;
        }

        var casts = string.Concat(steps.Reverse().Select(step => $"({TypeNameEmitter.Emit(step)})"));
        var constant = $"{casts}{RenderAt(variant, PrefixPrecedence, diagnostics)}";

        if(Unaliased(TypeNameEmitter.Closed(steps[^1])) is UnionType union && !OptionalUnion.IsOptional(union)
            && !candidates.Exists(candidate => Unaliased(TypeNameEmitter.Closed(candidate.ParameterTypes[1])) is UnionType))
        {
            return PayloadTest(value, $"({constant}).Payload", OperatorChains.HeldValues(union, held), isNewtype ? held : null);
        }

        if(!isOptional && Equated(value, held, $"({constant})", steps[^1]) is { } equated)
        {
            return equated;
        }

        var narrowed = TemporaryName();
        foreach(var comparing in new[] { held, steps[^1] })
        {
            if((Equated(narrowed, comparing, $"({constant})", steps[^1]) ?? Equated(narrowed, comparing, Render(variant, diagnostics), variant.Type)) is { } tested)
            {
                return $"{value} is {TypeNameEmitter.EmitAsPatternType(comparing)} {narrowed} && {tested}";
            }
        }

        return $"object.Equals({value}, {constant})";
    }

    /// <summary>
    /// The value is stored before the comparisons read it: C# refuses a second copy of one that declares a variable.
    /// </summary>
    private static string PayloadTest(string value, string payload, IEnumerable<IMistType> parts, IMistType? newtype)
    {
        var tested = TemporaryName();
        var arms = string.Concat(parts.Where(part => Equated("", newtype ?? part, "", part) is not null).Select(part =>
        {
            var (constant, narrowed, comparing) = (TemporaryName(), TemporaryName(), newtype ?? part);
            return $"{payload} is {TypeNameEmitter.EmitAsPatternType(part)} {constant} ? {tested} is {TypeNameEmitter.EmitAsPatternType(comparing)} {narrowed} && {Equated(narrowed, comparing, constant, part)} : ";
        }));

        return arms.Length == 0 ? $"object.Equals({value}, {payload})" : $"{value} is var {tested} && ({arms}object.Equals({tested}, {payload}))";
    }

    private static string? Equated(string left, IMistType leftType, string right, IMistType rightType)
    {
        if(!OperatorSelection.DeclaredOn(leftType, OperatorKind.EqualEqual, arity: 2, interner: null).Any())
        {
            return null;
        }

        var (selected, tied) = OperatorSelection.Select(OperatorKind.EqualEqual, [leftType, rightType], constants: null, interner: null);
        var entered = selected is null ? null : UnionEntry.Element(rightType, selected.ParameterTypes[1], right);

        return selected is null && tied.Count == 0 ? null : $"{left} == {entered ?? right}";
    }

    private static IEnumerable<ClosedOperator> Comparing(IMistType left, IMistType value, IMistType variant)
    {
        return OperatorSelection.DeclaredOn(left, OperatorKind.EqualEqual, arity: 2, interner: null).Where(candidate =>
            ConversionRelation.IsWithinAsItself(left, candidate.ParameterTypes[0])
            && (ConversionRelation.IsWithinAsItself(value, candidate.ParameterTypes[1]) || ConversionRelation.IsWithinAsItself(variant, candidate.ParameterTypes[1])));
    }

    private static bool ReachesUnaided(ClosedOperator candidate, IReadOnlyList<IMistType> steps, IMistType held, bool isOptional, IMistType variant)
    {
        var (left, right) = (Unaliased(TypeNameEmitter.Closed(candidate.ParameterTypes[0])), Unaliased(TypeNameEmitter.Closed(candidate.ParameterTypes[1])));

        if(isOptional && EmittedType.Definition(held) is StructType && OptionalUnion.InnerType(left) is null && EmittedType.Definition(right) is not StructType)
        {
            return false;
        }

        if(OperatorChains.EntersInterface(right) || TypeNameEmitter.EmitErased(OptionalUnion.InnerType(right) ?? right) == TypeNameEmitter.Emit(UnknownType.Instance))
        {
            return steps.Count > 1 && ConversionRelation.CloneSourceOf(held) is null;
        }

        var written = steps.Count > 1 ? steps[^1] : variant;
        return right is not UnionType || OptionalUnion.IsOptional(right)
            || (steps.Count == 1 && ConversionRelation.IsIdentity(Unaliased(TypeNameEmitter.Closed(steps[^1])), right))
            || (ConversionRelation.IsWithinAsItself(written, right) && UnionEntry.Factory(written, right) is null);
    }

    private static bool LeavesByOneOperator(IMistType held, IMistType variant)
    {
        return EnumClosings.Declared(held) is { Assembly.HasMistSource: true } && EnumClosings.Underlying(held) is { } underlying
            && ConversionRelation.IsIdentity(Unaliased(TypeNameEmitter.Closed(underlying)), variant);
    }
}