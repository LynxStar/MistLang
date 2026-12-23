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
/// arm is then left out of the copy and a declaration nothing closes is not emitted at all. Those programs run, so a rule
/// about dead tests asks here first. The backend decides which declarations it copies, and this stage cannot ask it, so
/// each reason it has is answered here by a condition at least as wide: every doubt is answered as not shared.
/// </summary>
internal sealed class SharedBodies
{
    private readonly HashSet<object> copied = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeParameter> guarded = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TypeParameter> viewed = new(ReferenceEqualityComparer.Instance);

    public SharedBodies(Uses uses)
    {
        var fills = uses.Fills.Where(fill => !ReferenceEquals(fill.Parameter, fill.Argument))
            .Select(fill => (fill.Parameter, fill.Argument, Mentioned: Mentioned(fill.Argument))).ToList();
        var names = fills.Select(fill => (Declaration: Declaration(fill.Parameter), Over: fill.Mentioned))
            .Concat(uses.Names.Select(name => (name.Declaration, Over: Mentioned(name.Over))))
            .Select(name => (name.Declaration, Over: name.Over.Select(Declaration).ToList())).ToList();

        copied.UnionWith(uses.Copied);
        copied.UnionWith(uses.Unions.Where(IsCopied).SelectMany(Mentioned).Select(Declaration));

        for(var before = -1; before != copied.Count + guarded.Count + viewed.Count;)
        {
            before = copied.Count + guarded.Count + viewed.Count;

            guarded.UnionWith(fills.Where(fill => IsGuarded(fill.Argument)).Select(fill => fill.Parameter));
            viewed.UnionWith(fills.Where(fill => TypeParameterOccurrences.BearsUnknown(fill.Argument) || fill.Mentioned.Overlaps(viewed)).Select(fill => fill.Parameter));
            copied.UnionWith(viewed.Select(Declaration).Where(uses.Bases.Contains));
            copied.UnionWith(names.Where(name => copied.Contains(name.Declaration)).SelectMany(name => name.Over).ToList());
        }
    }

    public static SharedBodies Of(ProgramModelClass model)
    {
        var types = model.TypesByFQN.Values.OfType<MemberType>().ToList();
        var read = types.Where(type => !type.OwesDeclarations).ToList();
        var blocks = SourceTypes.ExtensionsOf(model).ToList();
        var declarations = types.Concat<IHasTypeParameters>(blocks)
            .Concat(read.SelectMany(type => type.MethodsList.Concat(type.OperatorsList))).Concat(blocks.SelectMany(block => block.MethodsList));

        var constructed = model.TypeInterner.ConstructedTypes.ToList();
        var filled = constructed.SelectMany(type => type.Definition is IHasTypeParameters generic ? generic.TypeParametersList.Zip(type.TypeArguments) : []);
        var called = model.GenericCalls.All().SelectMany(call => Closed(call.Method, call.TypeArguments))
            .Concat(model.GenericCalls.OfBlocks().SelectMany(method => Closed(method, [])))
            .Concat(model.GenericCalls.Reads().SelectMany(read => Closed(read.Block, read.BlockClosing)));
        var bound = model.ConstructorConstraintClosures.MemberClosings.SelectMany(closing => closing.Substitution.Bindings.Select(binding => (binding.Key, binding.Value)));
        var answered = SourceTypes.Of(model).OfType<ConcreteType>().SelectMany(type => SlotFillers.Answers(type, SlotFillers.IsDispatched)
                .Concat(ContextCalls.Answers(type, model.TypeInterner).Select(answer => (answer.Slot, Filler: answer.Answer.Member))))
            .SelectMany(pair => pair.Slot.TypeParametersList.Zip((pair.Filler.SourceDeclaration ?? pair.Filler).TypeParametersList))
            .SelectMany(pair => new (TypeParameter, IMistType)[] { (pair.First, pair.Second), (pair.Second, pair.First) });

        return new SharedBodies(new Uses([.. filled, .. called, .. bound, .. answered], [.. model.TypeInterner.UnionTypes])
        {
            Names = [.. constructed.Where(type => type.Definition is MistType { DeclaringType: not null }).Select(type => (type.Definition, (IMistType)type))],
            Copied = [.. declarations.Where(IsCopied)],
            Bases = read.OfType<ClassType>().Select(type => (type.BaseType as ConstructedType)?.Definition).OfType<object>().ToHashSet(ReferenceEqualityComparer.Instance),
        });
    }

    public bool Holds(TypeParameter parameter)
    {
        if(parameter is SettledParameter settled)
        {
            return Holds(settled.Written);
        }

        return parameter is { IsPack: false, EnclosingParameter: null } and not (PackElementType or AssociatedType)
            && !guarded.Contains(parameter)
            && !IsCopied(parameter)
            && !Around(parameter).Any(copied.Contains);
    }

    internal static bool IsCopied(IHasTypeParameters declaration)
    {
        return declaration is Operator { TypeParametersList.Count: > 0 }
            || declaration.TypeParametersList.Exists(IsCopied)
            || (declaration is MemberType type
                && (type.TypeParametersList.Exists(HasSlots) || (!type.OwesDeclarations && type.MethodsList.Exists(method => method.EnclosingConditions.Count > 0))));
    }

    private static bool IsCopied(TypeParameter parameter)
    {
        return parameter.IsPack || OwnedTypes.CanBeLinear(parameter) || parameter.ProjectedOwnership is not null
            || parameter.DeclaringType is ClassType { IsUndisciplinedProjection: true };
    }

    private static bool HasSlots(TypeParameter parameter)
    {
        return AbstractInheritance.Reached(parameter.ConstraintsList.OfType<TypeConstraint>().Select(constraint => constraint.ConstraintType), interner: null)
            .Any(reached => reached.Definition.TypeSlotsList.Count > 0);
    }

    private static IEnumerable<(TypeParameter, IMistType)> Closed(Method called, IReadOnlyList<IMistType> arguments)
    {
        var declared = called.SourceDeclaration ?? called;
        var own = called.TypeParametersList.Concat(declared.TypeParametersList).Distinct().Where(parameter => parameter.Ordinal < arguments.Count)
            .Select(parameter => (parameter, arguments[parameter.Ordinal]));

        return own.Concat(Closed(called.DeclaringBlock, called.BlockClosing));
    }

    private static IEnumerable<(TypeParameter, IMistType)> Closed(ExtensionBlock? block, TypeSubstitution? closing)
    {
        return closing is null || block is null ? [] : block.TypeParametersList.Select(parameter => (parameter, closing.Apply(parameter, interner: null)));
    }

    private static HashSet<TypeParameter> Mentioned(IMistType type)
    {
        var found = TypeParameterOccurrences.In(type).Select(Source).ToHashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        found.UnionWith(ImplicitlyAround(type));
        return found;
    }

    private static IEnumerable<TypeParameter> ImplicitlyAround(IMistType type)
    {
        return (type is ConstructedType { Enclosing: null, Definition: MistType { DeclaringType: { } declaring } } ? TypeParameterOccurrences.In(declaring) : [])
            .Concat(CastAnalyzer.Nested(type).SelectMany(ImplicitlyAround));
    }

    private static TypeParameter Source(TypeParameter parameter)
    {
        return parameter switch
        {
            AssociatedType slot => Source(slot.Receiver),
            PackElementType element => element.Pack,
            SettledParameter settled => Source(settled.Written),
            { EnclosingParameter: { } enclosing } => Source(enclosing),
            _ => parameter,
        };
    }

    private static object Declaration(TypeParameter parameter)
    {
        return (object?)parameter.DeclaringMethod?.DeclaringBlock ?? (object?)parameter.DeclaringMethod
            ?? (object?)parameter.DeclaringType ?? (object?)(parameter.Scope as ExtensionScope)?.Block ?? parameter;
    }

    private static IEnumerable<object> Around(TypeParameter parameter)
    {
        yield return Declaration(parameter);

        for(var type = parameter.DeclaringMethod?.DeclaringType ?? parameter.DeclaringType; type is not null; type = type.DeclaringType)
        {
            yield return type;
        }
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
            IQualifiedType qualified => IsGuarded(qualified.ReferentType),
            AssociatedType or TypeSlot => true,
            SettledParameter settled => IsGuarded(settled.Written),
            TypeParameter parameter => parameter.IsPack || parameter is PackElementType || guarded.Contains(parameter),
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

    internal sealed record Uses(IReadOnlyList<(TypeParameter Parameter, IMistType Argument)> Fills, IReadOnlyList<UnionType> Unions)
    {
        public IReadOnlyList<(object Declaration, IMistType Over)> Names { get; init; } = [];

        public IReadOnlyList<object> Copied { get; init; } = [];

        public IReadOnlySet<object> Bases { get; init; } = new HashSet<object>();
    }
}