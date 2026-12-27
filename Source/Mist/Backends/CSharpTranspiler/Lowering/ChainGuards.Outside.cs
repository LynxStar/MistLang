using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A base from outside the program takes no end to run, and C# lets no constructor catch what its base throws, so only
/// the code that creates the object can. A constructor that reaches such a base while something is held is created
/// through a static method of its type. The last constructor before the base leaves its end with that method once
/// nothing else in the clause can throw, and takes it back as its own body begins.
/// </summary>
internal sealed partial class ChainGuards
{
    private const int Bare = -1;

    [ThreadStatic]
    private static HashSet<Constructor>? created;

    [ThreadStatic]
    private static HashSet<Constructor>? carrying;

    private readonly HashSet<Constructor>? outerCreated = created;
    private readonly HashSet<Constructor>? outerCarrying = carrying;

    public static string? Factory(Constructor? constructor)
    {
        return constructor is { DeclaringType: ConcreteType type } && created?.Contains(constructor) == true
            ? $"ǀnew_{TypeEmitter.CleanName(type)}" : null;
    }

    public static bool Leaves(Constructor constructor)
    {
        return carrying?.Contains(constructor) == true && LeavingAt(constructor) is not null;
    }

    public static Expression? LeavingArgument(Constructor constructor)
    {
        return Leaves(constructor) && LeavingAt(constructor) is { } index and not Bare ? constructor.ChainArgumentsList[index] : null;
    }

    public static string Carried(Constructor constructor)
    {
        return carrying?.Contains(constructor) == true ? $", {Ends}.Creation" : "";
    }

    public static string? FrameHeld(Constructor constructor)
    {
        return carrying?.Contains(constructor) == true ? $"{Ends}.Creation?.Unwound != true" : null;
    }

    public static void EmitFactory(Constructor constructor, string parameters, IEnumerable<string> passed, CSharpWriter writer)
    {
        var type = TypeEmitter.EmitTypeName((ConcreteType)constructor.DeclaringType!);
        writer.WriteBlankLine();
        writer.WriteLine($"{Accessibility(constructor)}static {type} {Factory(constructor)}({parameters})");
        using(writer.Block())
        {
            var creation = BodyEmitter.TemporaryName();
            writer.WriteLine($"var {creation} = new {Type}.Created();");
            writer.WriteLine("try");
            using(writer.Block())
            {
                writer.WriteLine($"return new {type}({string.Join(", ", passed.Append($"new {Type}(null, {creation})"))});");
            }

            writer.WriteLine("catch");
            using(writer.Block())
            {
                writer.WriteLine($"{creation}.End();");
                writer.WriteLine("throw;");
            }
        }
    }

    private static void EnterOutside(IEnumerable<Constructor> constructors, HashSet<Constructor> found)
    {
        created = new HashSet<Constructor>(ReferenceEqualityComparer.Instance);
        carrying = new HashSet<Constructor>(ReferenceEqualityComparer.Instance);
        foreach(var constructor in constructors)
        {
            if(PathOutside(constructor) is not { Count: > 0 } path)
            {
                continue;
            }

            carrying.UnionWith(path);
            found.UnionWith(path);
            if(constructor.DeclaringType is ClassType)
            {
                _ = created.Add(constructor);
            }
        }
    }

    private static List<Constructor> PathOutside(Constructor constructor)
    {
        var path = new List<Constructor>();
        for(var reached = constructor; reached is not null && CanGuard(reached) && !path.Contains(reached) && TakesNothingHidden(reached); reached = Next(reached))
        {
            path.Add(reached);
            if(LeavingAt(reached) is not null)
            {
                return path.Exists(passed => Holds(passed, type => !RefStructs.Is(type))) ? path : [];
            }
        }

        return [];
    }

    private static bool TakesNothingHidden(Constructor constructor)
    {
        return constructor.DeclaringType is ConcreteType type && SlotRoutes.Carried(type).Count == 0 && DefaultWitnesses.Stored(type).Count == 0
            && ConstructorWitnesses.Stored(type).Count == 0;
    }

    private static int? LeavingAt(Constructor constructor)
    {
        if(constructor is not { ChainKind: not ConstructorChainKind.This, DeclaringType: ClassType { BaseType: { } written } }
            || PurityJudge.DefinitionOf(written) is not ClassType outside || outside is { IsSupplied: false, Assembly.HasMistSource: true }
            || outside.FullyQualifiedName == "System.Object" || RequiresMembers(outside))
        {
            return null;
        }

        var arguments = constructor.ChainArgumentsList;
        var last = arguments.FindLastIndex(argument => LocalLifetimes.ArgumentMayThrow(EmissionFlow.Graphs, argument) && !IsConstant(argument));
        if(last < 0)
        {
            return ChainLifetimes.Of(EmissionFlow.Graphs, constructor)?.AtBody.Values.All(holding => holding is Holding.Owned) != false ? Bare : null;
        }

        return constructor.ChainedConstructor is { } chained && ChainOperands.ParameterAt(chained, arguments.Count, last) is { Modifier.IsRef: false } taking
            && !BodyWalker.DescendantsAndSelf(arguments[last]).Any(node => node is AnonymousObjectExpression)
            && (arguments[last] is not InterpolatedStringExpression || taking.Type.FullyQualifiedName == "System.String")
                ? last : null;
    }

    private static bool IsConstant(Expression argument)
    {
        return BodyWalker.DescendantsAndSelf(argument).All(node => node is LiteralExpression or UnaryExpression or BinaryExpression or CastExpression or ImplicitConversionExpression);
    }

    private static bool RequiresMembers(ClassType outside)
    {
        for(var type = outside; type is not null; type = type.BaseType is { } parent ? PurityJudge.DefinitionOf(parent) as ClassType : null)
        {
            if(type.AttributesList.Exists(attribute => attribute.AttributeType.FullyQualifiedName == "System.Runtime.CompilerServices.RequiredMemberAttribute"))
            {
                return true;
            }
        }

        return false;
    }
}