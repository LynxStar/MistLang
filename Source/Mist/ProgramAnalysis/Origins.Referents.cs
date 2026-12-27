using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed partial class Origins
{
    public IEnumerable<Expression> ReferentsOf(LocalVariable local)
    {
        if(!survey.RefTargets.TryGetValue(local, out var targets))
        {
            yield break;
        }

        if(targets is [var only] && only is not LocalReferenceExpression { Local.IsRef: true })
        {
            yield return only;
            yield break;
        }

        var seen = new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance) { local };
        var pending = new Stack<Expression>(targets);
        while(pending.TryPop(out var referent))
        {
            if(referent is LocalReferenceExpression { Local: { IsRef: true } alias } && survey.RefTargets.TryGetValue(alias, out var further))
            {
                if(seen.Add(alias))
                {
                    foreach(var target in further)
                    {
                        pending.Push(target);
                    }
                }
            }
            else
            {
                yield return referent;
            }
        }
    }

    private Origin RefOrigin(LocalVariable local, bool asStorage)
    {
        if(!tracingRefOrigins.Add(local))
        {
            return Origin.External;
        }

        try
        {
            return ReferentsOf(local).Select(referent => OfReferent(referent, asStorage)).DefaultIfEmpty(Origin.External).Aggregate(Worst);
        }
        finally
        {
            _ = tracingRefOrigins.Remove(local);
        }
    }

    public bool IsOwnedSlot(Expression referent)
    {
        return OriginSurvey.Unwrapped(referent) switch
        {
            FieldReferenceExpression field => OwnedProvenance.IsOwned(field.Field),
            MemberAccessExpression { Member: FieldResult found } => OwnedProvenance.IsOwned(found.Field),
            MemberAccessExpression { Member: PropertyResult { Property.Modifiers: var modifiers } } => modifiers.IsRef,
            PropertyReferenceExpression { Property.Modifiers: var modifiers } => modifiers.IsRef,
            InvocationExpression { Signature.Modifiers.IsRef: true } or IndexExpression { Indexer.Modifiers.IsRef: true } => true,
            LocalReferenceExpression { Local: { IsRef: true } local } => ReferentsOf(local).Any(IsOwnedSlot),
            _ => false,
        };
    }

    public bool Escapes(LocalVariable local)
    {
        return survey.Escaped.Contains(local);
    }

    private bool InstanceIsOwn => Kind is ScopeKind.Local or ScopeKind.LocalReadonly;

    private Origin ThisOfClosure()
    {
        if(InstanceIsOwn)
        {
            return Origin.Own;
        }

        return capturesAreInputs ? Origin.External : enclosing!.This;
    }

    private Origin ThisOfMember()
    {
        if(InstanceIsOwn)
        {
            return Origin.Own;
        }

        return (Kind, Member) switch
        {
            (ScopeKind.Pure, Constructor or ConcreteType) => Origin.Own,
            (ScopeKind.Pure, Method method) when !assumeExternalThis && ReceiverLevel(Graphs, method, signatures) == ThisTier.Frozen => Origin.Frozen,
            _ => Origin.External,
        };
    }

    public ThisTier LevelOf(Method method)
    {
        return ReceiverLevel(Graphs, method, signatures);
    }

    public static ThisTier ReceiverLevel(FlowGraphs flowGraphs, Method method, Signatures? signatures = null)
    {
        return (signatures ?? flowGraphs.Check()?.Signatures)?.Of(method).Level ?? method.DeclaredThisTier ?? ThisTier.None;
    }

    private Origin OfLocal(LocalVariable local, bool asStorage = false)
    {
        if(!IsOwnBinding(local))
        {
            if(InstanceIsOwn)
            {
                return Origin.Own;
            }

            if(capturesAreInputs)
            {
                return !local.IsRef && IsCopy(local, asStorage) && ReadableCapture(local) && !(asStorage && ElementsWritten(local)) ? Origin.Frozen : Origin.External;
            }

            return enclosing!.OfLocal(local, asStorage);
        }

        return local switch
        {
            { Ownership: OwnershipKind.Owned } => Origin.Own,
            { Parameter: { } parameter } when LendingConvention.ByLocation(parameter) => Origin.External,
            _ when local.Ownership == OwnershipKind.Unrestricted && ResultTransfers.Payloads(local.Type).Count > 0
                && ResultTransfers.Discipline(local.Type) != SubstructuralDiscipline.None => Origin.Own,
            { Ownership: OwnershipKind.Frozen } when survey.Assigned.Contains(local) => Origin.External,
            { Ownership: OwnershipKind.Frozen } => survey.Leased.TryGetValue(local, out var lender) ? Worst(Origin.Frozen, Of(lender)) : Origin.Frozen,
            { IsRef: true, Parameter: null } => RefOrigin(local, asStorage),
            { IsRef: true } => Origin.External,
            { Parameter.IsFlattened: true } when local.Type is not ITupleType && survey.Assigned.Contains(local) => Origin.External,
            { Parameter.IsFlattened: true } => local.Type is ITupleType ? Origin.Own : Origin.Frozen,
            _ when IsCopy(local, asStorage) => Origin.Own,
            _ when survey.Bindings.TryGetValue(local, out var source) && !survey.Assigned.Contains(local) && !survey.Aliased.Contains(local) =>
                source.Narrowed ? Origin.External : ThroughHops(Of(source.Scrutinee), source.Hops),
            _ when fresh.Contains(local) => Origin.Own,
            _ => Origin.External,
        };
    }

    public Origin OfReferent(Expression referent, bool asStorage = false)
    {
        var (byRef, isStatic, receiver) = OriginSurvey.Unwrapped(referent) switch
        {
            InvocationExpression { Signature: { } method } call => (method.Modifiers.IsRef, method.Modifiers.IsStatic, call.Method is null ? call.Receiver : Operands.ReceiverOf(call)),
            IndexExpression { Indexer: { } indexer } index => (indexer.Modifiers.IsRef, false, index.Receiver),
            MemberAccessExpression { Member: PropertyResult { Property: var property } } access => (property.Modifiers.IsRef, property.Modifiers.IsStatic, access.Receiver),
            PropertyReferenceExpression { Property: var property } => (property.Modifiers.IsRef, property.Modifiers.IsStatic, null),
            _ => (false, false, null),
        };

        if(!byRef)
        {
            return asStorage ? OfStorage(referent) : Of(referent);
        }

        if(isStatic || Kind is ScopeKind.Readonly)
        {
            return Origin.External;
        }

        return Worst(receiver is null ? This : Of(receiver), Lent(OriginSurvey.Unwrapped(referent)));
    }

    private Origin Lent(Expression call)
    {
        var (arguments, parameters) = call switch
        {
            InvocationExpression invocation => (invocation.Arguments, invocation.Parameters),
            IndexExpression index => ([index.Index], null),
            _ => ([], null),
        };

        var origin = Origin.Own;

        for(var i = 0; i < arguments.Count; i++)
        {
            if(!IsUnchangeable(arguments[i].Type) || (parameters is not null && i < parameters.Count && parameters[i].Modifier.IsRef))
            {
                origin = Worst(origin, Of(arguments[i]));
            }
        }

        return origin;
    }

    private bool IsCopy(LocalVariable local, bool asStorage)
    {
        return (IsOwnCopy(local.Type) || (asStorage && HoldsElements(local.Type)))
            && !(Graphs.Tiers.Located(local) && Graphs.Tiers.IsLoan(local));
    }

    private static bool IsOwnCopy(IMistType type)
    {
        return ResultTransfers.Payloads(type).Count > 0 ? IsUnchangeable(type) : OwnedTypes.IsValue(type) && !IsView(type);
    }

    private Origin ThroughHops(Origin origin, IReadOnlyList<Hop> hops)
    {
        foreach(var (field, holderType) in hops)
        {
            origin = Through(Graphs, origin, field, holderType);
        }

        return origin;
    }
}