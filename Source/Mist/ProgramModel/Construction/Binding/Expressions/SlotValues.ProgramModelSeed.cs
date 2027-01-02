using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface ISlotSteps
{
    IFailureValue Identifier(QualifiedIdentifierNode name, string head);
    IFailureValue Member(QualifiedIdentifierNode name, IFailureValue receiver, string segment);
    IMistType Publish(IAliasName capture);
    IMistType ErrorType();
}

internal interface ISlotCaptureFacts
{
    bool IsError(IMistType entity);
    bool Failed(IFailureValue value);
    IMistType? Contract(ITypeParameter slot);
    IMistType Unrefined(IMistType domain);
    IFailureValue Convert(IFailureValue value, IMistType contract, object interner);
    int Position(IFailureValue value);
    IAliasName Create(string spelling, IMistType contract, IMistType domain, IFailureValue initializer, int position);
    void Register(object interner, IAliasName capture);
    bool Dependent(ITypeParameter parameter);
    string? Contents(SyntaxNode node);
}

internal static class SlotValues
{
    public static IMistType Bind(QualifiedIdentifierNode name, ITypeParameter slot, ISlotSteps steps, ISlotCaptureFacts facts, object interner)
    {
        var value = steps.Identifier(name, name.IDENTIFIER.Lexeme);
        foreach(var segment in name.IDENTIFIERs)
        {
            value = steps.Member(name, value, segment.Lexeme);
        }

        if(Capture(value, slot, QualifiedNameHelper.Build(name), false, facts, interner) is IAliasName capture)
        {
            return steps.Publish(capture);
        }

        return steps.ErrorType();
    }

    public static IAliasName? Length(IGenericDeclaration? declaration, IFailureValue size, SyntaxNode written, ISlotCaptureFacts facts, object interner)
    {
        if(declaration is IGenericDeclaration generic && generic.TypeParameters.Count == 2)
        {
            var length = generic.TypeParameters[1];
            if(facts.Dependent(length))
            {
                var spelling = Written(facts.Contents(written), written.Span.Start, written.Span.End, "length");
                return Capture(size, length, spelling, true, facts, interner);
            }
        }

        return null;
    }

    public static IAliasName? Capture(IFailureValue value, ITypeParameter slot, string spelling, bool converted, ISlotCaptureFacts facts, object interner)
    {
        if(facts.IsError(value.Type) || facts.Failed(value))
        {
            return null;
        }

        if(slot.Domain is IMistType domain && facts.Contract(slot) is IMistType contract)
        {
            var plain = facts.Unrefined(domain);
            var initializer = value;
            if(!converted)
            {
                initializer = facts.Convert(value, contract, interner);
            }

            var capture = facts.Create(spelling, contract, plain, initializer, facts.Position(value));
            facts.Register(interner, capture);
            return capture;
        }

        return null;
    }

    public static string Written(string? contents, int start, int end, string fallback)
    {
        if(contents is string text && 0 <= start && start <= end && end <= text.Length)
        {
            return text[start..end].Trim();
        }

        return fallback;
    }
}