using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal sealed class SlotValueBinder(BindingContext ctx, BuilderContext context) : ISlotValueBinder, ISlotSteps
{
    private readonly List<SlotCapture> captures = [];

    private static CaptureFacts Facts { get; } = new();

    public IReadOnlyList<SlotCapture> Captures => captures;

    public ISlotValueBinder Fork(BuilderContext trial)
    {
        return new SlotValueBinder(ctx.Fork(out _), trial);
    }

    public IMistType? Bind(QualifiedIdentifierNode name, TypeParameter slot)
    {
        return SlotValues.Bind(name, slot, this, Facts, context.ProgramModel.TypeInterner);
    }

    IFailureValue ISlotSteps.Identifier(QualifiedIdentifierNode name, string head)
    {
        return IdentifierBinder.BindName(name, head, ctx, context);
    }

    IFailureValue ISlotSteps.Member(QualifiedIdentifierNode name, IFailureValue receiver, string segment)
    {
        return PostfixBinder.BindMemberAccess(name, (Expression)receiver, segment, ctx, context);
    }

    IMistType ISlotSteps.Publish(IAliasName capture)
    {
        var local = (SlotCapture)capture;
        captures.Add(local);
        return local.Value;
    }

    IMistType ISlotSteps.ErrorType()
    {
        return ErrorType.Instance;
    }

    public static SlotCapture? CaptureLength(Expression size, ExpressionNode written, WellKnownType definition, BuilderContext context)
    {
        return (SlotCapture?)SlotValues.Length(context.Resolver.LookupWellKnown(definition) as IHasTypeParameters,
            size, written, Facts, context.ProgramModel.TypeInterner);
    }

    public static SlotCapture? Capture(Expression value, TypeParameter slot, string writtenName, TypeInterner interner, bool converted = false)
    {
        return (SlotCapture?)SlotValues.Capture(value, slot, writtenName, converted, Facts, interner);
    }

    public static string Written(SyntaxNode node, string otherwise)
    {
        return SlotValues.Written(Facts.Contents(node), node.Span.Start, node.Span.End, otherwise);
    }

    private sealed class CaptureFacts : ISlotCaptureFacts
    {
        public bool IsError(IMistType entity)
        {
            return entity is ErrorType;
        }

        public bool Failed(IFailureValue value)
        {
            return PriorFailure.Of((Expression)value);
        }

        public IMistType? Contract(ITypeParameter slot)
        {
            return InstanceSlotRead.Contract((TypeParameter)slot);
        }

        public IMistType Unrefined(IMistType domain)
        {
            return ConversionRelation.Unrefined(domain);
        }

        public IFailureValue Convert(IFailureValue value, IMistType contract, object interner)
        {
            return ImplicitConversions.At((Expression)value, contract, (TypeInterner)interner);
        }

        public int Position(IFailureValue value)
        {
            return ((Expression)value).Node.Span.Start;
        }

        public IAliasName Create(string spelling, IMistType contract, IMistType domain, IFailureValue initializer, int position)
        {
            return new SlotCapture(spelling, contract, domain, (Expression)initializer, position);
        }

        public void Register(object interner, IAliasName capture)
        {
            ((TypeInterner)interner).Made((SlotCapture)capture);
        }

        public bool Dependent(ITypeParameter parameter)
        {
            return ((TypeParameter)parameter).IsDependent;
        }

        public string? Contents(SyntaxNode node)
        {
            return (node.Origin as ParsedOrigin)?.Source.Contents;
        }
    }
}