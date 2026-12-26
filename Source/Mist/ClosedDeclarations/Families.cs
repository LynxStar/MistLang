using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ClosedDeclarations;

internal sealed class Family(IHasTypeParameters definition)
{
    public IHasTypeParameters Definition { get; } = definition;
    public List<IReadOnlyList<IMistType>> Closings { get; } = [];
    public List<IReadOnlyList<IMistType>> Open { get; } = [];
    public string? Refusal { get; set; }

    public static bool Same(IReadOnlyList<IMistType> left, IReadOnlyList<IMistType> right)
    {
        return left.Count == right.Count && left.Zip(right).All(pair => TypeIdentity.Same(pair.First, pair.Second));
    }

    public void Use(IReadOnlyList<IMistType> arguments)
    {
        var list = arguments.Any(argument => TypeParameterOccurrences.In(argument).Count > 0) ? Open : Closings;
        if(!list.Exists(previous => Same(arguments, previous)))
        {
            list.Add(arguments);
        }
    }

    public string Row()
    {
        var name = Definition switch
        {
            MistType type => type.FullyQualifiedName,
            Method method => $"{method.DeclaringType?.FullyQualifiedName ?? method.DeclaringBlock?.CarrierName}.{method.Name}@{method.DeclarationNode?.Span.Start}",
            ExtensionBlock block => block.CarrierName,
            _ => throw new InvalidOperationException(),
        };
        return string.Join('\t', Definition.GetType().Name, name, Closings.Count, Open.Count, Refusal ?? "candidate",
            string.Join(" | ", Closings.Concat(Open).Select(args => string.Join(", ", args.Select(t => t.FullyQualifiedName)))));
    }

    public string? Check()
    {
        var slots = Definition.TypeParametersList;
        if(slots.Exists(slot => slot.IsPack))
        {
            return "pack";
        }

        if(slots.Exists(slot => slot.IsDependent))
        {
            return "dependent slot";
        }

        if(Definition is Method method)
        {
            if(method.DeclaringType is not ConcreteType { TypeParametersList.Count: 0, DeclaringType: null })
            {
                return "other method host";
            }

            if(method.Body is null || method.Modifiers.IsIntrinsic || method is Constructor or Operator)
            {
                return "special method";
            }
        }
        else if(Definition is ConcreteType type)
        {
            if(type.IsSupplied || type.BaseType is not null || type.BaseAbstractTypes.Any(baseType => !ReferenceEquals(baseType, type.DerivedCloneConformance)) || type.ConformancesList.Count > 0)
            {
                return "supplied or inheritance";
            }

            if(type.DeclaringType is not null || type.NestedTypes.Count > 0 || type.MethodsList.Exists(m => m.TypeParametersList.Count > 0))
            {
                return "nested declaration";
            }
        }
        else
        {
            return "other declaration kind";
        }

        if(Closings.Count == 0)
        {
            return Open.Count > 0 ? "open only" : "no closing recorded";
        }

        if(Open.Exists(args => Definition is not ConcreteType || !args.SequenceEqual(slots)))
        {
            return "open use";
        }

        if(Closings.Any(args => args.Any(TypeParameterOccurrences.BearsUnknown)))
        {
            return "unknown argument";
        }

        if(Closings.Any(args => args.Count != slots.Count || args.Any(arg => arg is not (ConcreteType or EnumType))))
        {
            return "non-simple argument";
        }

        return null;
    }
}

internal static class Families
{
    public static IReadOnlyList<IMistType> Arguments(Expression receiver)
    {
        return receiver switch
        {
            MemberAccessExpression access => access.TypeArguments,
            MethodReferenceExpression reference => reference.TypeArguments,
            _ => [],
        };
    }

    public static Dictionary<IHasTypeParameters, Family> Collect(Model model)
    {
        var types = SourceTypes.Of(model).ToList();
        var blocks = SourceTypes.ExtensionsOf(model).ToList();
        var nodes = SourceBodies.Of(model).SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root)).ToList();
        var methods = types.OfType<MemberType>().SelectMany(type => type.EnumerateDelegates())
            .Concat(blocks.SelectMany(block => block.MethodsList))
            .Concat(nodes.OfType<LocalFunctionStatement>().Select(local => local.Function));
        var families = types.OfType<IHasTypeParameters>().Concat(blocks).Concat(methods)
            .Where(item => item.TypeParametersList.Count > 0).Distinct().ToDictionary(item => item, item => new Family(item));

        var paths = SourceTypes.UnitsOf(model).Select(unit => unit.Unit.SourcePath).ToHashSet(StringComparer.Ordinal);
        var registry = model.ConstructorConstraintClosures;
        var uses = ClosingDependencies.Recorded(registry.TypeClosings, registry.MemberClosings, model.CompositeApplications.Applications, model.TypeInterner)
            .Concat(ClosingDependencies.InBodies(SourceBodies.Of(model))).ToList();
        var seeds = uses.Where(use => use.Node is { } node && DiagnosticHelper.ResolveLocation(node).Location.Path is { } path && paths.Contains(path));
        var scopes = families.Values.ToLookup(family => family.Definition switch
        {
            Method method => method.Scope,
            ExtensionBlock block => block.Scope,
            _ => null,
        });
        var survey = new DeclarationClosings(new ClosingDependencies(uses), model.TypeInterner);
        var reached = survey.Reach(seeds, call =>
        {
            foreach(var family in scopes[call.Target])
            {
                family.Use(family.Definition.TypeParametersList.ConvertAll(slot => call.Substitution.Apply(slot, model.TypeInterner)));
            }
        });
        foreach(var use in reached)
        {
            if(use.Type is ConstructedType { Definition: IHasTypeParameters definition } type && families.TryGetValue(definition, out var family))
            {
                family.Use(type.TypeArguments);
            }
        }

        void record(Method method, IReadOnlyList<IMistType> arguments)
        {
            if(families.TryGetValue(method.SourceDeclaration ?? method, out var family))
            {
                family.Use(arguments);
            }
        }

        foreach(var (method, arguments) in model.GenericCalls.All())
        {
            record(method, arguments);
        }

        foreach(var node in nodes)
        {
            if(node is InvocationExpression { Method: { } called } call)
            {
                record(called, Arguments(call.Receiver));
            }
            else if(node is FunctionReferenceExpression reference)
            {
                record(reference.Method, reference.TypeArguments);
            }
        }

        foreach(var family in families.Values)
        {
            family.Refusal = family.Check();
        }

        return families;
    }

    public static void Report(IEnumerable<Family> families)
    {
        if(Environment.GetEnvironmentVariable("MIST_SPIKE_CLOSED_REPORT") is { } path)
        {
            File.WriteAllLines(path, families.Select(family => family.Row()));
        }
    }
}