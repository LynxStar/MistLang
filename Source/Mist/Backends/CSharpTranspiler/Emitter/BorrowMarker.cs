using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class BorrowMarker
{
    private const string TypeName = "__Borrow";
    public static string Type => TypeNames.Of(ConstructorConstraintInterfaces.Namespace, TypeName);

    [field: ThreadStatic]
    public static bool Used { get; set; }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"namespace {ConstructorConstraintInterfaces.Namespace};");
        writer.WriteBlankLine();
        writer.WriteLine($"public readonly struct {TypeName}");
        using(writer.Block())
        {
        }
    }

    // C# cannot overload ref against ref readonly. Mark each ambiguous borrow position so the
    // bound overload stays distinct even for constructors and for signatures with multiple refs.
    public static string? Name(Parameter parameter, Method? method)
    {
        if(method is null || !ArgumentKeywords.BorrowsByRef(parameter, method))
        {
            return null;
        }

        var declaration = AsyncPromotion.Declaration(method);
        var index = declaration.ParametersList.IndexOf(parameter);
        if(index < 0 || !Peers(declaration).Any(other => other.Name == declaration.Name
            && other.TypeParametersList.Count == declaration.TypeParametersList.Count
            && other.ParametersList.Count == declaration.ParametersList.Count
            && other.ParametersList[index].Modifier.IsRef))
        {
            return null;
        }

        var name = $"__borrow{index}";
        while(declaration.ParametersList.Exists(candidate => candidate.Name == name)
            || declaration.TypeParametersList.Exists(candidate => candidate.Name == name)
            || declaration.ContextBindingsList.Exists(binding => binding.Identifier == name))
        {
            name += "_";
        }

        return name;
    }

    private static IEnumerable<Method> Peers(Method method)
    {
        if(method is Constructor { DeclaringType: ConcreteType owner })
        {
            return owner.ConstructorsList;
        }

        return method.DeclaringBlock?.MethodsList ?? method.DeclaringType?.MethodsList ?? [];
    }
}