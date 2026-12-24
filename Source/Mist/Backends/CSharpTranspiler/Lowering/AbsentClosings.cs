using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Closings that differ only in whether a reference may be absent, as <c>string</c> and <c>string | void</c> do. C# writes
/// an absent reference as a null of the reference's own type, so it makes one type, and one static storage, of the two
/// (runtime-dependent-values Requirement 10.1). A type is split only where the program reads the storage of both
/// (<see cref="StaticStorageReach"/>). Its witness then holds, beside the lengths, the place of each optional C# drops:
/// the path of type argument positions that leads to it, since <c>(string?, string)</c> and <c>(string, string?)</c> hold
/// one optional each. A closing without one holds nothing, so it stays the shared witness.
/// </summary>
internal static class AbsentClosings
{
    private const string Runtime = "MistAbsence";

    public static bool IsErased(IMistType type)
    {
        return OptionalUnion.InnerType(BodyEmitter.Unaliased(type)) is { } inner && TypeNameEmitter.IsReferenceKind(inner);
    }

    public static bool Holds(IMistType type)
    {
        return IsErased(type) || BodyEmitter.Unaliased(type) switch
        {
            ConstructedType constructed => constructed.TypeArguments.Any(Holds) || (constructed.Enclosing is { } enclosing && Holds(enclosing)),
            UnionType union => union.Constituents.Any(Holds),
            ITupleType tuple => tuple.ElementTypes.Any(Holds),
            FunctionType function => function.ParameterTypes.Any(Holds) || Holds(function.ReturnType),
            _ => false,
        };
    }

    public static HashSet<TypeParameter> Split(ProgramModelClass model, LengthClosings fills)
    {
        var split = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        var declarations = SlotSensitivity.SourceDeclared(model).OfType<ConcreteType>()
            .Where(type => SlotSensitivity.HasHeldStatics(type) && InScope(type).Any(fills.MentionsAbsence)).ToList();

        if(declarations.Count == 0)
        {
            return split;
        }

        var reach = StaticStorageReach.Of(model, declarations);
        var written = model.TypeInterner.ConstructedTypes.Where(type => declarations.Exists(declaration => ReferenceEquals(declaration, type.Definition)));
        var read = StampInstantiations.Closings(model, [.. written]).Where(reach.Reads).ToList();

        foreach(var shared in read.GroupBy(Unannotated, StringComparer.Ordinal).Select(shared => shared.ToList()).Where(shared => shared.Count > 1))
        {
            split.UnionWith(InScope((MemberType)((ConstructedType)shared[0]).Definition).Where(parameter => shared
                .Select(closing => SlotRoutes.Argument(closing, parameter) is { } argument ? TypeNameEmitter.Emit(argument) : "")
                .Distinct(StringComparer.Ordinal).Skip(1).Any()));
        }

        return split;
    }

    public static string Place(string path)
    {
        return $"new {TypeNames.Of(Runtime)}(\"{path}\")";
    }

    public static string Within(string path, string places, bool isAbsent)
    {
        return isAbsent ? $"({TypeNames.Of(Runtime)}.At(\"{path}\", {places}))" : path.Length == 0 ? places : $"({TypeNames.Of(Runtime)}.Within(\"{path}\", {places}))";
    }

    public static void Emit(CSharpWriter writer)
    {
        var objects = $"{TypeNames.Of("System.Collections.Generic.IEnumerable")}<object>";
        var linq = TypeNames.Of("System.Linq.Enumerable");
        writer.WriteBlankLine();
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal readonly record struct {Runtime}(string Path)");

        using(writer.Block())
        {
            writer.WriteLine($"public static {objects} Within(string path, {objects} places) => {linq}.Select(places, place => place is {Runtime} absent ? new {Runtime}(path + absent.Path) : place);");
            writer.WriteBlankLine();
            writer.WriteLine($"public static {objects} At(string path, {objects} places) => {linq}.Prepend({linq}.Where(Within(path, places), place => !new {Runtime}(path).Equals(place)), new {Runtime}(path));");
        }
    }

    private static string Unannotated(IMistType closing)
    {
        using var oblivious = TypeNameEmitter.Oblivious();
        return TypeNameEmitter.Emit(closing);
    }

    private static IEnumerable<TypeParameter> InScope(MemberType type)
    {
        return (type.DeclaringType is MemberType enclosing ? InScope(enclosing) : []).Concat(type.TypeParametersList.Where(parameter => !parameter.IsDependent));
    }
}