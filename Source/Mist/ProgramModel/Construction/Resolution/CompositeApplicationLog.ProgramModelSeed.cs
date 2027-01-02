using Mist.ProgramModel.Contracts.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

internal enum CompositeKind
{
    Union,
    Tuple,
    Array,
    TypeArgument,
    Function,
}

internal interface IApplicationScope
{
}

internal interface IAliasClosing
{
    IMistType? ArgumentOf(ITypeParameter parameter);
}

internal sealed class CompositeApplication(
    CompositeKind kind, IReadOnlyList<IMistType> parts, SyntaxNode node, IApplicationScope? writtenIn, bool throughAlias, bool fromLiteral)
{
    public CompositeKind Kind { get; } = kind;

    public IReadOnlyList<IMistType> Parts { get; } = parts;

    public SyntaxNode Node { get; } = node;

    public IApplicationScope? WrittenIn { get; } = writtenIn;

    public bool ThroughAlias { get; } = throughAlias;

    public bool FromLiteral { get; } = fromLiteral;
}

internal sealed class CompositeApplicationLog
{
    private readonly List<CompositeApplication> applications = [];

    public IReadOnlyList<CompositeApplication> Applications => applications;

    public void Absorb(CompositeApplicationLog attempted)
    {
        applications.AddRange(attempted.applications);
    }

    public void Record(CompositeKind kind, IReadOnlyList<IMistType> parts, SyntaxNode node, IApplicationScope? writtenIn, bool fromLiteral)
    {
        applications.Add(new CompositeApplication(kind, parts, node, writtenIn, throughAlias: false, fromLiteral));
    }

    public void RecordClosing(IMistType open, IAliasClosing closing, SyntaxNode node, IApplicationScope? writtenIn)
    {
        switch(open)
        {
            case IUnionType union:
                RecordComposite(CompositeKind.Union, union.Constituents, closing, node, writtenIn);
                break;

            case ITupleType tuple:
                RecordComposite(CompositeKind.Tuple, tuple.ElementTypes, closing, node, writtenIn);
                break;

            case IConstructedType constructed:
                RecordConstruction(constructed, closing, node, writtenIn);
                break;

            case IFunctionType function:
                RecordInside(function.ParameterTypes, closing, node, writtenIn);
                RecordClosing(function.ReturnType, closing, node, writtenIn);
                break;
        }
    }

    private void RecordConstruction(IConstructedType constructed, IAliasClosing closing, SyntaxNode node, IApplicationScope? writtenIn)
    {
        var arguments = constructed.TypeArguments;
        if(arguments.Count > 0 && constructed.Definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName)
        {
            RecordClosed(CompositeKind.Array, arguments, 1, closing, node, writtenIn);
            RecordInside(arguments, closing, node, writtenIn);
        }
        else
        {
            RecordComposite(CompositeKind.TypeArgument, arguments, closing, node, writtenIn);
        }
    }

    private void RecordComposite(
        CompositeKind kind, IReadOnlyList<IMistType> parts, IAliasClosing closing, SyntaxNode node, IApplicationScope? writtenIn)
    {
        RecordClosed(kind, parts, parts.Count, closing, node, writtenIn);
        RecordInside(parts, closing, node, writtenIn);
    }

    private void RecordInside(IReadOnlyList<IMistType> parts, IAliasClosing closing, SyntaxNode node, IApplicationScope? writtenIn)
    {
        foreach(var part in parts)
        {
            RecordClosing(part, closing, node, writtenIn);
        }
    }

    private void RecordClosed(
        CompositeKind kind, IReadOnlyList<IMistType> parts, int count, IAliasClosing closing, SyntaxNode node, IApplicationScope? writtenIn)
    {
        var closed = new List<IMistType>();
        for(var i = 0; i < count; i++)
        {
            if(parts[i] is ITypeParameter parameter && closing.ArgumentOf(parameter) is { } argument)
            {
                closed.Add(argument);
            }
        }

        if(closed.Count > 0)
        {
            applications.Add(new CompositeApplication(kind, closed, node, writtenIn, throughAlias: true, fromLiteral: false));
        }
    }
}