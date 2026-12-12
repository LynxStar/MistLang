using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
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

        Propagate(relays);
        foreach(var caller in relays.Keys)
        {
            if(!caller.Modifiers.IsStatic || !signatures.ContainsKey(caller))
            {
                Register(caller, []);
            }
        }

        Propagate(relays);
    }

    private void Propagate(Dictionary<Method, List<Relay>> relays)
    {
        while(pending.TryDequeue(out var form))
        {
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
            for(var i = 0; i < Math.Min(Arguments.Count, Method.ParametersList.Count); i++)
            {
                var parameter = Method.ParametersList[i];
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
            if(AsyncPromotion.EmitsAsync(method))
            {
                pending.Enqueue((method, values));
            }
        }
    }

    private static bool Offers(Method method)
    {
        return method is { ImplementedClosing: null } and not (Constructor or Operator or CastOperator)
            && (method.DeclaringType is ConcreteType || method.DeclaringBlock is not null)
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

        if(!method.Modifiers.IsStatic || !AsyncPromotion.EmitsAsync(method) || forms is null || forms.Exists(form => form.Count == 0))
        {
            yield return null;
        }
    }
}