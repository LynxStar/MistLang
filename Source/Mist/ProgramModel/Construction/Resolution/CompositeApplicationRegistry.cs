using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Written composite types and types of bound tuple literals, with their component types. An alias
/// resolves its right-hand side once and every use of the alias reaches the result, so a rule that
/// judges what a composite may hold judges each written one here, once, where it was written. A generic
/// alias closed at a use is recorded there too, but only with what its parameters were closed by -- a
/// type argument it hands on included -- since the rest was recorded where the alias was written.
/// </summary>
internal sealed class CompositeApplicationRegistry
{
    private readonly List<CompositeApplication> applications = [];

    public IReadOnlyList<CompositeApplication> Applications => applications;

    public void Absorb(CompositeApplicationRegistry attempted)
    {
        applications.AddRange(attempted.applications);
    }

    public void Record(CompositeKind kind, IReadOnlyList<IMistType> parts, SyntaxNode node, Scope? boundIn = null, bool fromLiteral = false)
    {
        applications.Add(new CompositeApplication(kind, parts, node, boundIn, FromLiteral: fromLiteral));
    }

    public void RecordClosing(
        IMistType open, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments, SyntaxNode node, Scope? boundIn)
    {
        RecordClosing(open, TypeSubstitution.ForParameters(parameters, arguments).Bindings, node, boundIn);
    }

    public void RecordClosing(
        IMistType open, IReadOnlyDictionary<TypeParameter, IMistType> bindings, SyntaxNode node, Scope? boundIn)
    {
        switch(open)
        {
            case UnionType union:
                RecordClosed(CompositeKind.Union, union.Constituents, bindings, node, boundIn);
                Recurse(union.Constituents, bindings, node, boundIn);
                break;

            case NamedTupleType named:
                RecordClosing(named.Underlying, bindings, node, boundIn);
                break;

            case TupleType tuple:
                RecordClosed(CompositeKind.Tuple, tuple.ElementTypes, bindings, node, boundIn);
                Recurse(tuple.ElementTypes, bindings, node, boundIn);
                break;

            case ConstructedType { TypeArguments.Count: > 0 } constructed:
                var array = constructed.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName;
                RecordClosed(
                    array ? CompositeKind.Array : CompositeKind.TypeArgument, array ? [constructed.TypeArguments[0]] : constructed.TypeArguments,
                    bindings, node, boundIn);
                Recurse(constructed.TypeArguments, bindings, node, boundIn);
                break;

            case FunctionType function:
                Recurse([.. function.ParameterTypes, function.ReturnType], bindings, node, boundIn);
                break;
        }
    }

    private void Recurse(
        IReadOnlyList<IMistType> parts, IReadOnlyDictionary<TypeParameter, IMistType> bindings, SyntaxNode node, Scope? boundIn)
    {
        foreach(var part in parts)
        {
            RecordClosing(part, bindings, node, boundIn);
        }
    }

    private void RecordClosed(
        CompositeKind kind, IReadOnlyList<IMistType> parts, IReadOnlyDictionary<TypeParameter, IMistType> bindings,
        SyntaxNode node, Scope? boundIn)
    {
        var closed = parts
            .Select(part => part is TypeParameter parameter ? bindings.GetValueOrDefault(parameter) : null)
            .OfType<IMistType>()
            .ToList();

        if(closed.Count > 0)
        {
            applications.Add(new CompositeApplication(kind, closed, node, boundIn, ThroughAlias: true));
        }
    }
}

internal enum CompositeKind
{
    Union,
    Tuple,
    Array,
    TypeArgument,
    Function,
}

/// <param name="Parts">A function's parameters, then its result last.</param>
internal sealed record CompositeApplication(
    CompositeKind Kind, IReadOnlyList<IMistType> Parts, SyntaxNode Node, Scope? BoundIn = null, bool ThroughAlias = false, bool FromLiteral = false);