using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class AbstractDispatch
{
    /// <summary>
    /// The abstract's type parameters that the member's constraints name, directly or through one another's, where the
    /// closing's argument is no type C# takes as a constraint: a struct, a sealed or intrinsic class, a union or a
    /// tuple. A private route and copy keep each as a type parameter of their own rather than spell it at the
    /// closing, and take a hidden value of it beside the slot values so that a call inside a copy, which names no type
    /// arguments, still lets C# infer it. An argument C# does take is spelled, so the route can still call a member of
    /// the conformer's own that answers the closing under a constraint naming it. Sibling routes keep the same
    /// parameter where it occurs in their signature so the calls between copies share its type and witnesses.
    /// </summary>
    private static List<TypeParameter> Kept(Method member, ConstructedType closing, IEnumerable<TypeParameter> inherited)
    {
        var declared = member.SourceDeclaration ?? member;

        if(declared.DeclaringType is not AbstractType definition)
        {
            return [];
        }

        var slots = AbstractClosingEmitter.Slots(definition);
        var named = new HashSet<TypeParameter>(inherited, ReferenceEqualityComparer.Instance);
        var pending = new Queue<TypeParameter>(declared.TypeParametersList.Concat(named));

        while(pending.TryDequeue(out var parameter))
        {
            foreach(var type in parameter.ConstraintsList.SelectMany(constraint => constraint switch
            {
                TypeConstraint typed => [typed.ConstraintType],
                ConstructorConstraint constructor => constructor.ParameterTypes,
                _ => [],
            }))
            {
                foreach(var found in TypeParameterOccurrences.In(type))
                {
                    if(definition.TypeParametersList.Exists(each => ReferenceEquals(each, found)) && !slots.Contains(found)
                        && (found.Ordinal >= closing.TypeArguments.Count || !Constrains(closing.TypeArguments[found.Ordinal])) && named.Add(found))
                    {
                        pending.Enqueue(found);
                    }
                }
            }
        }

        return [.. definition.TypeParametersList.Where(named.Contains)];
    }

    private static Dictionary<Method, List<TypeParameter>> KeptByRoute(List<Answering> answers, ConstructedType closing)
    {
        var kept = answers.ToDictionary(answer => answer.Member, answer => Kept(answer.Member, closing, []));
        if(!kept.Values.Any(parameters => parameters.Count > 0))
        {
            return kept;
        }

        var signatures = kept.Keys.ToDictionary(member => member, RouteSignatureParameters);
        var calls = answers.Where(answer => answer.SomeDefault).Select(answer => answer.Member).Where(member => member.Body is not null)
            .ToDictionary(member => member, member => BodyWalker.DescendantsAndSelf(member.Body!)
                .Select(SiblingRoute).OfType<Method>().Where(kept.ContainsKey).Distinct().ToList());

        bool changed;
        do
        {
            changed = false;
            foreach(var (caller, callees) in calls)
            {
                foreach(var callee in callees)
                {
                    var existing = kept[callee];
                    var required = kept[caller].Where(signatures[callee].Contains).Except(existing).ToList();
                    if(required.Count > 0)
                    {
                        kept[callee] = Kept(callee, closing, existing.Concat(required));
                        changed = true;
                    }
                }
            }
        }
        while(changed);

        return kept;
    }

    private static HashSet<TypeParameter> RouteSignatureParameters(Method member)
    {
        var found = TypeParameterOccurrences.In(member.ReturnType);
        foreach(var parameter in member.ParametersList)
        {
            TypeParameterOccurrences.Collect(parameter.Type, found);
        }

        return found;
    }

    private static Method? SiblingRoute(object node)
    {
        var method = node switch
        {
            InvocationExpression call when Operands.ReceiverOf(call) is null or ThisExpression => call.Method,
            FunctionReferenceExpression { Receiver: null or ThisExpression } reference => reference.Method,
            _ => null,
        };
        return method?.SourceDeclaration ?? method;
    }

    private static string ForwardAnswer(Method member, Method answer, ConstructedType closing, List<TypeParameter> kept)
    {
        var arguments = MethodEmitter.ForwardingArguments(member, answer,
            spell: kept.Count == 0 ? null : parameter => ForwardClosedArgument(member, answer, parameter, closing, kept));
        var call = $"this.{DistinctName(answer) ?? IdentifierSpelling.Of(answer.Name)}{MethodEmitter.ForwardingTypeArguments(member, answer)}({arguments})"
            + (AsyncPromotion.IsPromoted(answer) ? ".GetAwaiter().GetResult()" : "");
        if(kept.Count == 0)
        {
            return call;
        }

        var (open, closed) = RouteTypes(member.ReturnType, closing, kept);
        var reference = member.Modifiers.IsRef ? member.Modifiers.ReturnsReadonlyRef ? "in " : "ref " : "";
        return Retype(call, closed, open, reference);
    }

    private static string? ForwardClosedArgument(Method member, Method answer, Parameter parameter, ConstructedType closing, List<TypeParameter> kept)
    {
        var index = member.ParametersList.IndexOf(parameter);
        var target = answer.ParametersList[index];
        var (open, closed) = RouteTypes(parameter.Type, closing, kept);
        if(open == closed)
        {
            return null;
        }

        var name = IdentifierSpelling.Of(parameter.Name);
        var keyword = ArgumentKeywords.For(target, answer);
        if(AsyncLentLocations.TakesCell(member, parameter))
        {
            if(AsyncLentLocations.TakesCell(answer, target))
            {
                return Retype(name, AsyncLentLocations.CellType(open), AsyncLentLocations.CellType(closed), "");
            }

            name += ".Value";
        }
        else if(AsyncLentLocations.TakesCell(answer, target))
        {
            return $"new {AsyncLentLocations.CellType(closed)}({Retype(name, open, closed, "")})";
        }

        return ArgumentKeywords.Prefix(target, answer) + Retype(name, open, closed, keyword);
    }

    private static (string Open, string Closed) RouteTypes(IMistType type, ConstructedType closing, List<TypeParameter> kept)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);
        using var retained = TypeNameEmitter.Substituting(Keeping(substitution, kept));
        return (TypeNameEmitter.Emit(type), TypeNameEmitter.Emit(substitution.Apply(type, interner: null)));
    }

    private static string Retype(string expression, string from, string to, string keyword)
    {
        if(from == to)
        {
            return expression;
        }

        if(keyword.Length == 0)
        {
            return $"({to})(object)({expression}!)";
        }

        // The explicit interface entry fixes every kept argument to its exact closed CLR type.
        var intrinsics = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        var location = keyword == "in " ? $"{intrinsics}.AsRef(in {expression})" : expression;
        return $"{intrinsics}.As<{from}, {to}>(ref {location})";
    }

    private static IReadOnlyList<ConstructorFactoryWitness> KeptFactories(List<TypeParameter> kept, ConstructedType closing)
    {
        var substitution = TypeSubstitution.ForReceiver(closing);
        return ConstructorWitnesses.Of(kept).Where(factory =>
            ConstructorWitnesses.NeedsConstructionInputs(substitution.Apply(factory.Parameter, interner: null))).ToList();
    }

    internal static bool Constrains(IMistType argument)
    {
        return argument switch
        {
            TypeParameter parameter => !SlotRoutes.IsValueRouted(parameter),
            ConstructedType constructed => constructed.Definition is AbstractType or ClassType { IsSealed: false, IsIntrinsic: false },
            AbstractType or ClassType { IsSealed: false, IsIntrinsic: false } => true,
            _ => false,
        };
    }

    public static TypeSubstitution KeepingSlots(ConstructedType closing)
    {
        return Keeping(TypeSubstitution.ForReceiver(closing), [.. AbstractClosingEmitter.Slots(closing.Definition)]);
    }

    private static TypeSubstitution Keeping(TypeSubstitution substitution, List<TypeParameter> kept)
    {
        return kept.Aggregate(substitution, (each, parameter) => each.With(parameter, parameter));
    }

    private static string WithKept(string signature, string name, List<TypeParameter> kept,
        IReadOnlyList<ConstructorFactoryWitness> factories)
    {
        if(kept.Count == 0)
        {
            return signature;
        }

        var at = signature.IndexOf(name, StringComparison.Ordinal) + name.Length;
        var types = string.Join(", ", kept.Select(DependentCarrierNames.Parameter));
        var spliced = signature[at] == '<' ? signature.Insert(at + 1, $"{types}, ") : signature.Insert(at, $"<{types}>");
        var open = spliced.IndexOf('(', at) + 1;
        var hidden = string.Join(", ", kept.Select(parameter => $"{DependentCarrierNames.Parameter(parameter)} {KeptName(parameter)}")
            .Concat(ConstructorWitnesses.Parameters(factories)));

        return spliced.Insert(open, spliced[open] == ')' ? hidden : $"{hidden}, ");
    }

    private static string KeptName(TypeParameter parameter)
    {
        return Unspellable([DependentCarrierNames.Parameter(parameter), "Kept"]);
    }

    private static string KeptTypeArguments(List<string> kept, string forwarding)
    {
        return kept.Count == 0 ? forwarding : $"<{string.Join(", ", forwarding.Length == 0 ? kept : [.. kept, forwarding[1..^1]])}>";
    }

    private static string Joined(List<string> kept, string arguments)
    {
        return string.Join(", ", kept.Append(arguments).Where(argument => argument.Length > 0));
    }

    public static string RouteTypeArguments(string? name, string written)
    {
        return written.Length > 0 && routing is { } routes && Routed(name) is { } member && routes.Kept[member] is { Count: > 0 } kept
            ? KeptTypeArguments(kept.ConvertAll(TypeNameEmitter.Emit), written)
            : written;
    }

    private static Method? Routed(string? name)
    {
        return routing is { } routes && name is not null ? routes.Kept.Keys.FirstOrDefault(member => RouteName(member, routes.Spelled) == name) : null;
    }
}