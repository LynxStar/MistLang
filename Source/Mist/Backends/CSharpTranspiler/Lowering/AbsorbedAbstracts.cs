using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The abstracts a type answers in C#, which for a derived struct are its own and its ancestors', each closed as the
/// struct reaches it: flattening leaves C# no base to inherit an interface from, so the struct lists it and its absorbed
/// members fill it. An ancestor's derived <c>IClonable</c> is left out, since it promises a copy of the ancestor where
/// the struct's own <c>Clone</c> returns the struct. A class answers only its own, C# inheriting the rest.
/// </summary>
internal static class AbsorbedAbstracts
{
    public static IReadOnlyList<IMistType> Declared(MemberType type)
    {
        if(type is not StructType { BaseType: not null } derived)
        {
            return type.BaseAbstractTypes;
        }

        var inherited = StructFlattener.CollectAncestors(derived).Reverse().SelectMany(ancestor => ancestor.Definition.BaseAbstractTypes
            .Where(declared => !ReferenceEquals(declared, ancestor.Definition.DerivedCloneConformance))
            .Select(declared => TypeSubstitution.ForPath(receiver: null, ancestor.Path, interner: null).Apply(declared, interner: null)));

        return [.. derived.BaseAbstractTypes.Concat(inherited).DistinctBy(declared => declared.FullyQualifiedName, StringComparer.Ordinal)];
    }

    public static IReadOnlyList<ConformanceDeclaration> Conformances(ConcreteType type)
    {
        return type is StructType { BaseType: not null } derived
            ? [.. derived.ConformancesList, .. StructFlattener.CollectAncestors(derived).Reverse().SelectMany(ancestor => ancestor.Definition.ConformancesList)]
            : type.ConformancesList;
    }
}