using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Members;

internal interface IMethodReturnFacts
{
    ITypeParameter? DisciplineSlot(IMistType definition);
    IMistType? DisciplineArgument(IMistType subject);
    OwnershipKind? ProjectedOwnership(IMistType subject);
    OwnershipKind? ProjectionMode(IMistType definition);
    IMistType Unprojected(IMistType definition);
    IMistType? OptionalInner(IMistType subject);
    IMistType? ArrayElement(IMistType subject);
    bool IsOwned(IMistType subject);
    bool Same(IMistType left, IMistType right);
    bool IsRelocation(IMemberType? owner, string name, MemberModifiers modifiers);
}

internal readonly struct MethodReturn
{
    public OwnershipKind Ownership { get; }
    public int? Lender { get; }
    public bool RefusesLoan { get; }

    public MethodReturn(OwnershipKind ownership, int? lender, bool refusesLoan)
    {
        Ownership = ownership;
        Lender = lender;
        RefusesLoan = refusesLoan;
    }
}

internal static class MethodReturns
{
    public static MethodReturn Plan(MethodDeclarationNode node, OwnershipKind written, IMemberType? owner, MemberModifiers modifiers,
        IMistType declared, IMistType returned, IReadOnlyList<IParameter> parameters, bool hasBody, IMethodReturnFacts facts)
    {
        if(node.Loan is ReturnLoanNode loan)
        {
            var source = IndexOf(loan.Source.Lexeme, parameters);
            var relocates = facts.IsRelocation(owner, node.Name.Lexeme, modifiers);
            var ownership = written;
            if(node.ReturnOwnership is null)
            {
                ownership = OwnershipKind.Owned;
                if(source >= 0 && (relocates || facts.Same(returned, parameters[source].Type)))
                {
                    ownership = OwnershipKind.Borrowed;
                }
            }

            if((source == 0 && relocates)
                || (source >= 0 && hasBody && !modifiers.IsAsync && Lends(parameters[source], ownership, returned, facts)))
            {
                return new MethodReturn(ownership, source, false);
            }

            return new MethodReturn(ownership, null, true);
        }

        if(node.ReturnOwnership is not null)
        {
            return new MethodReturn(written, null, false);
        }

        if(modifiers.IsStatic && FactorySlot(owner, returned, facts) is ITypeParameter slot)
        {
            return new MethodReturn(OwnershipKind.Owned, FactoryLender(slot, parameters, facts), false);
        }

        if(facts.ProjectedOwnership(facts.OptionalInner(declared) ?? declared) is OwnershipKind.Owned)
        {
            return new MethodReturn(OwnershipKind.Owned, null, false);
        }

        return new MethodReturn(written, null, false);
    }

    public static ITypeParameter? FactorySlot(IMemberType? owner, IMistType returned, IMethodReturnFacts facts)
    {
        if(owner is IClassType holder && returned is IConstructedType constructed && constructed.Definition is IClassType definition
            && facts.DisciplineSlot(holder) is ITypeParameter slot
            && ReferenceEquals(facts.Unprojected(holder), facts.Unprojected(definition))
            && ReferenceEquals(facts.DisciplineArgument(returned), slot) && facts.IsOwned(returned))
        {
            return slot;
        }

        return null;
    }

    public static int? FactoryLender(ITypeParameter slot, IReadOnlyList<IParameter> parameters, IMethodReturnFacts facts)
    {
        if(facts.ProjectedOwnership(slot) is OwnershipKind mode && IsLease(mode))
        {
            var lender = -1;
            for(var i = 0; i < parameters.Count; i++)
            {
                if(ReferenceEquals(parameters[i].Type, slot))
                {
                    if(lender >= 0)
                    {
                        return null;
                    }

                    lender = i;
                }
            }

            if(lender >= 0 && Qualifies(parameters[lender].Modifier, mode))
            {
                return lender;
            }
        }

        return null;
    }

    private static int IndexOf(string name, IReadOnlyList<IParameter> parameters)
    {
        for(var i = 0; i < parameters.Count; i++)
        {
            if(parameters[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool Lends(IParameter source, OwnershipKind ownership, IMistType returned, IMethodReturnFacts facts)
    {
        if(source.Modifier.IsRef || source.Modifier.Ownership is not OwnershipKind.Borrowed)
        {
            return false;
        }

        if(ownership is not OwnershipKind.Owned && !(ownership is OwnershipKind.Borrowed && facts.Same(returned, source.Type)))
        {
            return false;
        }

        if(facts.IsOwned(returned))
        {
            return true;
        }

        return returned is IConstructedType constructed
            && facts.ProjectionMode(constructed.Definition) is OwnershipKind mode && IsLease(mode);
    }

    private static bool IsLease(OwnershipKind mode)
    {
        return mode is OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef;
    }

    private static bool Qualifies(ParameterModifier written, OwnershipKind mode)
    {
        if(mode is OwnershipKind.ReadonlyRef)
        {
            return written.Equals(new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In, false));
        }

        return written.Equals(new ParameterModifier(false, false, mode, ByRefDirection.None, false));
    }
}