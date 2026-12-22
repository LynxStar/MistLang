using System.Text;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownClosingRelay(Method Method, IMistType Closing, string Name);

/// <summary>
/// A call that selects one of several closings of a default casts the receiver to that closing. A closing that
/// holds <c>unknown</c> has no C# type the object converts to, so on a receiver spelled <c>dynamic</c> the call
/// names a public relay instead, and the cast is made inside the class, where the closing is spelled in the
/// class's own parameters. The relay implements no slot, so it cannot dispatch back into itself.
/// </summary>
internal static class UnknownClosingRelays
{
    public static List<UnknownClosingRelay> Of(ClassType type)
    {
        var relays = new List<UnknownClosingRelay>();
        var reached = QualifiedAnswers.Reached(type).ToList();

        if(!reached.Exists(each => TypeParameterOccurrences.In(each.Closing).Any()))
        {
            return relays;
        }

        var names = reached.SelectMany(each => each.Abstract.MethodsList)
            .Where(method => method is { Body: not null, Modifiers.IsStatic: false } && !AbstractDispatch.Dispatched(method))
            .Select(method => method.Name).Distinct(StringComparer.Ordinal);
        var identity = Convert.ToHexStringLower(Encoding.UTF8.GetBytes(type.FullyQualifiedName));

        foreach(var name in names)
        {
            if(TypeMemberLookup.Find(type, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null)) is not MethodGroupResult group)
            {
                continue;
            }

            foreach(var candidate in group.Methods)
            {
                if(candidate is { DefaultDeclaration: { } declaration, DefaultClosing: { } closing }
                    && !AbstractDispatch.Dispatched(declaration) && TypeParameterOccurrences.In(closing).Any())
                {
                    relays.Add(new UnknownClosingRelay(declaration, closing, IdentifierSpelling.Generated("__closing", $"{identity}_{relays.Count}")));
                }
            }
        }

        return relays;
    }

    public static string? Name(IMistType? receiver, object? selected, IMistType closing)
    {
        if(receiver is null || !TypeParameterOccurrences.BearsUnknown(closing)
            || DefaultSlots.ConcreteReceiver(receiver) is not ConstructedType { Definition: ClassType type } construction
            || !UnknownViews.IsClosedWithUnknown(construction))
        {
            return null;
        }

        var substitution = TypeSubstitution.ForReceiver(construction);
        return Of(type).Find(relay => ReferenceEquals(relay.Method, selected)
            && ContextKeys.Same(substitution.Apply(relay.Closing, interner: null), closing))?.Name;
    }

    public static void Emit(ClassType type, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        foreach(var (method, closing, name) in Of(type))
        {
            var target = TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing);
            using var closed = closing is ConstructedType constructed ? TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(constructed)) : null;
            var signature = MethodEmitter.EmitSignature(method, diagnostics, name);
            var constraints = string.Concat(MethodEmitter.ConstraintLines(method).Select(line => $" {line}"));
            TypeEmitter.SeparateMember(writer, ref anyEmitted);
            writer.WriteLine($"{MemberModifierEmitter.Spell(MethodEmitter.ClosedSignatureAccessibility(method))}{signature}{constraints} => "
                + $"{GenericReadonlyLoan.RefPrefix(method)}(({target})this).{OverloadNames.Spelled(method)}{MethodEmitter.ForwardingTypeArguments(method)}({MethodEmitter.ForwardingArguments(method)});");
        }
    }
}