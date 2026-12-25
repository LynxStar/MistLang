using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The types a newtype needs of a C# class it is not nested in: those its own members name where the source's declaration could
/// (newtypes spec Requirement 3.5), and those the storage and methods it reaches in another closing are declared with.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private IEnumerable<IMistType> ReachedApart(ProgramModelClass model)
    {
        var declared = UnionSpecialization.ReachedApart()
            .SelectMany(member => Sites(Declaring(member)).SelectMany(site => Written(member).Select(type => site.Receiver.Apply(type, interner: null))))
            .SelectMany(Named);

        return declared.Concat(model.TypesByFQN.Values.OfType<ConcreteType>().Where(type => type.Scope.Parent is CloneScope).SelectMany(NamedApart));
    }

    private IEnumerable<IMistType> NamedApart(ConcreteType clone)
    {
        var written = NestedUnionPlacement.SignatureTypes(clone, exposedOnly: false)
            .Concat(SourceBodies.OfMembers(clone).SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root)).SelectMany(NamedOrReferenced))
            .Distinct().ToList();

        return Sites(clone).SelectMany(site =>
        {
            var places = site.Places.Select(place => site.Receiver.Apply(place, interner: null)).ToList();
            return written.Select(type => site.Receiver.Apply(type, interner: null)).SelectMany(Named).Where(type => !Reaches(places, type));
        });
    }

    private static IEnumerable<IMistType> NamedOrReferenced(object node)
    {
        return node is TypeReferenceExpression reference ? [reference.ReferencedType] : NamedTypes(node);
    }

    private static MemberType Declaring(object member)
    {
        return (member switch
        {
            Field field => field.DeclaringType,
            Property property => property.DeclaringType,
            _ => ((Method)member).DeclaringType,
        })!;
    }
}