using Mist.Backends.CSharpTranspiler.Lowering;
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
        writer.WriteLine("private static bool __MistUnchangeable(global::System.Func<global::System.Type, bool> judge)");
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
        var source = """
            private static TValue __CloneSlot<TValue>(TValue value)
            {
                if(value is null) return value;
                if(value is global::Standard.IClonable<TValue> clonable) return clonable.Clone();
                return (TValue)__CloneBox(value, typeof(TValue));
            }

            private static object __CloneBox(object value, global::System.Type declaredType)
            {
                if(value is null) return null;
                var type = global::System.Nullable.GetUnderlyingType(declaredType) ?? declaredType;
                var contract = typeof(global::Standard.IClonable<>).MakeGenericType(type);
                if(contract.IsInstanceOfType(value))
                {
                    return __InvokeClone(contract.GetMethod("Clone"), value);
                }

                var method = type.GetMethod("Clone", global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Instance, global::System.Type.EmptyTypes);
                if(method is not null) return __InvokeClone(method, value);
                if(type.IsValueType && value is global::System.Runtime.CompilerServices.ITuple)
                {
                    foreach(var field in type.GetFields(global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.Instance))
                    {
                        field.SetValue(value, __CloneBox(field.GetValue(value), field.FieldType));
                    }
                    return value;
                }

                if(__Unchangeable(type)) return value;
                throw new global::System.InvalidOperationException($"Cannot copy changeable generic slot of type '{type}'.");
            }

            private static object __InvokeClone(global::System.Reflection.MethodInfo method, object value)
            {
                try { return method.Invoke(value, null); }
                catch(global::System.Reflection.TargetInvocationException error) when(error.InnerException is { } cause)
                {
                    global::System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cause).Throw();
                    throw;
                }
            }

            private static bool __Unchangeable(global::System.Type type)
            {
                if(type == typeof(string) || type.IsPrimitive || type.IsEnum) return true;
                var predicate = type.GetMethod("__MistUnchangeable", global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Static | global::System.Reflection.BindingFlags.DeclaredOnly);
                if(predicate is not null)
                {
                    global::System.Func<global::System.Type, bool> judge = __Unchangeable;
                    return (bool)predicate.Invoke(null, new object[] { judge });
                }
                if(!type.IsValueType) return false;
                foreach(var field in type.GetFields(global::System.Reflection.BindingFlags.Public | global::System.Reflection.BindingFlags.NonPublic | global::System.Reflection.BindingFlags.Instance))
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