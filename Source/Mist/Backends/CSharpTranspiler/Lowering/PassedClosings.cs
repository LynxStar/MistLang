using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The nested types a copy is closed with whose enclosing slot is not the one the copy itself carries. A nested type
/// written by its bare name takes the slot of the generic it is written in, so a call through that generic's own closing
/// hands the copy the same value, and a call through another closing hands it a value the copy has no place for
/// (runtime-dependent-values design, <em>Where the C# backend falls short</em>, MIST0499). A copy that passes its
/// parameter on passes the difference on. A call through an abstract is answered by the closing its receiver was made
/// with. Where the body does not show that closing, or shows more than one, the call counts as the caller's own.
/// </summary>
internal sealed class PassedClosings : IDisposable
{
    internal sealed record Pass(TypeParameter Parameter, IMistType Argument, IReadOnlyList<TypeParameter> Apart);

    [ThreadStatic]
    private static PassedClosings? current;

    private readonly Dictionary<TypeParameter, HashSet<(IMistType Nested, TypeParameter Slot)>> foreign;
    private readonly PassedClosings? previous;

    private PassedClosings(Dictionary<TypeParameter, HashSet<(IMistType Nested, TypeParameter Slot)>> foreign)
    {
        this.foreign = foreign;
        previous = current;
        current = this;
    }

    public void Dispose()
    {
        current = previous;
    }

    public static IDisposable Enter(ProgramModelClass model)
    {
        var fills = UnionSpecialization.Fills().Where(fill => Nested(fill.Argument).Any()).ToList();
        return Enter(fills.Count == 0 ? [] : Passes(model), fills);
    }

    public static IDisposable Enter(IEnumerable<Pass> passes, IEnumerable<(TypeParameter Parameter, IMistType Argument)> fills)
    {
        return new PassedClosings(Spread([.. passes], fills.ToLookup(fill => fill.Parameter, fill => fill.Argument)));
    }

    public static IEnumerable<TypeParameter> Foreign(TypeParameter parameter, IMistType argument)
    {
        return current?.foreign.GetValueOrDefault(parameter) is { } apart
            ? Nested(argument).SelectMany(nested => SlotRoutes.ValueRouted(nested).Where(slot => apart.Contains((Definition(nested), slot))))
            : [];
    }

    public static IReadOnlyList<TypeParameter> Apart(Method method, Expression? receiver, IMistType? enclosing)
    {
        if(method.DeclaringType is not MemberType owner || SlotRoutes.ValueRouted(owner) is not { Count: > 0 } slots)
        {
            return [];
        }

        var held = receiver switch
        {
            null or ThisExpression => enclosing,
            TypeReferenceExpression reference => reference.ReferencedType,
            _ => SlotReads.Receiving(receiver.Type),
        };
        var closing = held is null ? null : BodyEmitter.Unaliased(held);
        if(!ReferenceEquals(Definition(closing), owner))
        {
            IMistType? inherited = SlotRoutes.ClosingFrom(closing, owner);
            closing = inherited is null || closing is not ConstructedType derived ? inherited : TypeSubstitution.ForReceiver(derived).Apply(inherited, interner: null);
        }

        return [.. slots.Where(slot => SlotRoutes.Argument(closing, slot) is { } argument && !slot.IsSameParameter(argument))];
    }

    public static IReadOnlyList<TypeParameter> ApartThrough(IEnumerable<Method> answers, Expression receiver, OriginSurvey survey, IMistType? enclosing)
    {
        var made = Made(receiver, survey, new HashSet<LocalVariable>(ReferenceEqualityComparer.Instance)).ToList();
        return [.. answers.SelectMany(answer => made.Select(IEnumerable<TypeParameter> (value) => Apart(answer, value, enclosing)).Aggregate((shared, apart) => shared.Intersect(apart)))];
    }

    private static IEnumerable<Expression> Made(Expression value, OriginSurvey survey, HashSet<LocalVariable> followed)
    {
        if(Definition(BodyEmitter.Unaliased(value.Type)) is ConcreteType)
        {
            return [value];
        }

        return value switch
        {
            ImplicitConversionExpression { Operator: null } conversion => Made(conversion.Operand, survey, followed),
            CastExpression { Operator: null } cast => Made(cast.Operand, survey, followed),
            LocalReferenceExpression { Local: var local } when !survey.Aliased.Contains(local) && survey.Values.GetValueOrDefault(local) is { Count: > 0 } given && followed.Add(local)
                => given.SelectMany(each => Made(each, survey, followed)),
            _ => [value],
        };
    }

    private static IEnumerable<Pass> Passes(ProgramModelClass model)
    {
        var answers = SlotRoutes.Answers(model, slot => slot.TypeParametersList.Count > 0).ToList();
        var answering = answers.ToLookup(answer => answer.Slot, answer => answer.Answer, (IEqualityComparer<Method>)ReferenceEqualityComparer.Instance);

        foreach(var root in EmittedSources.Bodies(model))
        {
            OriginSurvey? survey = null;

            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                var (called, receiver) = node switch
                {
                    InvocationExpression call => (BodyEmitter.CallTypeArguments(call), Operands.ReceiverOf(call)),
                    FunctionReferenceExpression group => (BodyEmitter.CallTypeArguments(group.Method, group.TypeArguments), group.Receiver),
                    _ => (null, null),
                };

                if(called is not var (arguments, parameters, method) || parameters.Count == 0)
                {
                    continue;
                }

                var apart = Apart(method, receiver, root.Owner);
                if(receiver is not null && answering.Contains(method))
                {
                    survey ??= new OriginSurvey(root.Root, isClosure: false);
                    apart = [.. apart, .. ApartThrough(answering[method], receiver, survey, root.Owner)];
                }

                foreach(var (parameter, argument) in parameters.Zip(arguments))
                {
                    yield return new Pass(parameter, argument, apart);
                }
            }
        }

        foreach(var constructed in model.TypeInterner.ConstructedTypes)
        {
            foreach(var (parameter, argument) in constructed.Definition is IHasTypeParameters generic ? generic.TypeParametersList.Zip(constructed.TypeArguments) : [])
            {
                yield return new Pass(parameter, argument, []);
            }
        }

        foreach(var (slot, answer) in answers)
        {
            foreach(var (declared, own) in slot.TypeParametersList.Zip(answer.TypeParametersList))
            {
                yield return new Pass(own, declared, []);
            }
        }
    }

    private static Dictionary<TypeParameter, HashSet<(IMistType Nested, TypeParameter Slot)>> Spread(
        IReadOnlyList<Pass> passes, ILookup<TypeParameter, IMistType> fills)
    {
        var foreign = new Dictionary<TypeParameter, HashSet<(IMistType, TypeParameter)>>(ReferenceEqualityComparer.Instance);

        foreach(var (parameter, argument, apart) in passes.Where(pass => pass.Apart.Count > 0))
        {
            var reaching = Nested(argument).Concat(TypeParameterReach.Collect(argument).SelectMany(passed => fills[passed]).SelectMany(Nested));
            _ = add(parameter, reaching.SelectMany(nested => SlotRoutes.ValueRouted(nested).Where(apart.Contains).Select(slot => (Definition(nested), slot))));
        }

        var changed = foreign.Count > 0;
        while(changed)
        {
            changed = false;
            foreach(var (parameter, argument, _) in passes)
            {
                foreach(var passed in TypeParameterReach.Collect(argument))
                {
                    changed |= foreign.GetValueOrDefault(passed) is { } reaching && add(parameter, [.. reaching]);
                }
            }
        }

        SpikeReport.Count("PassedClosings", foreign.Count);
        return foreign;

        bool add(TypeParameter parameter, IEnumerable<(IMistType, TypeParameter)> reaching)
        {
            var added = false;
            foreach(var each in reaching)
            {
                if(!foreign.TryGetValue(parameter, out var held))
                {
                    foreign[parameter] = held = [];
                }

                added |= held.Add(each);
            }

            return added;
        }
    }

    private static IEnumerable<IMistType> Nested(IMistType type)
    {
        return SlotSensitivity.NestedInRouted(type).Concat(SlotSensitivity.Constructed(type).Where(closing =>
            closing is { Enclosing: null, Definition: MemberType { DeclaringType: MemberType outer } } && SlotRoutes.ValueRouted(outer).Count > 0));
    }

    private static IMistType Definition(IMistType? type)
    {
        return type is ConstructedType constructed ? constructed.Definition : type!;
    }
}