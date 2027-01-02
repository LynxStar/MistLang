using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed partial class ScopeResolver : IArrayTypes
{
    private static ArrayRankSuffixNode? GetArrayRank(SingleTypeRefNode singleRef)
    {
        return ArrayRankResolution.RankOf(singleRef);
    }

    /// <summary>
    /// A method with no result asks for a task of void rather than a second task type, void being
    /// the unit value here.
    /// </summary>
    public IMistType ConstructTask(IMistType result)
    {
        return ConstructTask(WellKnownTypes.TaskGeneric, result);
    }

    /// <summary>
    /// The same construction over either task kind. They differ in what they promise about
    /// allocation and in nothing this layer cares about, so the caller names which.
    /// </summary>
    public IMistType ConstructTask(WellKnownType kind, IMistType result)
    {
        var definition = LookupWellKnown(kind);

        return definition is ErrorType
            ? definition
            : context.ProgramModel.TypeInterner.GetOrCreateConstructedType(definition, new[] { result })
            ;
    }

    public IMistType ConstructArray(IMistType elementType, int? length)
    {
        return ArrayRankResolution.ArrayOf(elementType, length, this);
    }

    public IMistType ConstructLengthIndexed(WellKnownType definition, IMistType elementType, IMistType? length)
    {
        return ArrayRankResolution.Construct(LookupWellKnown(definition), elementType, length, this);
    }

    private IMistType ResolveArrayType(SingleTypeRefNode singleRef, IMistType elementType, Scope scope)
    {
        return ArrayRankResolution.Resolve(singleRef, elementType, new ArraySite(this, scope));
    }

    private IMistType ResolveSpread(SpreadSingleTypeRefSingleTypeRefNode spread, Scope scope)
    {
        return ArrayRankResolution.Spread(spread, new ArraySite(this, scope));
    }

    private IMistType ReportUnsupported(SingleTypeRefNode node)
    {
        return ArrayRankResolution.Unsupported(node, this);
    }

    IMistType IArrayTypes.ArrayDefinition()
    {
        return LookupWellKnown(WellKnownTypes.Array);
    }

    IMistType IArrayTypes.Lift(int length)
    {
        return LiftInt(length);
    }

    IMistType IArrayTypes.UnknownLength()
    {
        // The length slot's domain may still be unresolved when an array first needs it.
        return Interner.GetOrCreateUnknownValue(LookupWellKnown(WellKnownTypes.Int32));
    }

    IMistType IArrayTypes.Intern(IMistType definition, IMistType element, IMistType length)
    {
        return Interner.GetOrCreateConstructedType(definition, new IMistType[] { element, length });
    }

    bool IArrayTypes.IsError(IMistType type)
    {
        return type is ErrorType;
    }

    IMistType IArrayTypes.IntDomain()
    {
        return LookupWellKnown(WellKnownTypes.Int32);
    }

    IMistType IArrayTypes.Unrefined(IMistType domain)
    {
        return ConversionRelation.Unrefined(domain);
    }

    IMistType IArrayTypes.ParameterLength(IParameter parameter, IMistType domain, QualifiedIdentifierNode name)
    {
        return new ParameterValue((Parameter)parameter, domain, name);
    }

    IMistType IArrayTypes.NotReadonly(IParameter parameter, QualifiedIdentifierNode name)
    {
        ReportResolutionFailure(ProgramModelDiagnostics.ReturnLengthNotReadonly, name, null, new NameValue(parameter.Name));
        return ErrorType.Instance;
    }

    IMistType IArrayTypes.UnsupportedType(SingleTypeRefNode node)
    {
        ReportResolutionFailure(ProgramModelDiagnostics.UnknownTypeRefNode, node, null, new NameValue(node.GetType().Name));
        return ErrorType.Instance;
    }
}