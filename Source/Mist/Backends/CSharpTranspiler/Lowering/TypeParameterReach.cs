using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static class TypeParameterReach
{
    private enum Reach
    {
        All,
        Carried,
        GlobalUnion,
    }

    public static IReadOnlyList<TypeParameter> Collect(IMistType type)
    {
        return Collect(type, Reach.All);
    }

    /// <summary>
    /// The parameters a C# spelling of the type still carries: a value-routed parameter leaves the C#
    /// type parameter list, and so does whatever stands in a value-routed slot of a closing, so neither
    /// makes the spelling open or distinguishes one instantiation's spelling from another's.
    /// A carrier emitted at global scope also needs the arguments of any implicit enclosing type.
    /// </summary>
    public static IReadOnlyList<TypeParameter> Carried(IMistType type)
    {
        return Collect(type, Reach.Carried);
    }

    public static TypeParameter Written(TypeParameter parameter)
    {
        return parameter is SettledParameter settled ? settled.Written : parameter;
    }

    public static TypeParameter Declared(TypeParameter parameter)
    {
        return parameter switch
        {
            PackElementType element => element.Pack,
            SettledParameter settled => settled.Written,
            _ => parameter,
        };
    }

    public static TypeParameter Source(TypeParameter parameter)
    {
        var declared = Declared(parameter);
        var source = declared is AssociatedType { Arguments.Count: 0 } slot ? slot.Receiver : declared;
        return source.EnclosingParameter ?? source;
    }

    public static IReadOnlyList<TypeParameter> Spelled(IMistType type)
    {
        return Collect(type, Reach.GlobalUnion);
    }

    /// <summary>
    /// The parameters a copy emitted per instantiation still carries. The copy stands where its declaration
    /// does, so a type nested in a generic that does not enclose the declaration is spelled there with its
    /// enclosing arguments, and leaves the copy open while they are.
    /// </summary>
    public static IReadOnlyList<TypeParameter> Copied(MistType? declaring, IReadOnlyList<IMistType> arguments)
    {
        var around = Around(declaring);
        return [.. arguments.SelectMany(argument => Carried(argument).Union(Spelled(argument).Except(around)))];
    }

    public static IReadOnlyList<TypeParameter> Around(MistType? declaring)
    {
        var found = new List<TypeParameter>();
        CollectEnclosingParameters(declaring, found, []);
        return found;
    }

    private static IReadOnlyList<TypeParameter> Collect(IMistType type, Reach reach)
    {
        var found = new List<TypeParameter>();
        Collect(type, found, [], reach);
        return found;
    }

    private static void Collect(
        IMistType type, List<TypeParameter> found, HashSet<(IMistType, Reach)> seen, Reach reach)
    {
        if(!seen.Add((type, reach)))
        {
            return;
        }

        switch(type)
        {
            case TypeParameter parameter:
                if(reach == Reach.All || !SlotRoutes.IsValueRouted(parameter))
                {
                    found.Add(parameter);
                }

                break;

            case ConstructedType constructed:
                for(var ordinal = 0; ordinal < constructed.TypeArguments.Count; ordinal++)
                {
                    if(reach == Reach.All || SlotRoutes.ValueRoutedSlot(constructed.Definition, ordinal) is null)
                    {
                        Collect(constructed.TypeArguments[ordinal], found, seen, reach);
                    }
                }

                if(constructed.Enclosing is { } enclosing)
                {
                    Collect(enclosing, found, seen, reach);
                }
                else if(reach == Reach.GlobalUnion)
                {
                    CollectEnclosingParameters((constructed.Definition as MistType)?.DeclaringType, found, seen);
                }

                break;

            case MemberType or EnumType when reach == Reach.GlobalUnion:
                CollectEnclosingParameters(((MistType)type).DeclaringType, found, seen);
                break;

            case UnionType union:
                var unionReach = reach == Reach.Carried && !OptionalUnion.IsOptional(union) ? Reach.GlobalUnion : reach;
                CollectAll(union.Constituents, found, seen, unionReach);
                break;

            case NamedTupleType named:
                CollectAll(named.ElementTypes, found, seen, reach);
                break;

            case TupleType tuple:
                CollectAll(tuple.ElementTypes, found, seen, reach);
                break;

            case FunctionType function:
                Collect(function.ReturnType, found, seen, reach);
                CollectAll(function.ParameterTypes, found, seen, reach);
                break;

            case LiftedType lifted:
                Collect(lifted.Type, found, seen, reach);

                if(lifted.Value is TypePackValue pack)
                {
                    CollectAll(pack.Elements, found, seen, reach);
                }

                break;

            case SpreadType spread:
                Collect(spread.Operand, found, seen, reach);
                break;

            case RefinedType refined:
                Collect(refined.BaseType, found, seen, reach);
                break;
        }
    }

    private static void CollectEnclosingParameters(
        MistType? declaring, List<TypeParameter> found, HashSet<(IMistType, Reach)> seen)
    {
        for(var enclosing = declaring; enclosing is not null; enclosing = enclosing.DeclaringType)
        {
            if(enclosing is MemberType generic)
            {
                CollectAll(generic.TypeParametersList, found, seen, Reach.GlobalUnion);
            }
        }
    }

    private static void CollectAll(
        IReadOnlyList<IMistType> types, List<TypeParameter> found, HashSet<(IMistType, Reach)> seen, Reach reach)
    {
        foreach(var type in types)
        {
            Collect(type, found, seen, reach);
        }
    }
}