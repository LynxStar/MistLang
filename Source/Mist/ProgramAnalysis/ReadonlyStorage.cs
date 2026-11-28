using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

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
        if(ReadonlyThis(current, member) is { } through)
        {
            return through;
        }

        while(true)
        {
            if(Hit(current, member, leaseRoots, ReferenceEquals(current, OwnershipAnalyzer.Unwrapped(location))) is { } hit)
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

    private static ReadonlyHit? ReadonlyThis(Expression location, object? member)
    {
        var current = location;
        while(current is MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var receiver }
            && ThisTiers.IsValue(Requirement.Unrefined(receiver.Type)))
        {
            current = OwnershipAnalyzer.Unwrapped(receiver);
        }

        var inStruct = current switch
        {
            ThisExpression self => ThisTiers.IsValue(Requirement.Unrefined(self.Type)),
            FieldReferenceExpression { Field: { Modifiers.IsStatic: false, DeclaringType: StructType } } => true,
            _ => false,
        };

        return inStruct && member is not Constructor && StructReceivers.IsDeclaredReadonly(member)
            ? new ReadonlyHit(ProgramAnalysisDiagnostics.ReadonlyReferenceWritten, location, "this", null)
            : null;
    }

    private static ReadonlyHit? Hit(Expression current, object? member, bool leaseRoots, bool whole)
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
                && (whole || !StructReceivers.IsLocated(local, member))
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

    public static bool Constructs(Field field, Expression target, object? member)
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