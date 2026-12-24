using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private readonly HashSet<MemberType> bounds = [];

    public static bool IsBound(MemberType? contract)
    {
        return contract is not null && active?.bounds.Contains(contract) == true;
    }

    private readonly HashSet<MemberType> takingViews = [];

    public static bool TakesViews(AbstractType contract)
    {
        return active?.takingViews.Contains(contract) == true;
    }

    private List<AbstractType> TakingViews()
    {
        return [.. types.Values.SelectMany(instances => instances).Where(TypeParameterOccurrences.BearsUnknown)
            .SelectMany(instance => AbstractInheritance.Reached(SlotLift.Reached((MemberType)instance.Definition).Select(each => TypeSubstitution.ForReceiver(instance).Apply(each, interner: null)), interner: null))
            .Where(each => !types.ContainsKey(each.Definition) && RespelledAnswers.HoldsView(each.Definition, each.Substitution)).Select(each => each.Definition)];
    }

    /// <summary>
    /// The generic methods and types the program closes with a type C# spells <c>dynamic</c> at a parameter constrained to a
    /// type. C# admits <c>dynamic</c> only where <c>object</c> meets the constraint, while a copy states no constraint. What
    /// reaches the copy is cast to its bound, which only an object made by a copy of its own class meets, so that class is
    /// asked for too, and so is a bound whose slots hold the view, since the one C# interface takes only an object of the
    /// nominal closing there. A copy can close another generic so, and a finished plan is what knows its copies, so one that
    /// lacks a declaration is made again with it, and one the copies of a bound leave without an end again without them.
    /// </summary>
    private bool AddRefused(ProgramModelClass model, Requests requests)
    {
        if(!model.TypeInterner.ConstructedTypes.Any(TypeParameterOccurrences.BearsUnknown))
        {
            return false;
        }

        var before = requests.Methods.Count + requests.Types.Count;
        List<TypeSubstitution> closings = [TypeSubstitution.Empty, .. ClosedWithUnknown()];

        foreach(var call in Calls(model, [.. methods.Keys]).Where(call => IsCopiable(call.Method)))
        {
            List<TypeParameter> parameters = [.. call.BlockArguments.Count > 0 ? call.Method.DeclaringBlock!.TypeParametersList : [], .. call.Method.TypeParametersList];
            foreach(var (argument, bound, isOptional) in closings.SelectMany(closing => Refused(parameters, [.. call.BlockArguments, .. call.Arguments], closing)))
            {
                if(requests.Ask(call.Method, isOptional))
                {
                    Require(argument, requests.Types);
                    RequireBound(bound, requests);
                }
            }
        }

        foreach(var named in SourceBodies.Of(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).Select(NamedByCopy).OfType<IMistType>().Select(BodyEmitter.Unaliased).OfType<ConstructedType>())
        {
            foreach(var (closing, (argument, bound, isOptional)) in closings.SelectMany(closing => Refused(named.Definition is MemberType definition ? definition.TypeParametersList : [], named.TypeArguments, closing), (closing, refused) => (closing, refused)))
            {
                if(Copiable(closing.Apply(named, interner: null)) is { } copiable ? requests.Ask(copiable, isOptional) : !isOptional)
                {
                    Require(argument, requests.Types);
                    RequireBound(bound, requests);
                }
            }
        }

        return requests.Methods.Count + requests.Types.Count > before;
    }

    private IEnumerable<TypeSubstitution> ClosedWithUnknown()
    {
        return types.Values.SelectMany(instances => instances).Where(TypeParameterOccurrences.BearsUnknown).Select(TypeSubstitution.ForReceiver)
            .Concat(methods.SelectMany(entry => entry.Value.SelectMany(arguments => Receivers(entry.Key)
                .Where(receiver => arguments.Any(TypeParameterOccurrences.BearsUnknown) || (receiver is not null && TypeParameterOccurrences.BearsUnknown(receiver)))
                .Select(receiver => (receiver is null ? TypeSubstitution.Empty : TypeSubstitution.ForReceiver(receiver)).Extend(TypeSubstitution.ForParameters(blocks.ParametersOf(entry.Key), arguments))))));
    }

    private IEnumerable<ConstructedType?> Receivers(Method method)
    {
        if(method.DeclaringType is MemberType declaring && types.TryGetValue(declaring, out var instances))
        {
            return instances;
        }

        return [null];
    }

    private static bool IsCopiable(Method method)
    {
        return method is { Modifiers.IsIntrinsic: false, DeclarationNode: not null } && (method.DeclaringType is { Assembly.Kind: not MistAssemblyKind.Ambient } || method.DeclaringBlock is not null);
    }

    private static void Require(IMistType closed, HashSet<MemberType> requested)
    {
        if(Copiable(closed) is { } definition)
        {
            _ = requested.Add(definition);
        }
    }

    private static ConcreteType? Copiable(IMistType closed)
    {
        return TypeParameterOccurrences.BearsUnknown(closed) && closed is ConstructedType { Definition: ConcreteType { Assembly.Kind: not MistAssemblyKind.Ambient } definition } ? definition : null;
    }

    private void RequireBound(IMistType bound, Requests requests)
    {
        foreach(var (_, definition, substitution) in AbstractInheritance.Reached([bound], interner: null))
        {
            _ = bounds.Add(definition);
            if(!types.ContainsKey(definition) && RespelledAnswers.HoldsView(definition, substitution))
            {
                requests.AddBound(definition);
            }
        }
    }

    private static IEnumerable<(IMistType Argument, IMistType Bound, bool IsOptional)> Refused(IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments, TypeSubstitution closing)
    {
        if(!parameters.Any(parameter => parameter.ConstraintsList.Exists(constraint => constraint is TypeConstraint)))
        {
            return [];
        }

        var closed = arguments.Select(argument => closing.Apply(argument, interner: null)).ToList();
        var substitution = TypeSubstitution.ForParameters(parameters, closed);

        return parameters.Zip(closed)
            .SelectMany(pair => pair.First.ConstraintsList.OfType<TypeConstraint>()
                .Select(constraint => (Argument: pair.Second, Bound: substitution.Apply(constraint.ConstraintType, interner: null), Written: constraint.ConstraintType)))
            .Select(entry => (entry.Argument, entry.Bound, entry.Written, IsView: TypeParameterOccurrences.BearsUnknown(entry.Argument) && DynamicOperands.Spells(entry.Argument)))
            .Where(entry => entry.IsView
                ? entry.Bound is not UnknownType && !(entry.Written is TypeParameter && DynamicOperands.Spells(entry.Bound))
                : IsRespelled(entry.Argument, entry.Written, substitution))
            .Select(entry => (entry.Argument, entry.Bound, Spelled: entry.IsView ? null : MetAsSpelled(entry.Argument, entry.Written, substitution)))
            .Where(entry => entry.Spelled is null || RespelledAnswers.AnswersApart(entry.Argument, entry.Bound, entry.Spelled))
            .Select(entry => (entry.Argument, entry.Bound, entry.Spelled is not null));
    }

    private static bool IsRespelled(IMistType argument, IMistType bound, TypeSubstitution substitution)
    {
        return SlotLift.Definition(BodyEmitter.Unaliased(argument)) is MemberType { Assembly.Kind: not MistAssemblyKind.Ambient }
            && BodyEmitter.Unaliased(bound) is ConstructedType { Definition: MemberType definition } written
            && definition.TypeParametersList.Zip(written.TypeArguments).Any(pair => !ClrSpelling.IsCovariant(definition, pair.First)
                && TypeParameterReach.Carried(pair.Second).Any(parameter => DynamicOperands.Respells(substitution.Apply(parameter, interner: null))));
    }

    private static IMistType? MetAsSpelled(IMistType argument, IMistType bound, TypeSubstitution substitution)
    {
        List<TypeParameter> carried = [.. TypeParameterReach.Carried(bound)];
        var asked = TypeSubstitution.ForParameters(carried, [.. carried.Select(parameter => AsSpelled(substitution.Apply(parameter, interner: null)))]).Apply(BodyEmitter.Unaliased(bound), interner: null);
        return Ascending(argument).FirstOrDefault(reached => ConversionRelation.IsIdentity(reached, asked));
    }

    /// <summary>The type with each part C# spells <c>dynamic</c> made <c>unknown</c>, as C# reads it in a type argument.</summary>
    private static IMistType AsSpelled(IMistType type)
    {
        return DynamicOperands.Spells(type) ? UnknownType.Instance : BodyEmitter.Unaliased(type) switch
        {
            ITupleType tuple => new TupleType([.. tuple.ElementTypes.Select(AsSpelled)]),
            ConstructedType array when Indexability.ArrayElement(array) is { } element => new ConstructedType(array.Definition, [AsSpelled(element), .. array.TypeArguments.Skip(1)]),
            FunctionType function => new FunctionType([.. function.ParameterTypes.Select(AsSpelled)], AsSpelled(function.ReturnType), function.IsPure, function.ClrDelegateType),
            _ => type,
        };
    }

    private static IEnumerable<IMistType> Ascending(IMistType type)
    {
        var chain = ConformanceAnalyzer.ReceiverChain(BodyEmitter.Unaliased(type)).ToList();
        return chain.Select(each => each.Reached).Concat(AbstractInheritance.Reached(
            [BodyEmitter.Unaliased(type), .. chain.SelectMany(each => SlotLift.Reached(each.Type).Select(listed => each.Substitution.Apply(listed, interner: null)))], interner: null)
            .Select(each => each.Type));
    }

    /// <summary>
    /// What a plan is made with beyond the closings the program names. Two kinds are taken back where the copies have no end:
    /// a bound, and an optional declaration, one C# compiles without a copy but answers from the closing it spells the same.
    /// </summary>
    private sealed class Requests(IEnumerable<MemberType> types, IEnumerable<Method> methods)
    {
        private readonly HashSet<MemberType> pending = [];

        private readonly HashSet<MemberType> settled = [];

        private readonly HashSet<IHasTypeParameters> optional = [];

        private readonly HashSet<IHasTypeParameters> withdrawn = [];

        private readonly List<MemberType> initialTypes = [.. types];

        private readonly List<Method> initialMethods = [.. methods];

        public HashSet<MemberType> Types { get; } = [.. types];

        public HashSet<Method> Methods { get; } = [.. methods];

        public Requests With(IEnumerable<MemberType> types)
        {
            var widened = new Requests([.. Types, .. types], Methods);
            widened.settled.UnionWith(settled);
            widened.withdrawn.UnionWith(withdrawn);
            return widened;
        }

        public bool Ask(IHasTypeParameters declaration, bool isOptional)
        {
            if(isOptional && withdrawn.Contains(declaration))
            {
                return false;
            }

            var isAdded = declaration is Method method ? Methods.Add(method) : Types.Add((MemberType)declaration);
            _ = !isOptional ? optional.Remove(declaration) : isAdded && optional.Add(declaration);
            return true;
        }

        public void AddBound(MemberType bound)
        {
            if(!settled.Contains(bound) && Types.Add(bound))
            {
                _ = pending.Add(bound);
            }
        }

        public bool Withdraw(IHasTypeParameters growing)
        {
            if(optional.Contains(growing) || (pending.Count == 0 && optional.Count > 0))
            {
                withdrawn.UnionWith(optional.Contains(growing) ? [growing] : optional);
                Restart();
                return true;
            }

            Types.ExceptWith(pending);
            settled.UnionWith(pending);
            var isAny = pending.Count > 0;
            pending.Clear();
            return isAny;
        }

        // What only a withdrawn declaration asked for goes with it, and the next plans ask again for what the others need.
        private void Restart()
        {
            Types.IntersectWith(initialTypes);
            Methods.IntersectWith(initialMethods);
            pending.Clear();
            optional.Clear();
        }
    }
}