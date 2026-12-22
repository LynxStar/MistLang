using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The abstracts a type answers in C#, which for a derived struct are its own and its ancestors', each closed as the
/// struct reaches it: flattening leaves C# no base to inherit an interface from, so the struct lists it and its absorbed
/// members fill it, unless <see cref="InheritedAbstracts"/> withholds it. An ancestor's derived <c>IClonable</c> is left
/// out, since it promises a copy of the ancestor where the struct's own <c>Clone</c> returns the struct. A class answers
/// only its own, C# inheriting the rest.
/// </summary>
internal static class AbsorbedAbstracts
{
    public static IReadOnlyList<IMistType> Declared(MemberType type)
    {
        return type is StructType { BaseType: not null } derived ? With(derived, InheritedAbstracts.HeldBy(derived)) : type.BaseAbstractTypes;
    }

    public static IReadOnlyList<ConformanceDeclaration> Conformances(ConcreteType type)
    {
        return type is StructType { BaseType: not null } derived
            ? [.. derived.ConformancesList, .. InheritedAbstracts.HeldBy(derived).Select(each => each.Conformance).OfType<ConformanceDeclaration>()]
            : type.ConformancesList;
    }

    public static IReadOnlyList<IMistType> WithWithheld(MemberType type)
    {
        return type is StructType { BaseType: not null } derived ? With(derived, InheritedAbstracts.Of(derived)) : type.BaseAbstractTypes;
    }

    private static IReadOnlyList<IMistType> With(StructType derived, IReadOnlyList<InheritedAbstracts.Inherited> inherited)
    {
        return [.. derived.BaseAbstractTypes.Concat(inherited.Where(each => each.Conformance is null).Select(each => each.Closing))
            .DistinctBy(declared => declared.FullyQualifiedName, StringComparer.Ordinal)];
    }
}