using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.LoweredBodies;

/// <summary>
/// Which per-closing copy a body is being written for, read once from the scopes the emitter keeps while it prints
/// (MIST-4566). After <see cref="Read"/> the copy is a value: its type arguments go to the lowering as an argument, and
/// <see cref="Hidden"/> takes the emitter's scopes away while the lowered body is printed, so a printer that still
/// leaned on them would spell the shared declaration and fail to compile instead of passing by accident.
/// </summary>
internal sealed record ActiveCopy(ConstructedType? Type, IReadOnlyList<IMistType>? MethodArguments, TypeSubstitution Closing, string? Refusal)
{
    public bool IsCopy => Type is not null || MethodArguments is not null;

    public static ActiveCopy Read(Method method)
    {
        var instance = UnionSpecialization.Current();
        var arguments = UnionSpecialization.CopyOf(method);
        var closing = TypeSubstitution.ForReceiver(instance);
        if(arguments is not null)
        {
            closing = closing.Extend(UnionSpecialization.Closing(method, arguments));
        }

        return new ActiveCopy(instance, arguments, closing, Mismatch(method, instance, arguments, closing));
    }

    private static string? Mismatch(Method method, ConstructedType? instance, IReadOnlyList<IMistType>? arguments, TypeSubstitution closing)
    {
        if(Monomorph.InScope() is not null)
        {
            return "backend: per-width copy";
        }

        if(arguments is null && UnionSpecialization.CurrentMethod() is not null)
        {
            return "backend: body printed inside the copy of another method";
        }

        var inScope = new List<TypeParameter>(UnionSpecialization.ParametersOf(method));
        var declares = instance is null;
        for(var outer = method.DeclaringType; outer is not null; outer = outer.DeclaringType as MemberType)
        {
            declares |= ReferenceEquals(outer, instance?.Definition);
            inScope.AddRange(outer.TypeParametersList);
        }

        if(!declares)
        {
            return "backend: body printed inside the copy of another type";
        }

        return inScope.TrueForAll(parameter => TypeIdentity.Same(closing.Apply(parameter, interner: null), TypeNameEmitter.Closed(parameter)))
            ? null
            : "backend: the emitter closes a type parameter differently from the copy's own type arguments";
    }

    public static bool IsDeclared(ConstructedType closed)
    {
        for(var link = closed; link is not null; link = link.Enclosing)
        {
            if(link.Definition is not MemberType definition || definition.TypeParametersList.Exists(SlotRoutes.IsValueRouted)
                || (link.TypeArguments.Count > 0 && !UnionSpecialization.Specializes(definition)))
            {
                return false;
            }
        }

        return UnionSpecialization.IsPlanned(closed);
    }

    public string Describe()
    {
        var type = Type is null ? "" : TypeDisplay.Mist(Type);
        return MethodArguments is null ? type : $"{type}<{string.Join(", ", MethodArguments.Select(TypeDisplay.Mist))}>";
    }

    public static IDisposable Hidden()
    {
        return new Scopes(TypeNameEmitter.Unsubstituted(), UnionSpecialization.Outside());
    }

    private sealed class Scopes(IDisposable names, IDisposable copies) : IDisposable
    {
        public void Dispose()
        {
            copies.Dispose();
            names.Dispose();
        }
    }
}