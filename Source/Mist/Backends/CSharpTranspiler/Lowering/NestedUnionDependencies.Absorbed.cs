using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class NestedUnionDependencies
{
    /// <summary>
    /// The types the members a struct absorbs name that the struct cannot. The member was checked where it is declared,
    /// so the type is widened for the copy.
    /// </summary>
    private IEnumerable<IMistType> AbsorbedNames(ProgramModelClass model, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        var restricted = new Dictionary<MemberType, List<(object? Member, IMistType Type)>>(ReferenceEqualityComparer.Instance);
        foreach(var type in SourceTypes.Of(model).OfType<StructType>().Where(type => type.BaseType is not null))
        {
            var named = ConformanceAnalyzer.ReceiverChain(type).Skip(1).SelectMany(link => written(link.Type)
                .Select(each => (each.Member, Type: link.Substitution.Apply(each.Type, interner: null)))).ToList();
            if(named.Count == 0)
            {
                continue;
            }

            var absorbed = new StructFlattener(new DiagnosticBag()).Flatten(type).Methods.ToHashSet<object>(ReferenceEqualityComparer.Instance);
            IEnumerable<IMistType> owners = UnionSpecialization.Specializes(type) ? UnionSpecialization.InstancesOf(type) : [type];
            foreach(var owner in owners)
            {
                var closing = TypeSubstitution.ForReceiver(owner as ConstructedType);
                var places = Places(owner).ToList();
                var beyond = named.Where(each => each.Member is not Method method || method is Constructor || absorbed.Contains(method))
                    .SelectMany(each => Named(closing.Apply(each.Type, interner: null)))
                    .Where(each => IsRestricted(each) && !IsRespelled(each) && !Reaches(places, each) && !IsConfined(each, type));
                foreach(var each in beyond)
                {
                    yield return each;
                }
            }
        }

        List<(object? Member, IMistType Type)> written(ConcreteType ancestor)
        {
            if(!restricted.TryGetValue(ancestor, out var found))
            {
                IEnumerable<object> members = [.. ancestor.EnumerateDelegates(), .. ancestor.FieldsList, .. ancestor.PropertiesList, .. ancestor.IndexersList];
                found = [.. members.SelectMany(member => Written(member).Select(type => (Member: (object?)member, Type: type)))
                    .Concat(bodies.Value[ancestor].SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root).SelectMany(NamedTypes).Select(type => (root.Member, Type: type))))
                    .Where(each => Named(each.Type).Any(IsRestricted))];
                restricted.Add(ancestor, found);
            }

            return found;
        }
    }
}