using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

    public static string RuntimeType()
    {
        Used = true;
        LifetimeLowering.RequireRuntime();
        return TypeNames.Of(Runtime);
    }

    public static bool Is(IMistType type)
    {
        return Storage(type) is not null;
    }

    public static bool IsMember(Method? method)
    {
        return method?.DeclaringType is ConcreteType { IsTargetStored: true };
    }

    public static IMistType? LentCallbackElement(Method? method, IMistType? callback)
    {
        return IsMember(method) && method is { Name: "FindAll" or "ForEach" }
            && callback is not null && DelegateShape.Of(callback)?.ParameterTypes is [var element] && LocalLifetimes.IsRelevant(element)
            ? element : null;
    }

    public static (IMistType Callback, IMistType Element)? LentCallback(FunctionReferenceExpression reference)
    {
        return reference.Type is IFunctionType { ParameterTypes: [var callback] }
            && LentCallbackElement(reference.Method, callback) is { } element ? (callback, element) : null;
    }

    public static string CallbackAdapter(Method method, IMistType element, IMistType callback)
    {
        var adapter = method.Name == "ForEach" ? "LendAction" : "LendPredicate";
        return $"{ConstructionLowering.Runtime()}.{adapter}<{TypeNameEmitter.Emit(element)}, {TypeNameEmitter.Emit(callback)}>";
    }

    public static IMistType? OwnedElement(IMistType type)
    {
        return Storage(type) is { } list && SlotLift.Definition(list) is ClassType
        { IsOrdinaryProjection: false, ProjectionMode: OwnershipKind.Owned or OwnershipKind.Unrestricted }
                ? ClassType.DisciplineArgument(list) : null;
    }

    public static IMistType? Receiver(Expression? receiver)
    {
        return receiver is null or ThisExpression ? BodyEmitter.ImplicitReceiver ?? receiver?.Type : receiver.Type;
    }

    public static (IMistType Storage, string Release)? Ending(Method? method, IMistType? receiver)
    {
        if(receiver is null || !IsMember(method) || method is not { Name: "RemoveAt" or "Clear" or "Remove" or "Insert" }
            || Storage(receiver) is not { } list)
        {
            return null;
        }

        return (method.Name != "Insert" || SlotLift.Definition(list) is not ClassType { ProjectionMode: OwnershipKind.Unrestricted })
            && Release(list) is { } release ? (list, release) : null;
    }

    public static string? Store(IndexExpression target, string position, string value)
    {
        return target.Indexer?.DeclaringType is ConcreteType { IsTargetStored: true } && Release(Receiver(target.Receiver)!) is { } release
            ? $".Set({position}, {value}, {release})" : null;
    }

    private static string? Release(IMistType list)
    {
        if(OwnedElement(list) is not { } element || (!EndedValues.Owes(element) && !(Is(element) && DropInsertion.Releases(element))))
        {
            return null;
        }

        var item = BodyEmitter.TemporaryName();
        var release = DropInsertion.EndChain(item, element, blocking: true);
        if(release.Length == 0)
        {
            return null;
        }

        _ = RuntimeType();
        return $"{BodyEmitter.StaticUnlessOwing(release)}{item} => {{ {release} }}";
    }

    internal static IMistType? Storage(IMistType type, HashSet<IMistType>? seen = null)
    {
        type = Present(type);
        var definition = SlotLift.Definition(type);
        if(definition is ClassType { IsTargetStored: true })
        {
            return type;
        }

        if(definition is ClassType { BaseType: { } parent })
        {
            return Storage(type is ConstructedType closing ? TypeSubstitution.ForReceiver(closing).Apply(parent, interner: null) : parent, seen);
        }

        if(definition is TypeParameter parameter && (seen ??= []).Add(parameter))
        {
            return parameter.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => Storage(constraint.ConstraintType, seen)).FirstOrDefault(list => list is not null);
        }

        return null;
    }

    private static IMistType Present(IMistType type)
    {
        var closed = BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
        return OptionalUnion.InnerType(closed) is { } inner ? BodyEmitter.Unaliased(inner) : closed;
    }

    public static void Emit(CSharpWriter writer)
    {
        var list = TypeNames.Of("System.Collections.Generic.List");
        var action = TypeNames.Of("System.Action");
        var ownership = TypeNames.Of("MistOwnership");
        writer.WriteLine("#nullable enable annotations");
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal static class {Runtime}");
        using(writer.Block())
        {
            writer.WriteLine("internal interface IEnds { void End(); }");
            member($"void End<T>({list}<T>? list, {action}<T> end)",
                "if (list is IEnds derived) { derived.End(); }",
                $"else if (list is not null) {{ {ownership}.EndedEach(list.ToArray(), end); }}");
            member($"void RemoveAt<T>(this {list}<T> list, int index, {action}<T> end)",
                "var item = list[index];", "list.RemoveAt(index);", "end(item);");
            member($"bool Remove<T>(this {list}<T> list, T item, {action}<T> end)",
                "var index = list.IndexOf(item);", "if (index >= 0) { list.RemoveAt(index, end); }", "return index >= 0;");
            member($"void Clear<T>(this {list}<T> list, {action}<T> end)",
                "var items = list.ToArray();", "list.Clear();", $"{ownership}.EndedEach(items, end);");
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