using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ProgramAnalysis;

internal sealed record ReadonlyHit(MistDiagnostic Descriptor, Expression At, string Name, string? Kind, Field? Field = null)
{
    public void Report(AnalysisContext context, string action)
    {
        if(Field is { } field)
        {
            context.Report(
                Descriptor, At.Node, [At],
                new NameValue(field.Name), field.DeclaringType is { } declaring ? DiagnosticSnapshot.Type(declaring, declaring.Name) : new TypeValue("unavailable", "?"));
        }
        else if(Kind is { } kind)
        {
            context.Report(Descriptor, At.Node, [At], new EnumValue(kind), new NameValue(Name), new EnumValue(action));
        }
        else
        {
            context.Report(Descriptor, At.Node, [At], new NameValue(Name), new EnumValue(action));
        }
    }
}

/// <summary>
/// Whether a location may be written through a reference, its own or a struct holder's that it sits in by value: the first
/// readonly reference (MIST0208), readonly local, parameter, iteration variable or receiver (MIST0207), or readonly field
/// outside its type's construction (MIST0262) along the chain. A <c>readonly ref</c> lease of an owned value answers nothing
/// where <paramref name="leaseRoots"/> asks it to, because lending its location is refused as a lease, not as readonly storage.
/// </summary>
internal static class ReadonlyStorage
{
    public static ReadonlyHit? Of(Expression location, object? member, bool leaseRoots = false)
    {
        var current = OwnershipAnalyzer.Unwrapped(location);

        while(true)
        {
            if(Hit(current, member, leaseRoots) is { } hit)
            {
                return hit;
            }

            if(current is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
                && ThisTiers.IsValue(Requirement.Unrefined(receiver.Type)))
            {
                current = OwnershipAnalyzer.Unwrapped(receiver);
                continue;
            }

            return null;
        }
    }

    private static ReadonlyHit? Hit(Expression current, object? member, bool leaseRoots)
    {
        if(PositionDecision.ReadonlyReference(current) is { } through)
        {
            return leaseRoots && current is LocalReferenceExpression { Local: var lease } && OwnedSlots.IsOwnedValue(lease.Type)
                ? null
                : new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, current, through, null);
        }

        return current switch
        {
            LocalReferenceExpression { Local: { IsRef: false } local } when PositionDecision.ReadonlyKind(local, member) is { } kind
                => new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, current, local.Name, kind),
            ThisExpression when !ThisTiers.IsValue(Requirement.Unrefined(current.Type))
                => new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyVariableReassigned, current, "this", "receiver"),
            FieldReferenceExpression { Field: { Modifiers.IsReadonly: true } field } when !Constructs(field, current, member)
                => new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyFieldAssigned, current, field.Name, null, field),
            MemberAccessExpression { Member: FieldResult { Field: { Modifiers.IsReadonly: true } field } } when !Constructs(field, current, member)
                => new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyFieldAssigned, current, field.Name, null, field),
            _ => null,
        };
    }

    private static bool Constructs(Field field, Expression target, object? member)
    {
        if(member is not Constructor { DeclaringType: { } built } constructor || !ReferenceEquals(field.DeclaringType, built))
        {
            return false;
        }

        return field.Modifiers.IsStatic
            ? constructor.Modifiers.IsStatic
            : !constructor.Modifiers.IsStatic && target is FieldReferenceExpression or MemberAccessExpression { Receiver: ThisExpression };
    }
}