using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The types a newtype over another closing needs of that closing, whose C# class is not the one the newtype is nested in:
/// those the storage and methods it reaches are declared with, and those its own members name.
/// </summary>
internal sealed partial class NestedUnionDependencies
{
    private IEnumerable<IMistType> ReachedApart()
    {
        var declared = UnionSpecialization.ReachedApart()
            .SelectMany(member => Sites(Declaring(member)).SelectMany(site => Written(member).Select(type => site.Receiver.Apply(type, interner: null))))
            .SelectMany(Named);

        return declared.Concat(UnionSpecialization.ClonesApart().SelectMany(NamedApart));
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