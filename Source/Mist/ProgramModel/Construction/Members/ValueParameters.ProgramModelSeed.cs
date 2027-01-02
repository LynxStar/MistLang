using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Members;

internal interface IValueParameterSink
{
    IReadOnlyList<IParameter> Parameters { get; }
    IMistType RejectSpread(ParameterNode node);
    ITypeParameter? FindPack(string name);
    IMistType SpreadTuple(ITypeParameter pack);
    TypeResolution ResolveType(TypeReferenceNode node);
    OwnershipKind Written(OwnershipSpecifierNode node);
    OwnershipKind Projection(IMistType subject);
    ParameterModifier Qualification(OwnershipKind mode);
    void Add(ParameterNode node, IMistType subject, bool failed, ParameterModifier modifier, bool flattened, bool refFirst);
    void Malformed(int index, string reason);
    void Demote(int index, int first);
    void NotLast(int index);
}

internal interface IParamsFacts
{
    bool Flattened(IParameter slot);
    bool IsError(IMistType subject);
    bool HasElement(IMistType subject);
    bool IsPack(IParameter slot);
    string Display(IMistType subject);
}

internal static class ValueParameters
{
    public static void Populate(ParameterListNode list, IValueParameterSink sink, IParamsFacts facts)
    {
        Declare(list.Parameter, sink);
        foreach(var node in list.Parameters)
        {
            Declare(node, sink);
        }

        Validate(sink, facts);
    }

    public static string? PackName(ParameterNode node)
    {
        if(node.ParamsModifier is null || node.Type.SingleTypeRefs.Length != 0)
        {
            return null;
        }

        if(node.Type.First is NamedSingleTypeRefSingleTypeRefNode named)
        {
            if(named.Pure is null && named.TypeArgs is null && named.ArrayRank is null
                && named.Optional is null && named.Name.IDENTIFIERs.Length == 0)
            {
                return named.Name.IDENTIFIER.Lexeme;
            }
        }

        return null;
    }

    public static TypeResolution Resolve(ParameterNode node, IValueParameterSink sink)
    {
        if(node.Type.First is SpreadSingleTypeRefSingleTypeRefNode)
        {
            return new TypeResolution(sink.RejectSpread(node), true);
        }

        if(PackName(node) is string name && sink.FindPack(name) is ITypeParameter pack)
        {
            return new TypeResolution(sink.SpreadTuple(pack));
        }

        return sink.ResolveType(node.Type);
    }

    public static void Declare(ParameterNode node, IValueParameterSink sink)
    {
        var resolution = Resolve(node, sink);
        var subject = resolution.Type;
        var isReadonly = node.Modifier is not null;
        var explicitRef = node.RefModifier is not null;
        var isRef = explicitRef;
        var ownership = OwnershipKind.Unrestricted;
        if(node.OwnershipSpecifier is SlotBorrowSpecifierParameterOwnershipSpecifierNode)
        {
            ownership = OwnershipKind.Borrowed;
            isRef = true;
        }
        else if(node.OwnershipSpecifier is WrittenOwnershipSpecifierParameterOwnershipSpecifierNode written)
        {
            ownership = sink.Written(written.Specifier);
        }

        if(ownership == OwnershipKind.Unrestricted)
        {
            if(subject is IQualifiedType qualified)
            {
                var mode = sink.Projection(qualified.ReferentType);
                if(mode is OwnershipKind.Borrowed or OwnershipKind.Frozen or OwnershipKind.ReadonlyRef)
                {
                    subject = qualified.ReferentType;
                    var projected = sink.Qualification(mode);
                    ownership = projected.Ownership;
                    isRef = isRef || projected.IsRef;
                    isReadonly = isReadonly || projected.IsReadonly;
                }
            }
            else if(sink.Projection(subject) == OwnershipKind.Owned)
            {
                ownership = OwnershipKind.Owned;
            }
        }

        var direction = ByRefDirection.None;
        if(isRef)
        {
            direction = ByRefDirection.Ref;
            if(isReadonly)
            {
                direction = ByRefDirection.In;
            }
        }

        var modifier = new ParameterModifier(isReadonly, isRef, ownership, direction, false);
        sink.Add(node, subject, resolution.IsFailed, modifier, node.ParamsModifier is not null,
            explicitRef && ownership != OwnershipKind.Unrestricted);
    }

    public static string? WhyMalformed(IParameter parameter, IParamsFacts facts)
    {
        if(!facts.Flattened(parameter))
        {
            return null;
        }

        var subject = parameter.Type;
        if(subject is not ITupleType && !facts.IsError(subject) && !facts.HasElement(subject))
        {
            return "its type '" + facts.Display(subject) + "' cannot collect a flat argument list";
        }

        if(parameter.Modifier.IsRef)
        {
            return "it is passed by reference, where the arguments it collects are values";
        }

        return null;
    }

    public static IReadOnlyList<int> Surplus(IReadOnlyList<IParameter> parameters, IParamsFacts facts)
    {
        var surplus = new List<int>();
        var seen = false;
        for(var i = 0; i < parameters.Count; i++)
        {
            if(facts.Flattened(parameters[i]))
            {
                if(seen)
                {
                    surplus.Add(i);
                }

                seen = true;
            }
        }

        return surplus;
    }

    public static void Validate(IValueParameterSink sink, IParamsFacts facts)
    {
        var parameters = sink.Parameters;
        var first = -1;
        for(var i = 0; i < parameters.Count; i++)
        {
            if(first < 0 && facts.Flattened(parameters[i]))
            {
                first = i;
            }

            if(WhyMalformed(parameters[i], facts) is string reason)
            {
                sink.Malformed(i, reason);
            }
        }

        foreach(var index in Surplus(parameters, facts))
        {
            sink.Demote(index, first);
        }

        if(first >= 0 && first < parameters.Count - 1 && !facts.IsPack(parameters[first])
            && WhyMalformed(parameters[first], facts) is null)
        {
            sink.NotLast(first);
        }
    }
}