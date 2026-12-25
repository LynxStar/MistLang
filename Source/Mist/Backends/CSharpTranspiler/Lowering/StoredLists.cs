using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The <c>Drop</c> calls a CLR list does not make. The CLR's own <c>List</c> stores every projection of <c>Standard.List</c>
/// and knows nothing of a discipline, so an operation that ends an element the Mist body would release takes that
/// release as one more argument, through an extension of the same name. Which elements are owed one is the rule a discarded
/// value follows (<see cref="EndedValues.Owes"/>), and a list of loans is owed none.
/// </summary>
internal static class StoredLists
{
    private const string Runtime = "MistList";

    [field: ThreadStatic]
    public static bool Used { get; private set; }

    public static void Reset()
    {
        Used = false;
    }

    public static bool Is(IMistType type)
    {
        return Definition(type) is { IsTargetStored: true };
    }

    public static bool IsMember(Method? method)
    {
        return method?.DeclaringType is ConcreteType { IsTargetStored: true };
    }

    public static IMistType? OwnedElement(IMistType type)
    {
        return Definition(type) is { IsTargetStored: true, IsOrdinaryProjection: false, ProjectionMode: OwnershipKind.Owned or OwnershipKind.Unrestricted }
            ? ClassType.DisciplineArgument(Present(type)) : null;
    }

    public static string? Ending(Method? method, IMistType? receiver)
    {
        if(receiver is null || !IsMember(method) || method is not { Name: "RemoveAt" or "Clear" or "Remove" or "Insert" })
        {
            return null;
        }

        return method.Name == "Insert" && Definition(receiver) is { ProjectionMode: OwnershipKind.Unrestricted } ? null : Release(receiver);
    }

    public static string? Store(IndexExpression target, string position, string value)
    {
        return target.Indexer is not null && Release(target.Receiver.Type) is { } release
            ? $".Set({position}, {value}, {release})" : null;
    }

    private static string? Release(IMistType list)
    {
        if(OwnedElement(list) is not { } element || !EndedValues.Owes(element))
        {
            return null;
        }

        var item = BodyEmitter.TemporaryName();
        var release = DropInsertion.EndChain(item, element, blocking: true);
        if(release.Length == 0)
        {
            return null;
        }

        Used = true;
        LifetimeLowering.RequireRuntime();
        return $"{BodyEmitter.StaticUnlessOwing(release)}{item} => {{ {release} }}";
    }

    private static ClassType? Definition(IMistType type)
    {
        return SlotLift.Definition(Present(type)) as ClassType;
    }

    private static IMistType Present(IMistType type)
    {
        var closed = BodyEmitter.Unaliased(type);
        return OptionalUnion.InnerType(closed) is { } inner ? BodyEmitter.Unaliased(inner) : closed;
    }

    public static void Emit(CSharpWriter writer)
    {
        var list = TypeNames.Of("System.Collections.Generic.List");
        var action = TypeNames.Of("System.Action");
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal static class {Runtime}");
        using(writer.Block())
        {
            member($"void RemoveAt<T>(this {list}<T> list, int index, {action}<T> end)",
                "var item = list[index];", "list.RemoveAt(index);", "end(item);");
            member($"bool Remove<T>(this {list}<T> list, T item, {action}<T> end)",
                "var index = list.IndexOf(item);", "if (index >= 0) { list.RemoveAt(index, end); }", "return index >= 0;");
            member($"void Clear<T>(this {list}<T> list, {action}<T> end)",
                "var items = list.ToArray();", "list.Clear();", $"{TypeNames.Of("MistOwnership")}.EndedEach(items, end);");
            member($"void Insert<T>(this {list}<T> list, int index, T item, {action}<T> end)",
                "try { list.Insert(index, item); }", "catch { end(item); throw; }");
            member($"T Set<T>(this {list}<T> list, {TypeNames.Of("System.Index")} index, T value, {action}<T> end)",
                "var at = index.GetOffset(list.Count);", "var item = list[at];", "list[at] = value;", "end(item);", "return value;");
        }

        void member(string signature, params string[] body)
        {
            writer.WriteLine($"public static {signature}");
            using(writer.Block())
            {
                foreach(var line in body)
                {
                    writer.WriteLine(line);
                }
            }
        }
    }
}