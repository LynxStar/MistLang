using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class NestedUnionDependencies
{
    private readonly Dictionary<StructType, (ConcreteType Ancestor, IMistType Hidden)> confined = new(ReferenceEqualityComparer.Instance);

    public void ReportConfinedStructs(DiagnosticBag diagnostics)
    {
        foreach(var (type, (ancestor, hidden)) in confined)
        {
            if(type.DeclarationNode is { } node)
            {
                diagnostics.ReportAtNodeTyped(BackendDiagnostics.ConfinedStructBase, node, null, DiagnosticSnapshot.Type(type, type.Name),
                    DiagnosticSnapshot.Type(ancestor, ancestor.Name), DiagnosticSnapshot.Type(hidden, hidden.Name));
            }
        }
    }

    /// <summary>
    /// The types the members a struct absorbs name that the struct cannot. The member was checked where it is declared,
    /// so the type is widened for the copy. A type nothing can widen confines the struct instead, since C# then refuses the
    /// copy wherever the struct is declared outside that type's reach.
    /// </summary>
    private IEnumerable<IMistType> AbsorbedNames(ProgramModelClass model, Lazy<ILookup<MistType?, SourceRoot>> bodies)
    {
        var restricted = new Dictionary<MemberType, List<(object? Member, IMistType Type)>>(ReferenceEqualityComparer.Instance);
        foreach(var type in EmittedSources.Types(model).OfType<StructType>().Where(type => type.BaseType is not null))
        {
            var named = ConformanceAnalyzer.ReceiverChain(type).Skip(1).SelectMany(link => written(link.Type)
                .Select(each => (Ancestor: link.Type, each.Member, Type: link.Substitution.Apply(each.Type, interner: null)))).ToList();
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
                    .SelectMany(each => Named(closing.Apply(each.Type, interner: null)).Select(name => (each.Ancestor, Name: name)))
                    .Where(each => IsRestricted(each.Name) && !IsRespelled(each.Name) && !Reaches(places, each.Name));
                foreach(var (ancestor, name) in beyond)
                {
                    if(IsConfined(name, type))
                    {
                        _ = confined.TryAdd(type, (ancestor, name));
                    }
                    else
                    {
                        yield return name;
                    }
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