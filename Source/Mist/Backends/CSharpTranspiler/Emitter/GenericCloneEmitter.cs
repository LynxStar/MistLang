using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

// Closed generic slots can hold tuples or a declared Clone without IClonable; neither may take the unchanged fallback.
internal static class GenericCloneEmitter
{
    public static void EmitUnchangeability(ConcreteType owner, CSharpWriter writer, ref bool anyEmitted)
    {
        if(!CloneDemand.CopiesGenericSlots || owner is not ClassType
            || CloneDemand.Clones?.UnchangeableParameters(owner) is not { } parameters)
        {
            return;
        }

        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"private static bool __MistUnchangeable({TypeNames.Of("System.Func")}<{TypeNames.Of("System.Type")}, bool> judge)");
        using(writer.Block())
        {
            var checks = parameters.Select(parameter => $"judge(typeof({TypeNameEmitter.EmitUnannotated(parameter)}))");
            writer.WriteLine($"return {(parameters.Count == 0 ? "true" : string.Join(" && ", checks))};");
        }
    }

    public static bool NeedsHelper(IMistType type)
    {
        return type switch
        {
            TypeParameter => true,
            UnionType union => union.Constituents.Any(NeedsHelper),
            ITupleType tuple => tuple.ElementTypes.Any(NeedsHelper),
            TypeAlias { AliasedType: { } aliased } => NeedsHelper(aliased),
            RefinedType refined => NeedsHelper(refined.BaseType),
            _ => false,
        };
    }

    public static void Emit(ConcreteType owner, CSharpWriter writer)
    {
        var parameters = new HashSet<string>(StringComparer.Ordinal);

        for(MistType? enclosing = owner; enclosing is not null; enclosing = enclosing.DeclaringType)
        {
            if(enclosing is IHasTypeParameters generic)
            {
                parameters.UnionWith(generic.TypeParametersList.Select(parameter => parameter.Name));
            }
        }

        var parameter = "TValue";

        while(parameters.Contains(parameter))
        {
            parameter = "_" + parameter;
        }

        writer.WriteBlankLine();
        var source = $$"""
            private static TValue __CloneSlot<TValue>(TValue value)
            {
                if(value is null) return value;
                if(value is {{TypeNames.Of("Standard.IClonable")}}<TValue> clonable) return clonable.Clone();
                return (TValue)__CloneBox(value, typeof(TValue));
            }

            private static object __CloneBox(object value, {{TypeNames.Of("System.Type")}} declaredType)
            {
                if(value is null) return null;
                var type = {{TypeNames.Of("System.Nullable")}}.GetUnderlyingType(declaredType) ?? declaredType;
                var contract = typeof({{TypeNames.Of("Standard.IClonable")}}<>).MakeGenericType(type);
                if(contract.IsInstanceOfType(value))
                {
                    return __InvokeClone(contract.GetMethod("Clone"), value);
                }

                var method = type.GetMethod("Clone", {{TypeNames.Of("System.Reflection.BindingFlags")}}.Public | {{TypeNames.Of("System.Reflection.BindingFlags")}}.NonPublic | {{TypeNames.Of("System.Reflection.BindingFlags")}}.Instance, {{TypeNames.Of("System.Type")}}.EmptyTypes);
                if(method is not null) return __InvokeClone(method, value);
                if(type.IsValueType && value is {{TypeNames.Of("System.Runtime.CompilerServices.ITuple")}})
                {
                    foreach(var field in type.GetFields({{TypeNames.Of("System.Reflection.BindingFlags")}}.Public | {{TypeNames.Of("System.Reflection.BindingFlags")}}.Instance))
                    {
                        field.SetValue(value, __CloneBox(field.GetValue(value), field.FieldType));
                    }
                    return value;
                }

                if(__Unchangeable(type)) return value;
                throw new {{TypeNames.Of("System.InvalidOperationException")}}($"Cannot copy changeable generic slot of type '{type}'.");
            }

            private static object __InvokeClone({{TypeNames.Of("System.Reflection.MethodInfo")}} method, object value)
            {
                try { return method.Invoke(value, null); }
                catch({{TypeNames.Of("System.Reflection.TargetInvocationException")}} error) when(error.InnerException is { } cause)
                {
                    {{TypeNames.Of("System.Runtime.ExceptionServices.ExceptionDispatchInfo")}}.Capture(cause).Throw();
                    throw;
                }
            }

            private static bool __Unchangeable({{TypeNames.Of("System.Type")}} type)
            {
                if(type == typeof(string) || type.IsPrimitive || type.IsEnum) return true;
                var predicate = type.GetMethod("__MistUnchangeable", {{TypeNames.Of("System.Reflection.BindingFlags")}}.NonPublic | {{TypeNames.Of("System.Reflection.BindingFlags")}}.Static | {{TypeNames.Of("System.Reflection.BindingFlags")}}.DeclaredOnly);
                if(predicate is not null)
                {
                    {{TypeNames.Of("System.Func")}}<{{TypeNames.Of("System.Type")}}, bool> judge = __Unchangeable;
                    return (bool)predicate.Invoke(null, new object[] { judge });
                }
                if(!type.IsValueType) return false;
                foreach(var field in type.GetFields({{TypeNames.Of("System.Reflection.BindingFlags")}}.Public | {{TypeNames.Of("System.Reflection.BindingFlags")}}.NonPublic | {{TypeNames.Of("System.Reflection.BindingFlags")}}.Instance))
                {
                    if(!__Unchangeable(field.FieldType)) return false;
                }
                return true;
            }
            """;

        var intrinsicChecks = CloneDemand.UnchangeableIntrinsics.Select(type => $"type == typeof({TypeNameEmitter.Emit(type)})")
            .Prepend("type == typeof(string)").Distinct(StringComparer.Ordinal);
        source = source.Replace("type == typeof(string)", string.Join(" || ", intrinsicChecks), StringComparison.Ordinal);

        foreach(var line in source.Replace("TValue", parameter, StringComparison.Ordinal).Split('\n'))
        {
            writer.WriteLine(line);
        }
    }
}