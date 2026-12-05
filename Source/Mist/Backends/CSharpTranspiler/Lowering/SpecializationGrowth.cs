using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed class SpecializationGrowth(ProgramModelClass model, DiagnosticBag diagnostics)
{
    private readonly Dictionary<TypeParameter, List<Edge>> outgoing = [];
    private readonly HashSet<(TypeParameter From, TypeParameter To, bool Strict)> seen = [];
    private readonly List<Edge> growing = [];

    public bool Unbounded { get; private set; }

    public bool Reaches(IHasTypeParameters declaration, IReadOnlyList<IMistType> arguments, IReadOnlyList<TypeParameter> own)
    {
        var changed = false;

        foreach(var (target, argument) in declaration.TypeParametersList.Zip(arguments))
        {
            if(target.IsPack || target.IsDependent)
            {
                continue;
            }

            foreach(var (source, strict) in Occurrences(argument, strict: false))
            {
                if(source.IsPack || source.IsDependent || !own.Contains(source) || !seen.Add((source, target, strict)))
                {
                    continue;
                }

                var edge = new Edge(source, target, declaration, arguments, argument);
                if(!outgoing.TryGetValue(source, out var edges))
                {
                    edges = [];
                    outgoing[source] = edges;
                }

                edges.Add(edge);

                if(strict)
                {
                    growing.Add(edge);
                }

                changed = true;
            }
        }

        if(changed && growing.FirstOrDefault(ReturnsToSource) is { } cycle)
        {
            Report(cycle);
            Unbounded = true;
        }

        return Unbounded;
    }

    private bool ReturnsToSource(Edge growth)
    {
        var pending = new Stack<TypeParameter>();
        var visited = new HashSet<TypeParameter>();
        pending.Push(growth.To);

        while(pending.TryPop(out var parameter))
        {
            if(ReferenceEquals(parameter, growth.From))
            {
                return true;
            }

            if(visited.Add(parameter) && outgoing.TryGetValue(parameter, out var edges))
            {
                foreach(var edge in edges)
                {
                    pending.Push(edge.To);
                }
            }
        }

        return false;
    }

    // Union normalization flattens and deduplicates, so only a constructor that survives normalization adds depth.
    private static IEnumerable<(TypeParameter Parameter, bool Strict)> Occurrences(IMistType argument, bool strict)
    {
        if(argument is TypeParameter parameter)
        {
            yield return (parameter, strict);
            yield break;
        }

        IReadOnlyList<IMistType> children = argument switch
        {
            UnionType union => union.Constituents,
            ConstructedType constructed => constructed.Enclosing is { } enclosing
                ? [.. constructed.TypeArguments, enclosing] : constructed.TypeArguments,
            TupleType tuple => tuple.ElementTypes,
            NamedTupleType tuple => tuple.ElementTypes,
            FunctionType function => [.. function.ParameterTypes, function.ReturnType],
            RefinedType refined => [refined.BaseType],
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            SpreadType spread => [spread.Operand],
            _ => [],
        };

        var nested = strict || argument is ConstructedType or TupleType or NamedTupleType or FunctionType;

        foreach(var child in children)
        {
            foreach(var occurrence in Occurrences(child, nested))
            {
                yield return occurrence;
            }
        }
    }

    private void Report(Edge edge)
    {
        var (symbol, name, fallback) = edge.Declaration switch
        {
            Method method => (DiagnosticSnapshot.Symbol(method, method.Name), method.Name, method.DeclarationNode),
            MemberType type => (BackendFacts.Symbol(type, "", MistType.StripArity(type.Name)), MistType.StripArity(type.Name), type.DeclarationNode),
            _ => throw new InvalidOperationException(),
        };
        var node = model.ConstructorConstraintClosures.Closings
            .FirstOrDefault(closing => ReferenceEquals(closing.Parameter, edge.To) && ReferenceEquals(closing.Argument, edge.Argument))?.Node
            ?? fallback;
        var use = new NameValue($"{name}<{string.Join(", ", edge.Arguments.Select(TypeDisplay.Mist))}>");

        if(node is SyntaxNode at)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.UnboundedSpecialization, at, null, symbol, use);
        }
        else
        {
            diagnostics.ReportTyped(BackendDiagnostics.UnboundedSpecialization, new Absent(AbsenceReason.SyntheticWithoutRoot), symbol, use);
        }
    }

    private sealed record Edge(TypeParameter From, TypeParameter To, IHasTypeParameters Declaration,
        IReadOnlyList<IMistType> Arguments, IMistType Argument);
}