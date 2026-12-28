using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

/// <summary>
/// The node that wrote the type owns the captures made for its dependent slots.
/// </summary>
internal sealed class SlotValueBinder(BindingContext ctx, BuilderContext context) : ISlotValueBinder
{
    private readonly List<SlotCapture> captures = [];

    public IReadOnlyList<SlotCapture> Captures => captures;

    public ISlotValueBinder Fork(BuilderContext trial)
    {
        return new SlotValueBinder(ctx.Fork(out _), trial);
    }

    public IMistType? Bind(QualifiedIdentifierNode name, TypeParameter slot)
    {
        var value = IdentifierBinder.BindName(name, name.IDENTIFIER.Lexeme, ctx, context);

        foreach(var segment in name.IDENTIFIERs)
        {
            value = PostfixBinder.BindMemberAccess(name, value, segment.Lexeme, ctx, context);
        }

        if(Capture(value, slot, QualifiedNameHelper.Build(name), context.ProgramModel.TypeInterner) is not { } capture)
        {
            return ErrorType.Instance;
        }

        captures.Add(capture);
        return capture.Value;
    }

    public static SlotCapture? CaptureLength(Expression size, ExpressionNode written, WellKnownType definition, BuilderContext context)
    {
        return context.Resolver.LookupWellKnown(definition) is IHasTypeParameters { TypeParametersList: [_, { IsDependent: true } length] }
            ? Capture(size, length, Written(written, "length"), context.ProgramModel.TypeInterner, converted: true)
            : null;
    }

    public static SlotCapture? Capture(Expression value, TypeParameter slot, string writtenName, TypeInterner interner, bool converted = false)
    {
        if(value.Type is ErrorType || PriorFailure.Of(value) || slot.Domain is not { } domain || InstanceSlotRead.Contract(slot) is not { } contract)
        {
            return null;
        }

        var capture = new SlotCapture(
            writtenName, contract, ConversionRelation.Unrefined(domain),
            converted ? value : ImplicitConversions.At(value, contract, interner), value.Node.Span.Start);
        interner.Made(capture);
        return capture;
    }

    public static string Written(Storm.Runtime.SyntaxNode node, string otherwise)
    {
        return node.Origin is ParsedOrigin { Source.Contents: var contents } && node.Span.End <= contents.Length
            ? contents[node.Span.Start..node.Span.End].Trim()
            : otherwise;
    }
}