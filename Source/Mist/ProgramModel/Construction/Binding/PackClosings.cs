using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

/// <summary>
/// The concrete closings the program gives a declaration's type parameters, followed through every generic
/// declaration that forwards its own. A declaration is known by its first type parameter.
/// </summary>
internal sealed class PackClosings
{
    private const int Limit = 128;

    private readonly ILookup<TypeParameter, IReadOnlyList<IMistType>> uses;

    private readonly Dictionary<TypeParameter, IReadOnlyList<TypeParameter>> blocks = [];

    private readonly Dictionary<TypeParameter, List<IReadOnlyList<IMistType>>> known = [];

    private bool followed;

    public PackClosings(Model.ProgramModel model, IEnumerable<IReadOnlyList<TypeParameter>> declarations, bool answersSlots)
    {
        foreach(var block in model.Namespaces.Values.SelectMany(ns => ns.RegisteredExtensions).Where(block => block.TypeParametersList.Count > 0))
        {
            blocks[block.TypeParametersList[0]] = block.TypeParametersList;
        }

        uses = Uses(model, answersSlots).Where(use => use.Parameters.Count > 0).ToLookup(use => use.Parameters[0], use => use.Arguments);
        foreach(var declaration in declarations)
        {
            _ = known.TryAdd(declaration[0], []);
        }

        while(Grow())
        {
        }
    }

    public bool IsPartial(IReadOnlyList<TypeParameter> declaration)
    {
        return known[declaration[0]].Count >= Limit;
    }

    public IEnumerable<TypeSubstitution> Of(IEnumerable<IReadOnlyList<TypeParameter>> declarations)
    {
        IEnumerable<TypeSubstitution> closings = [TypeSubstitution.Empty];
        foreach(var declaration in declarations.Where(declaration => known[declaration[0]].Count > 0))
        {
            closings = closings.SelectMany(closing => known[declaration[0]]
                .Select(arguments => closing.Extend(TypeSubstitution.ForParameters(declaration, arguments))));
        }

        return closings;
    }

    private bool Grow()
    {
        var grew = false;
        followed = false;
        foreach(var head in known.Keys.ToList())
        {
            var closings = known[head];
            foreach(var arguments in uses[head].SelectMany(Close))
            {
                if(closings.Count < Limit && !closings.Exists(closing => closing.Zip(arguments).All(pair => TypeIdentity.Same(pair.First, pair.Second))))
                {
                    closings.Add(arguments);
                    grew = true;
                }
            }
        }

        return grew || followed;
    }

    private List<IReadOnlyList<IMistType>> Close(IReadOnlyList<IMistType> arguments)
    {
        var declarations = new Dictionary<TypeParameter, IReadOnlyList<TypeParameter>>();
        foreach(var parameter in arguments.SelectMany(TypeParameterOccurrences.In))
        {
            if(DeclarationOf(parameter) is not { } declaration)
            {
                return [];
            }

            declarations[declaration[0]] = declaration;
        }

        if(declarations.Count == 0)
        {
            return [arguments];
        }

        foreach(var head in declarations.Keys)
        {
            followed |= known.TryAdd(head, []);
        }

        return declarations.Keys.Any(head => known[head].Count == 0) ? [] : [.. Of(declarations.Values).Take(Limit)
            .Select(closing => (IReadOnlyList<IMistType>)[.. arguments.Select(argument => closing.Apply(argument, interner: null))])
            .Where(closed => !closed.SelectMany(TypeParameterOccurrences.In).Any())];
    }

    private IReadOnlyList<TypeParameter>? DeclarationOf(TypeParameter parameter)
    {
        return parameter.DeclaringMethod?.TypeParametersList
            ?? (parameter.DeclaringType as IHasTypeParameters)?.TypeParametersList
            ?? blocks.Values.FirstOrDefault(block => block.Contains(parameter));
    }

    private static IEnumerable<(IReadOnlyList<TypeParameter> Parameters, IReadOnlyList<IMistType> Arguments)> Uses(Model.ProgramModel model, bool answersSlots)
    {
        foreach(var constructed in model.TypeInterner.ConstructedTypes)
        {
            for(var type = constructed; type is not null; type = type.Enclosing)
            {
                if(type.Definition is IHasTypeParameters generic)
                {
                    yield return (generic.TypeParametersList, type.TypeArguments);
                }
            }
        }

        foreach(var (method, arguments) in model.GenericCalls.All())
        {
            yield return (method.TypeParametersList, arguments);
        }

        var blockCalls = model.GenericCalls.OfBlocks().Concat(model.GenericCalls.All().Select(call => call.Method))
            .Select(method => (Block: method.DeclaringBlock, Closing: (TypeSubstitution?)method.BlockClosing))
            .Concat(model.GenericCalls.Reads().Select(read => (read.Block, read.BlockClosing)));
        foreach(var (block, closing) in blockCalls)
        {
            if(block is { TypeParametersList: { Count: > 0 } parameters } && closing is not null)
            {
                yield return (parameters, [.. parameters.Select(parameter => closing.Apply(parameter, interner: null))]);
            }
        }

        if(answersSlots)
        {
            foreach(var (_, slot, answer, _) in model.TypesByFQN.Values.OfType<ConcreteType>().Where(type => type.Assembly.HasMistSource)
                .SelectMany(type => ContextCalls.Answers(type, model.TypeInterner)).Where(answer => answer.Slot.TypeParametersList.Exists(TupleReadBinding.Open)).ToList())
            {
                yield return (answer.Member.TypeParametersList, slot.TypeParametersList);
            }
        }
    }
}