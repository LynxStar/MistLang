using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.ClosedDeclarations;

internal sealed class NodeCopies
{
    private static readonly ConditionalWeakTable<object, object> Originals = new();
    private readonly Dictionary<Type, FieldInfo[]> fields = [];

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "MemberwiseClone")]
    private static extern object ShallowCopy(object node);

    public static T Original<T>(T node) where T : class
    {
        return Originals.TryGetValue(node, out var source) ? (T)source : node;
    }

    public static object Copy(object source)
    {
        var copy = ShallowCopy(source);
        Originals.Add(copy, Original(source));
        return copy;
    }

    public static bool IsNode(object value)
    {
        return value is not (Scope or MistAssembly or Mist.ProgramModel.Model.ProgramModel)
            && value.GetType().Namespace?.StartsWith("Mist.ProgramModel.Model", StringComparison.Ordinal) == true;
    }

    public FieldInfo[] Fields(object node)
    {
        var type = node.GetType();
        if(!fields.TryGetValue(type, out var known))
        {
            var all = new List<FieldInfo>();
            for(var current = type; current != typeof(object) && current is not null; current = current.BaseType)
            {
                all.AddRange(current.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .Where(field => !field.FieldType.IsValueType));
            }

            fields[type] = known = [.. all];
        }

        return known;
    }

    public void Set(object node, string name, object value)
    {
        Fields(node).Single(field => field.Name == name || field.Name == $"<{name}>k__BackingField").SetValue(node, value);
    }

    public static object Map(object value, Func<object, object> map)
    {
        if(value is not IList items)
        {
            return map(value);
        }

        IList? result = null;
        for(var i = 0; i < items.Count; i++)
        {
            if(items[i] is not { } item || !IsNode(item))
            {
                continue;
            }

            var next = map(item);
            if(ReferenceEquals(item, next))
            {
                continue;
            }

            if(result is null)
            {
                var element = items.GetType().GetInterfaces().First(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IList<>)).GenericTypeArguments[0];
                result = items is Array ? (IList)Array.CreateInstance(element, items.Count)
                    : (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(element), items.Count)!;
                foreach(var previous in items)
                {
                    if(result is not Array)
                    {
                        _ = result.Add(previous);
                    }
                }

                if(result is Array array)
                {
                    items.CopyTo(array, 0);
                }
            }

            result[i] = next;
        }

        return result ?? items;
    }
}