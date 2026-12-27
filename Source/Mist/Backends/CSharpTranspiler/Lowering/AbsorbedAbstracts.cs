using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The abstracts a type answers in C#, which for a derived struct are its own and its ancestors', each closed as the
/// struct reaches it: flattening leaves C# no base to inherit an interface from, so the struct lists it and its absorbed
/// members fill it, unless <see cref="InheritedAbstracts"/> withholds it. An ancestor's derived <c>IClonable</c> is left
/// out, since it promises a copy of the ancestor where the struct's own <c>Clone</c> returns the struct. A class answers
/// only its own, C# inheriting the rest. An ancestor's <c>with</c> mapping answers its slot until a nearer struct that
/// lists the closing again fills it (<see cref="QualifiedAnswers.Qualifying"/>).
/// </summary>
internal static class AbsorbedAbstracts
{
    public static IReadOnlyList<IMistType> Declared(MemberType type)
    {
        return type is StructType { BaseType: not null } derived ? With(derived, InheritedAbstracts.HeldBy(derived)) : Offered(type);
    }

    public static IReadOnlyList<ConformanceDeclaration> Conformances(ConcreteType type)
    {
        return type is StructType { BaseType: not null } derived
            ? [.. derived.ConformancesList, .. InheritedAbstracts.HeldBy(derived).Select(each => each.Conformance).OfType<ConformanceDeclaration>()]
            : type.ConformancesList;
    }

    public static IEnumerable<IMistType> Conformed(ConcreteType type)
    {
        var inherited = type is StructType { BaseType: not null } derived ? InheritedAbstracts.HeldBy(derived) : [];
        return type.ConformancesList.Select(conformance => conformance.AbstractType)
            .Concat(inherited.Where(each => each.Conformance is not null).Select(each => each.Closing));
    }

    public static IReadOnlyList<MemberMapping> Mappings(ConcreteType type)
    {
        return [.. type.ConformancesList.SelectMany(conformance => conformance.Mappings), .. InheritedMappings(type)];
    }

    public static IReadOnlyList<MemberMapping> InheritedMappings(ConcreteType type)
    {
        if(type is not StructType { BaseType: not null } derived)
        {
            return [];
        }

        var held = InheritedAbstracts.HeldBy(derived).Select(each => each.Conformance).OfType<ConformanceDeclaration>().ToList();
        var mappings = new List<MemberMapping>();
        foreach(var (ancestor, _, chain) in ConformanceAnalyzer.ReceiverChain(derived))
        {
            mappings.AddRange(ancestor.ConformancesList
                .Where(conformance => held.Contains(conformance) && !ancestor.BaseAbstractTypes.Exists(listed => ContextKeys.Same(listed, conformance.AbstractType)))
                .SelectMany(conformance => conformance.Mappings)
                .Where(mapping => Answers(derived, ancestor, chain.Apply(mapping.Declarer, interner: null), mapping)));
        }

        return mappings;
    }

    private static bool Answers(StructType derived, ConcreteType ancestor, IMistType closing, MemberMapping mapping)
    {
        object slot = mapping is MethodMapping method ? method.Target : ((PropertyMapping)mapping).Target;
        var substitution = closing is ConstructedType constructed ? TypeSubstitution.ForReceiver(constructed) : TypeSubstitution.Empty;
        object? qualified = slot is Method target ? QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, derived, closing, target, substitution, interner: null)
            : QualifiedAnswers.Property(EmissionFlow.Graphs.Clones, derived, closing, (Property)slot, substitution, interner: null);
        return qualified is null && QualifiedAnswers.Qualifying(EmissionFlow.Graphs.Clones, derived, closing, slot, substitution, interner: null, writer: null).Any(link => ReferenceEquals(link.Type, ancestor));
    }

    public static bool AnswersByMapping(ConcreteType type, IMistType closing, Method slot, TypeSubstitution substitution, Method answer)
    {
        return ConformanceAnswers.Mapped(type, closing, slot, substitution, answer, interner: null) is { } mapping
            && (type is ClassType || Mappings(type).Contains(mapping));
    }

    public static bool AnswersExplicitly(ConcreteType type, IMistType closing, Method slot, TypeSubstitution substitution, Method answer)
    {
        return AnswersByMapping(type, closing, slot, substitution, answer)
            || QualifiedAnswers.Method(EmissionFlow.Graphs.Clones, type, closing, slot, substitution, interner: null) is not null;
    }

    public static bool Implements(MemberType type, IMistType closing, object member)
    {
        return InheritedAbstracts.Holds(type, closing) && QualifiedAnswers.IsAnswer(EmissionFlow.Graphs.Clones, type, closing, member);
    }

    public static IReadOnlyList<IMistType> WithWithheld(MemberType type)
    {
        return type is StructType { BaseType: not null } derived ? With(derived, InheritedAbstracts.Of(derived)) : Offered(type);
    }

    private static IReadOnlyList<IMistType> Offered(MemberType type)
    {
        return UnionSpecialization.Current() is { } copy && ReferenceEquals(copy.Definition, type)
            ? [.. type.BaseAbstractTypes.Where(listed => CopyingMembers.Conforms(type, listed, TypeSubstitution.ForReceiver(copy)))] : type.BaseAbstractTypes;
    }

    private static IReadOnlyList<IMistType> With(StructType derived, IReadOnlyList<InheritedAbstracts.Inherited> inherited)
    {
        return [.. derived.BaseAbstractTypes.Concat(inherited.Where(each => each.Conformance is null).Select(each => each.Closing))
            .DistinctBy(declared => declared.FullyQualifiedName, StringComparer.Ordinal)];
    }
}