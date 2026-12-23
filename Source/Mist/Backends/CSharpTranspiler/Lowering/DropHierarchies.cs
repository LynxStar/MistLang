using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The classes whose <c>Drop</c>s override one another, which C# requires to return one type. One that is emitted async
/// makes a task of every other in its hierarchy, the synthesized ones included.
/// </summary>
internal sealed class DropHierarchies
{
    private readonly List<List<ConcreteType>> hierarchies;

    private readonly Dictionary<ConcreteType, Method> asynchronous = new(ReferenceEqualityComparer.Instance);

    public DropHierarchies(Model model)
    {
        hierarchies = [.. SourceTypes.Of(model).OfType<ClassType>().Where(DropInsertion.OwnsDrop)
            .GroupBy(Topmost, ReferenceEqualityComparer.Instance)
            .Select(hierarchy => hierarchy.ToList<ConcreteType>())
            .Where(hierarchy => hierarchy.Count > 1)];
    }

    public IEnumerable<(Method Drop, Method Other)> Linked()
    {
        foreach(var hierarchy in hierarchies)
        {
            var declared = Declared(hierarchy).ToList();
            foreach(var other in declared.Skip(1))
            {
                yield return (declared[0], other);
                yield return (other, declared[0]);
            }
        }
    }

    public void Settle(IReadOnlySet<object> promoted)
    {
        foreach(var hierarchy in hierarchies)
        {
            if(Declared(hierarchy).FirstOrDefault(drop => AsyncPromotion.EmitsAsync(drop, promoted)) is not { } drop)
            {
                continue;
            }

            foreach(var type in hierarchy)
            {
                asynchronous.Add(type, drop);
            }
        }
    }

    public Method? AsyncDropOf(ConcreteType type)
    {
        return asynchronous.GetValueOrDefault(type);
    }

    private static object Topmost(ConcreteType type)
    {
        while(DropInsertion.InheritedDrop(type) is { } inherited)
        {
            type = inherited;
        }

        return type;
    }

    private static IEnumerable<Method> Declared(IEnumerable<ConcreteType> hierarchy)
    {
        return hierarchy.Select(DropInsertion.DeclaredDrop).OfType<Method>();
    }
}