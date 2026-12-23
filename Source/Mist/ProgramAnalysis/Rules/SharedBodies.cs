using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// The type parameters whose tests C# judges as they are written, because one generic body serves every closing. C#
/// refuses a dead test there. It accepts one where a closing fills the parameter with a union or with a type closed over
/// a value, since the test is then asked in a guard, and where the declaration is emitted once per closing, since a dead
/// arm is then left out of the copy. Those programs run, so a rule about dead tests asks here first. Every doubt is
/// answered as not shared: a parameter of an operator, a pack, or a union written over any parameter of its declaration.
/// </summary>
internal sealed class SharedBodies
{
    private readonly HashSet<object> apart = new(ReferenceEqualityComparer.Instance);

    public SharedBodies(IEnumerable<(TypeParameter Parameter, IMistType Argument)> fills, IEnumerable<UnionType> unions)
    {
        var edges = fills.Where(fill => !ReferenceEquals(fill.Parameter, fill.Argument))
            .Select(fill => (fill.Parameter, fill.Argument, Mentioned: TypeParameterOccurrences.In(fill.Argument))).ToList();

        apart.UnionWith(unions.Where(IsCopied).SelectMany(TypeParameterOccurrences.In).Select(Declaration));
        apart.UnionWith(edges.Where(edge => OwnedTypes.CanBeLinear(edge.Parameter)).Select(edge => Declaration(edge.Parameter)));

        for(var before = -1; before != apart.Count;)
        {
            before = apart.Count;

            foreach(var (parameter, argument, mentioned) in edges)
            {
                if(IsGuarded(argument))
                {
                    _ = apart.Add(parameter);
                }

                if(apart.Contains(Declaration(parameter)))
                {
                    apart.UnionWith(mentioned.Select(Declaration));
                }
            }
        }
    }

    public static SharedBodies Of(ProgramModelClass model)
    {
        var constructed = model.TypeInterner.ConstructedTypes
            .SelectMany(type => type.Definition is IHasTypeParameters generic ? generic.TypeParametersList.Zip(type.TypeArguments) : []);
        var called = model.GenericCalls.All().SelectMany(call => call.Method.TypeParametersList.Zip(call.TypeArguments));
        var bound = model.ConstructorConstraintClosures.MemberClosings.SelectMany(closing => closing.Substitution.Bindings.Select(binding => (binding.Key, binding.Value)));
        var answered = SourceTypes.Of(model).OfType<ConcreteType>().SelectMany(type => ContextCalls.Answers(type, model.TypeInterner))
            .SelectMany(answer => answer.Slot.TypeParametersList.Zip(answer.Answer.Member.TypeParametersList))
            .SelectMany(pair => new (TypeParameter, IMistType)[] { (pair.First, pair.Second), (pair.Second, pair.First) });

        return new SharedBodies([.. constructed, .. called, .. bound, .. answered], [.. model.TypeInterner.UnionTypes]);
    }

    public bool Holds(TypeParameter parameter)
    {
        return parameter is { IsPack: false } and not (PackElementType or AssociatedType)
            && parameter.DeclaringMethod is not Operator
            && !OwnedTypes.CanBeLinear(parameter)
            && !apart.Contains(parameter) && !apart.Contains(Declaration(parameter));
    }

    private static object Declaration(TypeParameter parameter)
    {
        return (object?)parameter.DeclaringMethod?.DeclaringBlock ?? (object?)parameter.DeclaringMethod
            ?? (object?)parameter.DeclaringType ?? (object?)(parameter.Scope as ExtensionScope)?.Block ?? parameter;
    }

    private static bool IsCopied(UnionType union)
    {
        return OptionalUnion.InnerType(union) is not { } present || (present is TypeParameter parameter
            && !parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint
            {
                Kind: TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Class or TypeParameterConstraintKind.Stampable,
            }));
    }

    private bool IsGuarded(IMistType argument)
    {
        return argument switch
        {
            TypeAlias { AliasedType: { } aliased } => IsGuarded(aliased),
            RefinedType refined => IsGuarded(refined.BaseType),
            UnionType union => OptionalUnion.InnerType(union) is not { } present || IsGuarded(present),
            TypeParameter parameter => parameter.IsPack || parameter is PackElementType || apart.Contains(parameter),
            LiftedType { Value: TypePackValue } or SpreadType => true,
            _ => IsClosedOverAValue(argument),
        };
    }

    private static bool IsClosedOverAValue(IMistType type)
    {
        return (type is ConstructedType { Definition: IHasTypeParameters definition } && !WellKnownTypes.HasErasedLength((IMistType)definition)
                && definition.TypeParametersList.Exists(parameter => parameter.IsDependent))
            || CastAnalyzer.Nested(type).Any(IsClosedOverAValue);
    }
}