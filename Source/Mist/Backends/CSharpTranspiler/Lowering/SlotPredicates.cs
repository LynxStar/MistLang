using System.Globalization;
using System.Numerics;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The check a test makes of a closing's slot that holds a capture or a refinement slot argument: the predicate
/// of the refinement Stage 5 hands over in <see cref="SlotRefinements"/>, over the object's slot, as a test against
/// a refinement type checks its predicate (runtime-dependent-values design, <em>Testing against a closing</em>). A
/// literal and a dependent parameter stand for one value and are still compared with it. A slot of an abstract is
/// not read from the object: <see cref="AbstractClosingEmitter"/> passes the predicate to the object, which
/// counts its closings the predicate admits. A refinement admitting the slot's whole domain checks nothing.
/// </summary>
internal sealed class SlotPredicates : IDisposable
{
    [ThreadStatic]
    private static SlotPredicates? current;

    private readonly SlotRefinements? refinements;
    private readonly SlotPredicates? previous;

    private SlotPredicates(SlotRefinements? refinements, SlotPredicates? previous)
    {
        this.refinements = refinements;
        this.previous = previous;
    }

    public static IDisposable Enter(SlotRefinements? refinements)
    {
        current = new SlotPredicates(refinements, current);
        return current;
    }

    public void Dispose()
    {
        current = previous;
    }

    public static bool Refines(TypeParameter slot, IMistType argument)
    {
        return argument is CapturedValue or RefinementArgument && slot.DeclaringType is not AbstractType;
    }

    public static IntegralSet? Values(TypeParameter slot, IMistType argument)
    {
        return current?.refinements?.Of(argument, slot);
    }

    public static (string Opening, string Closing)? Entering(object position, IMistType from)
    {
        return current?.refinements?.EnteredAs(position) is var (constituent, slot) ? Spelled(constituent, slot, from) : null;
    }

    public static bool IsCast(Expression value)
    {
        return Entering(value, value.Type) is { Opening: ['(', ..] } || (value is TupleLiteralExpression tuple && tuple.Elements.Any(IsCast));
    }

    public static string? EnteringPresent(Expression optional, IMistType payload, string read)
    {
        if(current?.refinements?.PresentEnteredAs(optional) is not var (constituent, slot))
        {
            return null;
        }

        var (opening, closing) = Spelled(constituent, slot, payload);
        return $"(({TypeNameEmitter.Emit(slot)})({opening}{read}{closing}))";
    }

    public static (IMistType Constituent, string Opening, string Closing)? EnteringTuple(Expression value, IMistType? slot)
    {
        if(slot is null || TupleEntry.Of(value, slot, (element, refined) => current?.refinements?.Proves(element, refined) == true) is not { Constituent: { } constituent })
        {
            return null;
        }

        var (opening, closing) = Spelled(constituent, slot, value.Type);
        return (constituent, opening, closing);
    }

    public static (string Opening, string Closing) Spelled(IMistType constituent, IMistType slot, IMistType from)
    {
        var factory = UnionEntry.Factory(constituent, slot);
        var spelled = TypeNameEmitter.EmitUnannotated(constituent);
        return (factory is not null && TypeNameEmitter.EmitUnannotated(from) == spelled ? $"{factory}(" : $"{factory}(({spelled})", ")");
    }

    public static string? Condition(string read, TypeParameter slot, IMistType argument)
    {
        if(SlotReads.IsStamped(slot))
        {
            return BodyEmitter.StampedCondition(read, slot, argument);
        }

        if(current?.refinements?.Of(argument, slot) is not { } values)
        {
            return EmissionDiagnostics.Fallback("slot refinement", argument is CapturedValue captured ? captured.WrittenName : TypeDisplay.Mist(argument), "false");
        }

        if(values.Intervals is [{ Low: null, High: null }])
        {
            return null;
        }

        var intervals = values.Intervals.Select(interval => Interval(read, slot, interval)).ToList();

        return intervals.Count switch
        {
            0 => "false",
            1 => intervals[0],
            _ => $"({string.Join(" || ", intervals.Select(interval => $"({interval})"))})",
        };
    }

    private static string Interval(string read, TypeParameter slot, IntegralInterval interval)
    {
        if(interval.Low is { } only && only == interval.High)
        {
            return $"{read} == {Constant(slot, only)}";
        }

        var bounds = new List<string>();

        if(interval.Low is { } low)
        {
            bounds.Add($"{read} >= {Constant(slot, low)}");
        }

        if(interval.High is { } high)
        {
            bounds.Add($"{read} <= {Constant(slot, high)}");
        }

        return string.Join(" && ", bounds);
    }

    private static string Constant(TypeParameter slot, BigInteger value)
    {
        var primitive = slot.Domain is { } domain ? DependentDomains.Primitive(domain) : null;

        return (primitive is null ? null : DependentDomains.KindOf(primitive)) switch
        {
            DependentKind.Bool => DependentCarrierNames.Literal(!value.IsZero),
            DependentKind.Char => DependentCarrierNames.Literal((char)(int)value),
            _ => value.ToString(CultureInfo.InvariantCulture),
        };
    }
}