using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Flow;

internal sealed partial class FlowContent
{
    public DependentValue ValueOf(TypeParameter slot, Method? owner = null)
    {
        var parameter = slot.EnclosingParameter ?? slot;
        return new(parameter, Close(slot) as LiftedType, owner?.TypeParametersList.Contains(parameter) != true
            && parameter.DeclaringMethod is null && parameter.DeclaringType is not null);
    }

    public IMistType? ProjectedValue(Expression site)
    {
        if(site is PropertyReferenceExpression { Property.ProjectedParameter: { } parameter } bare)
        {
            return TypeSubstitution.ForPath(null, bare.BaseConstructions, interner).Apply(parameter, interner);
        }

        if(site is not MemberAccessExpression access || access.Member is not PropertyResult { Property.ProjectedParameter: { } slot } found)
        {
            return null;
        }

        var receiver = Ancestry.Unwrap(access.Receiver.Type);
        return TypeSubstitution.ForMember(receiver as ConstructedType, found, interner).Apply(slot, interner);
    }

    public static TypeParameter? CarrierSlot(SlotCapture capture)
    {
        return capture.Initializer is MemberAccessExpression { Member: TypeResult { Type: TypeParameter parameter } } ? parameter : null;
    }

    public static object? ImplicitBase(IMistType parent)
    {
        if(PurityJudge.DefinitionOf(parent) is not ClassType declared)
        {
            return null;
        }

        return declared.ConstructorsList.Exists(constructor => !constructor.Modifiers.IsStatic)
            ? declared.ConstructorsList.Find(constructor => !constructor.Modifiers.IsStatic && constructor.ParametersList.Count == 0)
            : declared;
    }

    private IEnumerable<ConstructionAction> Constructing(object node)
    {
        if(node is Constructor chain)
        {
            if(chain.ChainKind != ConstructorChainKind.None)
            {
                yield return new(chain.ChainKind == ConstructorChainKind.This ? ConstructionPhase.Sibling : ConstructionPhase.Base, chain);
            }

            if(chain.ChainKind != ConstructorChainKind.This && chain.DeclaringType is ConcreteType owner)
            {
                foreach(var slot in InstanceStorage.Of(owner).Where(slot => slot.Initializer is not null))
                {
                    yield return new(ConstructionPhase.Initializer, slot);
                }
            }

            yield return new(ConstructionPhase.Body, chain);
            yield break;
        }

        var site = (Expression)node;
        var type = Close(site.Type);
        var declaration = PurityJudge.DefinitionOf(type) as ConcreteType;
        var parameters = declaration?.TypeParametersList.Where(slot => slot.IsDependent && !slot.IsPack).ToArray() ?? [];
        foreach(var capture in SlotCapture.Of(site))
        {
            yield return new(ConstructionPhase.Capture, capture, capture.Value);
        }

        var arguments = (site.Type as ConstructedType)?.TypeArguments;
        foreach(var parameter in parameters)
        {
            if(arguments?.ElementAtOrDefault(parameter.Ordinal) is TypeParameter source)
            {
                yield return new(ConstructionPhase.Forward, parameter, source);
            }
        }

        if(site is DefaultExpression && OptionalUnion.IsOptional(PurityJudge.DefinitionOf(type)))
        {
            yield return new(ConstructionPhase.Absent, site);
            yield break;
        }

        var zero = site is DefaultExpression && declaration is StructType;
        yield return new(zero ? ConstructionPhase.Zero : ConstructionPhase.Construct, site);
        if(site is NewExpression { Arguments: [var initializer] } && declaration?.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName
            && arguments is [_, var length])
        {
            yield return new(ConstructionPhase.FillElements, initializer, length);
            yield break;
        }

        foreach(var parameter in parameters)
        {
            yield return new(ConstructionPhase.Install, parameter, arguments?.ElementAtOrDefault(parameter.Ordinal));
        }

        if(site is DefaultExpression && declaration?.DefaultBlock is { } block)
        {
            yield return new(ConstructionPhase.DefaultBlock, block);
            foreach(var entry in block.Entries)
            {
                yield return new(ConstructionPhase.Entry, entry);
            }
        }

        if(site is NewExpression creation)
        {
            foreach(var entry in creation.Initializer)
            {
                yield return new(ConstructionPhase.Entry, entry);
            }
        }
    }
}