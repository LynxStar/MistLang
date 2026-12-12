using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class LendingOverloads
{
    private readonly Dictionary<Method, List<HashSet<Parameter>>> signatures = [];

    private readonly Queue<(Method Caller, HashSet<Parameter> Values)> pending = [];

    public LendingOverloads(Model model)
    {
        var relays = new Dictionary<Method, List<Relay>>();
        foreach(var root in SourceBodies.Of(model))
        {
            AsyncLentLocations? locations = null;
            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                if(node is FunctionReferenceExpression reference)
                {
                    var target = AsyncPromotion.Declaration(reference.Method);
                    if(Offers(target))
                    {
                        Register(target, []);
                    }
                }

                if(node is not InvocationExpression { Method: { } called } call)
                {
                    continue;
                }

                var method = AsyncPromotion.Declaration(called);
                if(!Offers(method))
                {
                    continue;
                }

                if(AsyncPromotion.EmitsAsync(method) && root.Root is Block body)
                {
                    locations ??= AsyncLentLocations.In(body, root.Member as Method);
                }

                var site = new Relay(method, call.Arguments, locations);
                if(locations is not null && root.Member is Method caller && Offers(caller) && AsyncPromotion.EmitsAsync(caller)
                    && call.Arguments.Any(argument => AsyncLentLocations.Lender(argument)?.Parameter is not null))
                {
                    if(!relays.TryGetValue(caller, out var calls))
                    {
                        relays.Add(caller, calls = []);
                    }

                    calls.Add(site);
                }
                else
                {
                    Register(method, site.Values(null));
                }
            }
        }

        var implementations = SourceTypes.Of(model).OfType<ConcreteType>()
            .Where(type => type.BaseAbstractTypes.Count > 0 || type.ConformancesList.Count > 0)
            .SelectMany(type => ContextCalls.Answers(type, model.TypeInterner))
            .Where(answer => Offers(answer.Slot) || Offers(answer.Answer.Member))
            .ToLookup(answer => answer.Slot, answer => AsyncPromotion.Declaration(answer.Answer.Member));

        // Supply unused slots and forwarding bodies only after real calls have selected their signatures.
        Propagate(relays, implementations);
        foreach(var group in implementations)
        {
            if(!signatures.ContainsKey(group.Key))
            {
                Register(group.Key, []);
            }
        }

        Propagate(relays, implementations);
        foreach(var caller in relays.Keys.Where(caller => !signatures.ContainsKey(caller)))
        {
            Register(caller, []);
        }

        Propagate(relays, implementations);
    }

    private void Propagate(Dictionary<Method, List<Relay>> relays, ILookup<Method, Method> implementations)
    {
        while(pending.TryDequeue(out var form))
        {
            foreach(var answer in implementations[form.Caller])
            {
                var values = form.Caller.ParametersList.Zip(answer.ParametersList)
                    .Where(pair => AnswerByValue(answer, pair.Second, form.Values, pair.First))
                    .Select(pair => pair.Second);
                Register(answer, [.. values]);
            }

            if(relays.TryGetValue(form.Caller, out var sites))
            {
                foreach(var site in sites)
                {
                    Register(site.Method, site.Values(form.Values));
                }
            }
        }
    }

    private sealed record Relay(Method Method, IReadOnlyList<Expression> Arguments, AsyncLentLocations? Locations)
    {
        public HashSet<Parameter> Values(IReadOnlySet<Parameter>? incoming)
        {
            bool hasCell(LocalVariable local)
            {
                return Locations?.Contains(local) == true && !(local.Parameter is { } slot && incoming?.Contains(slot) == true);
            }

            HashSet<Parameter> values = [];
            for(var i = 0; i < Arguments.Count; i++)
            {
                var index = ValuePack.SlotOf(Method.ParametersList, Arguments.Count, i);
                if(index >= Method.ParametersList.Count)
                {
                    continue;
                }

                var parameter = Method.ParametersList[index];
                if(ByValue(Method, parameter, Arguments[i], hasCell))
                {
                    _ = values.Add(parameter);
                }
            }

            return values;
        }
    }

    private void Register(Method method, HashSet<Parameter> values)
    {
        if(!signatures.TryGetValue(method, out var forms))
        {
            signatures.Add(method, forms = []);
        }

        if(!forms.Exists(form => form.SetEquals(values)))
        {
            forms.Add(values);
            pending.Enqueue((method, values));
        }
    }

    public static (Method Slot, TypeSubstitution? Substitution) Contract(Method member, IMistType declarer)
    {
        if(declarer is ConstructedType { Definition: AbstractType contract } closing)
        {
            var substitution = TypeSubstitution.ForReceiver(closing);
            var slot = contract.MethodsList.Find(candidate => candidate.Name == member.Name
                && candidate.ParametersList.Exists(LendingConvention.HasValueClosing)
                && SlotSignatures.Answers(candidate, member, substitution, TypeSubstitution.Empty, interner: null));
            if(slot is not null)
            {
                return (slot, substitution);
            }
        }

        return (member, null);
    }

    private static bool AnswerByValue(Method answer, Parameter target, IReadOnlySet<Parameter>? values, Parameter slot)
    {
        return values?.Contains(slot) == true && Eligible(answer, target);
    }

    public static bool NeedsBridge(Method slot, Method answer, IReadOnlySet<Parameter>? values)
    {
        return slot.ParametersList.Zip(answer.ParametersList).Any(pair =>
            (LendingConvention.ByLocation(pair.First) && values?.Contains(pair.First) != true)
            != (LendingConvention.ByLocation(pair.Second) && !AnswerByValue(answer, pair.Second, values, pair.First)));
    }

    public static string Forward(Method slot, Method? answer, int index, IReadOnlySet<Parameter>? values)
    {
        var parameter = slot.ParametersList[index];
        var name = IdentifierSpelling.Of(parameter.Name);
        var byValue = values?.Contains(parameter) == true;
        if(answer is null || index >= answer.ParametersList.Count)
        {
            return byValue ? name : ArgumentKeywords.For(parameter, slot) + name;
        }

        var target = answer.ParametersList[index];
        var incomingCell = !byValue && AsyncLentLocations.TakesCell(slot, parameter);
        var targetValue = AnswerByValue(answer, target, values, parameter);
        if(!targetValue && AsyncLentLocations.TakesCell(answer, target))
        {
            return incomingCell ? name : $"new {AsyncLentLocations.CellType(TypeNameEmitter.Emit(parameter.Type))}({name})";
        }

        return (targetValue ? "" : ArgumentKeywords.For(target, answer)) + name + (incomingCell ? ".Value" : "");
    }

    private static bool Offers(Method method)
    {
        return method is not (Constructor or Operator or CastOperator)
            && (method.DeclaringType is ConcreteType or AbstractType || method.DeclaringBlock is not null)
            && method.ParametersList.Exists(parameter => Eligible(method, parameter));
    }

    private static bool Eligible(Method method, Parameter parameter)
    {
        return AsyncPromotion.EmitsAsync(method) ? LendingConvention.AllowsPrivateCopy(parameter) : LendingConvention.HasValueClosing(parameter);
    }

    private static bool ByValue(Method method, Parameter parameter, Expression argument, Func<LocalVariable, bool> hasCell)
    {
        return Eligible(method, parameter) && (!LendingConvention.ByLocation(parameter, argument.Type)
            || (AsyncPromotion.EmitsAsync(method) && LendingConvention.AllowsCopy(argument.Type)
                && argument is not ThisExpression && !(AsyncLentLocations.Lender(argument) is { } local && hasCell(local))));
    }

    public static bool ByValue(Method? callee, int index, Expression argument)
    {
        if(callee is null)
        {
            return false;
        }

        var method = AsyncPromotion.Declaration(callee);
        return index < method.ParametersList.Count && Offers(method) && ByValue(method, method.ParametersList[index], argument, LocalNames.HasCell);
    }

    public static bool ForwardsToLocation(Method method, IReadOnlySet<Parameter>? values)
    {
        return values is not null && !AsyncPromotion.EmitsAsync(method) && HasLocationForm(method);
    }

    private static bool HasLocationForm(Method method)
    {
        var forms = AsyncPromotion.Overloads?.signatures.GetValueOrDefault(method);
        return forms is null || forms.Exists(form => form.Count == 0);
    }

    public static IEnumerable<IReadOnlySet<Parameter>?> Forms(Method method)
    {
        if(!Offers(method))
        {
            yield return null;
            yield break;
        }

        var overloads = AsyncPromotion.Overloads;
        var forms = overloads?.signatures.GetValueOrDefault(method);
        if(overloads is null)
        {
            yield return method.ParametersList.Where(parameter => Eligible(method, parameter)).ToHashSet();
        }
        else if(forms is not null)
        {
            foreach(var form in forms.Where(form => form.Count > 0))
            {
                yield return form;
            }
        }

        if(HasLocationForm(method))
        {
            yield return null;
        }
    }
}