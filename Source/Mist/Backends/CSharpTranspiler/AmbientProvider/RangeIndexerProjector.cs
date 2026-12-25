using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.AmbientProvider;

internal static class RangeIndexerProjector
{
    public static void Project(MemberType owner, IMistType range, IMistType integer, TypeInterner interner)
    {
        if(TypeMemberLookup.Find(owner, LookupRequest.Member("Slice", MemberVisibility.InstanceOnly, null)) is not MethodGroupResult group)
        {
            return;
        }

        var methods = group.Methods.Where(method => method.IsProjectedRangeSlice).ToList();
        if(methods.Count == 0 || Indexability.Count(owner, scope: null) is not { } count || HasPublicRangeIndexer(owner, range))
        {
            return;
        }

        var position = new DefaultExpression(null!, integer);
        var choice = OverloadResolution.Select(methods, [position, position], null, [], interner, paths: group.Paths);
        if(choice.Selected is not { } method)
        {
            return;
        }

        owner.ProjectedRangeIndexer = new Indexer(choice.Substitution.Apply(method.ReturnType, interner),
            [new Parameter("range", range)], method.Modifiers)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { Accessibility = method.Modifiers.Accessibility },
            ProjectedSlice = new CountedSlice(count.Property, null, method)
            {
                CountLookup = count,
                MethodPath = group.Paths?.GetValueOrDefault(method),
            },
        };
    }

    private static bool HasPublicRangeIndexer(MemberType owner, IMistType range)
    {
        return Indexability.Indexers(owner).Any(indexer =>
            indexer.Modifiers is { Accessibility: Accessibility.Public, IsStatic: false }
            && indexer.ParametersList is [var parameter] && ReferenceEquals(parameter.Type, range));
    }
}