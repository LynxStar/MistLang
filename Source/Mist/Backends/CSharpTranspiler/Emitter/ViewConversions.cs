using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The conversions of a generic type a program makes at a closing C# spells <c>dynamic</c>, where a cast applies no
/// operator. One into the type is emitted as a method and called on the class the closing names. As an operator from
/// <c>T</c> it would also take every object where <c>T</c> is <c>object</c>, and the runtime binder then converts the
/// receiver of each member called on the result. One out of the type gets a method the object's own class answers, named by how
/// many classes the declaring one derives from, so that a conversion a deriving class declares does not hide it.
/// </summary>
internal static class ViewConversions
{
    [ThreadStatic]
    private static HashSet<CastOperator>? made;

    public static IDisposable Enter(IEnumerable<object> nodes, IReadOnlyCollection<ConstructedType> closings)
    {
        var enclosing = made;
        made = null;
        var viewed = closings.Where(closing => TypeParameterOccurrences.BearsUnknown(closing) || TypeParameterReach.Carried(closing)
            .Any(parameter => !ReferenceEquals(TypeParameterReach.Declared(parameter).DeclaringType, closing.Definition))).Select(closing => closing.Definition).ToHashSet(ReferenceEqualityComparer.Instance);
        made = nodes.Select(node => node switch
        {
            ImplicitConversionExpression conversion => conversion.Operator,
            CastExpression cast => cast.Operator,
            _ => null,
        }).OfType<CastOperator>().Select(OperatorMethods.Declared).Where(cast => IsOwn(cast) && viewed.Contains(cast.DeclaringType!) && (Enters(cast) || Leaves(cast)))
            .ToHashSet<CastOperator>(ReferenceEqualityComparer.Instance);
        return new Scope(enclosing);
    }

    public static bool IsMethod(CastOperator cast)
    {
        return made is { Count: > 0 } && OperatorMethods.Declared(cast) is var declared && made.Contains(declared) && Enters(declared);
    }

    public static bool EnterStructs()
    {
        return made?.Any(cast => cast.DeclaringType is StructType && Enters(cast)) == true;
    }

    public static string Name(CastOperator cast)
    {
        return $"__mistConversion{((ConcreteType)cast.DeclaringType!).CastOperatorsList.IndexOf(OperatorMethods.Declared(cast))}";
    }

    public static string Enter(CastOperator cast, IMistType owner, string argument)
    {
        var parameter = TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(owner) as ConstructedType).Apply(OperatorMethods.Declared(cast).SourceParameter.Type, interner: null);
        var call = $"{TypeNameEmitter.EmitNamed(owner)}.{Name(cast)}({(IsSpelledLate(parameter) ? $"(object)({argument})" : argument)})";
        return IsSpelledLate(owner) ? $"(({TypeNameEmitter.Dynamic}){UnknownClosings.Mark(owner, call)})" : call;
    }

    public static string? Leave(CastOperator? cast, IMistType converted, IMistType? parameter, string argument)
    {
        return cast is not null && made is { Count: > 0 } && OperatorMethods.Declared(cast) is var declared && made.Contains(declared) && Leaves(declared)
            && IsSpelledLate(converted) && (parameter is null || OptionalUnion.InnerType(BodyEmitter.Unaliased(parameter)) is null)
                ? $"(({TypeNameEmitter.Emit(converted)}){UnknownClosings.Mark(converted, $"(({TypeNameEmitter.Dynamic})({argument})).{ExitName(declared)}()")})"
                : null;
    }

    public static void Emit(CastOperator cast, CSharpWriter writer)
    {
        if(made?.Contains(cast) == true && Leaves(cast))
        {
            var target = TypeNameEmitter.Emit(cast.TargetType);
            writer.WriteBlankLine();
            writer.WriteLine($"public {target} {ExitName(cast)}() => ({target})this;");
        }
    }

    private static string ExitName(CastOperator cast)
    {
        var depth = 0;
        for(var type = (cast.DeclaringType as ClassType)?.BaseType; type is not null; type = ((type is ConstructedType closing ? closing.Definition : type) as ClassType)?.BaseType)
        {
            depth++;
        }

        return $"{Name(cast)}_{depth}";
    }

    private static bool IsOwn(CastOperator cast)
    {
        return cast is { Modifiers.IsIntrinsic: false, CopiesClone: false, ClonesThrough: null, DeclaringType: ConcreteType { TypeParametersList.Count: > 0, OwesDeclarations: false } }
            && !OperatorMethods.Applies(cast) && !CastLowering.ByLocation(cast) && !AsyncOperators.Applies(cast);
    }

    private static bool Enters(CastOperator cast)
    {
        return IsSelf(cast.TargetType, cast.DeclaringType!)
            && (BodyEmitter.Unaliased(cast.SourceParameter.Type) is TypeParameter || !TypeParameterOccurrences.In(cast.SourceParameter.Type).Any());
    }

    private static bool Leaves(CastOperator cast)
    {
        return IsSelf(cast.SourceParameter.Type, cast.DeclaringType!) && TypeParameterOccurrences.In(cast.TargetType).Any();
    }

    private static bool IsSelf(IMistType type, MemberType declaring)
    {
        return BodyEmitter.Unaliased(type) is ConstructedType closing && ReferenceEquals(closing.Definition, declaring)
            && closing.TypeArguments.SequenceEqual(declaring.TypeParametersList, ReferenceEqualityComparer.Instance);
    }

    private static bool IsSpelledLate(IMistType type)
    {
        return TypeNameEmitter.Emit(type) == TypeNameEmitter.Dynamic || TypeNameEmitter.Closed(type) is UnknownType;
    }

    private sealed class Scope(HashSet<CastOperator>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            made = enclosing;
        }
    }
}