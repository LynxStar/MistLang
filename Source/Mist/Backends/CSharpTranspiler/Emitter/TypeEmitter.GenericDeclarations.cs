using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeEmitter
{
    internal static string EmitTypeName(MemberType type)
    {
        var parameters = Parameters(type).Select(DependentCarrierNames.Parameter)
            .Concat(IsSpecializing(type) ? UnionSpecialization.OpenedIn(UnionSpecialization.Current()).Select(TypeNameEmitter.Emit) : []).ToList();

        if(parameters.Count == 0)
        {
            return CleanName(type);
        }

        var baseName = CleanName(type);
        return $"{baseName}<{string.Join(", ", parameters)}>";
    }

    /// <summary>
    /// The type's own name as a member of it writes it. C# looks a bare name up among inherited members first, so where
    /// a base declares a nested type of the same name, the bare name is that type through the base's own closing.
    /// </summary>
    internal static string EmitOwnName(ConcreteType type)
    {
        var name = EmitTypeName(type);
        return type.DeclaringType is DeclaredType declaring && InheritsTypeNamed(type) ? $"{TypeNameEmitter.Qualified(declaring)}.{name}" : name;
    }

    private static bool InheritsTypeNamed(ConcreteType type)
    {
        var seen = new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance);
        for(var written = type.BaseType; written is not null && Defaultability.DeclarationOf(written) is { } ancestor && seen.Add(ancestor); written = ancestor.BaseType)
        {
            if(ancestor.NestedTypes.Exists(nested => nested.Name == type.Name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The type parameters the C# declaration carries: those written in Mist, then the ones
    /// <see cref="SlotLift"/> adds for its own slots and for those its parameters reach. Appending keeps a written argument at the position it was
    /// written, so lifting a slot onto an already-generic abstract does not move <c>TIn</c>.
    /// </summary>
    internal static IReadOnlyList<TypeParameter> Parameters(MemberType type)
    {
        var lifted = SlotLift.Lifted(type);

        var declared = Monomorph.InScope() is { } monomorph && monomorph.Owns(type.TypeParametersList)
            ? monomorph.Parameters(type.TypeParametersList)
            : IsSpecializing(type) ? SlotAnchors.Own(type) : type.TypeParametersList;
        var carried = declared.Where(parameter => !SlotRoutes.IsValueRouted(parameter) || SlotRoutes.IsAnchored(parameter)).ToList();

        var reached = SlotLift.Synthesized(carried);
        return lifted.Count + reached.Count == 0 ? carried : [.. carried, .. lifted, .. reached];
    }

    /// <summary>
    /// The registered name is not a C# identifier, so nothing may emit it verbatim: a constructor takes
    /// this name and a declaration adds its parameters (<see cref="EmitTypeName"/>).
    /// </summary>
    internal static string CleanName(MemberType type)
    {
        return IdentifierSpelling.Of(DeclaredName(type));
    }

    internal static string DeclaredName(MemberType type)
    {
        // A specialization's name carries its arity, and every member that WRITES the type name
        // rather than referring to it -- a constructor above all -- has to use the same one.
        if(Monomorph.InScope() is { } monomorph && monomorph.Owns(type.TypeParametersList))
        {
            return MonomorphSet.SpecializedName(type.Name, monomorph.Widths);
        }

        if(IsSpecializing(type))
        {
            var instance = UnionSpecialization.Current()!;
            return NestedUnionPlacement.For(instance)?.Name ?? UnionSpecialization.Name(instance);
        }

        return MistType.StripArity(type.Name);
    }

    internal static IDisposable Specializing(ConstructedType instance)
    {
        var (substitution, reach) = SlotReach.OfSpecialized(instance);
        return new Both(UnionSpecialization.For(instance), TypeNameEmitter.Substituting(substitution), reach);
    }

    internal static IDisposable Specializing(Method method, IReadOnlyList<IMistType> arguments)
    {
        var (substitution, reach) = SlotReach.OfSpecialized(method, arguments);
        return new Both(UnionSpecialization.For(method, arguments), TypeNameEmitter.Substituting(substitution), reach);
    }

    internal static IDisposable? Copying(Method slot, Method? answer, IReadOnlyList<IMistType>? arguments)
    {
        if(arguments is null)
        {
            return null;
        }

        var (substitution, reach) = SlotReach.OfSpecialized(slot, arguments, answer);
        var closed = answer is null ? substitution : substitution.Extend(TypeSubstitution.ForMethod(answer, arguments));
        return new Both(UnionSpecialization.For(slot, arguments, answer), TypeNameEmitter.Substituting(closed), reach);
    }

    private static bool IsSpecializing(MemberType type)
    {
        return ReferenceEquals(UnionSpecialization.Current()?.Definition, type);
    }

    private sealed class Both(IDisposable first, IDisposable second, IDisposable? third = null) : IDisposable
    {
        public void Dispose()
        {
            third?.Dispose();
            second.Dispose();
            first.Dispose();
        }
    }
}