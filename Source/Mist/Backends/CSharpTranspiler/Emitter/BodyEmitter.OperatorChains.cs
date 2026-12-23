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

        var casts = string.Concat(steps.Reverse().Select(step => $"({TypeNameEmitter.Emit(step)})"));

        return OperatorChains.EntersInterface(slot) && EnteringBase(steps[^1], slot) is var (opening, closing)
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

        if(ValueTest(value, held, variant, diagnostics) is { } equated)
        {
            return equated;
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
    private static string? ValueTest(string value, IMistType held, Expression variant, DiagnosticBag diagnostics)
    {
        if(EmittedType.Definition(held) is not (ClassType or StructType or AbstractType) || EmittedType.IsPrimitive(held)
            || ConversionRelation.CloneSourceOf(held) is not null || ConversionRelation.IsWithinAsItself(variant.Type, held)
            || TypeNameEmitter.Emit(held) == TypeNameEmitter.Dynamic
            || OperatorChains.ToValueOf(variant.Type, held) is not { } steps || ComparesWith(held, steps[^1], variant.Type))
        {
            return null;
        }

        var casts = string.Concat(steps.Reverse().Select(step => $"({TypeNameEmitter.Emit(step)})"));
        var constant = $"{casts}{RenderAt(variant, PrefixPrecedence, diagnostics)}";

        if(Unaliased(TypeNameEmitter.Closed(steps[^1])) is UnionType union && !OptionalUnion.IsOptional(union))
        {
            return PayloadTest(value, $"({constant}).Payload", OperatorChains.HeldValues(union, held).Where(part => ComparesWith(part, part, variant.Type)));
        }

        if(ComparesWith(steps[^1], steps[^1], variant.Type))
        {
            var narrowed = TemporaryName();
            return $"{value} is {TypeNameEmitter.EmitAsPatternType(steps[^1])} {narrowed} && {narrowed} == ({constant})";
        }

        return $"object.Equals({value}, {constant})";
    }

    private static string PayloadTest(string value, string payload, IEnumerable<IMistType> comparing)
    {
        var arms = string.Concat(comparing.Select(part =>
        {
            var (constant, narrowed, type) = (TemporaryName(), TemporaryName(), TypeNameEmitter.EmitAsPatternType(part));
            return $"{payload} is {type} {constant} ? {value} is {type} {narrowed} && {narrowed} == {constant} : ";
        }));

        return arms.Length == 0 ? $"object.Equals({value}, {payload})" : $"({arms}object.Equals({value}, {payload}))";
    }

    private static bool ComparesWith(IMistType left, IMistType value, IMistType variant)
    {
        return OperatorSelection.DeclaredOn(left, OperatorKind.EqualEqual, arity: 2, interner: null).Any(candidate =>
            ConversionRelation.IsWithinAsItself(left, candidate.ParameterTypes[0])
            && (ConversionRelation.IsWithinAsItself(value, candidate.ParameterTypes[1]) || ConversionRelation.IsWithinAsItself(variant, candidate.ParameterTypes[1])));
    }

    private static bool LeavesByOneOperator(IMistType held, IMistType variant)
    {
        return EnumClosings.Declared(held) is { Assembly.HasMistSource: true } && EnumClosings.Underlying(held) is { } underlying
            && ConversionRelation.IsIdentity(Unaliased(TypeNameEmitter.Closed(underlying)), variant);
    }
}