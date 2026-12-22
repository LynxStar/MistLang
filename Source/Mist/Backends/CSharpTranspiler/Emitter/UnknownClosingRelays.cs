using System.Text;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed record UnknownClosingRelay(Method Method, IMistType Closing, string Name);

internal sealed record SignatureErasure(IReadOnlyCollection<Parameter> Parameters, bool Returned);

/// <summary>
/// A call that selects one of several closings of a default casts the receiver to that closing. A closing that
/// holds <c>unknown</c> has no C# type the object converts to, so on a receiver spelled <c>dynamic</c> the call
/// names a relay instead, and the cast is made inside the class, where the closing is spelled in the
/// class's own parameters. The relay implements no slot, so it cannot dispatch back into itself. Only a relay the
/// program calls is written. The runtime binder applies C#'s accessibility at the call, so a relay is never narrower
/// than <c>internal</c>, and <c>object</c> stands in its signature for a private or protected type.
/// </summary>
internal static class UnknownClosingRelays
{
    [ThreadStatic]
    private static HashSet<string>? called;

    public static IDisposable Enter(ProgramModelClass model)
    {
        var enclosing = called;
        called = SourceBodies.Of(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root))
            .Select(Called).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return new CalledScope(enclosing);
    }

    private static string? Called(object node)
    {
        return node switch
        {
            InvocationExpression { Receiver: MemberAccessExpression access, DefaultClosing: { } closing } call => Name(access.Receiver.Type, call.Method, closing),
            FunctionReferenceExpression { Receiver: { } receiver, DefaultClosing: { } closing } group => Name(receiver.Type, group.Method, closing),
            _ => null,
        };
    }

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
                    relays.Add(new UnknownClosingRelay(declaration, closing, IdentifierSpelling.Generated($"__{name}_closing", $"{identity}_{relays.Count}")));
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
        if(called is not { Count: > 0 } names)
        {
            return;
        }

        foreach(var (method, closing, name) in Of(type).Where(relay => names.Contains(relay.Name)))
        {
            var target = TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing);
            using var closed = closing is ConstructedType constructed ? TypeNameEmitter.Substituting(TypeSubstitution.ForReceiver(constructed)) : null;

            foreach(var arguments in UnionSpecialization.RestatedCopies(method, type))
            {
                using var copy = TypeEmitter.Copying(method, answer: null, arguments);
                var member = arguments is null ? OverloadNames.Spelled(method) : UnionSpecialization.Name(method, arguments);
                TypeEmitter.SeparateMember(writer, ref anyEmitted);
                EmitRelay(method, UnionSpecialization.Copied(name, arguments), $"(({target})this).{member}", writer, diagnostics);
            }
        }
    }

    private static void EmitRelay(Method method, string name, string target, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var access = MethodEmitter.ClosedSignatureAccessibility(method) == Accessibility.Public ? Accessibility.Public : Accessibility.Internal;
        var erased = method.ParametersList.FindAll(parameter =>
            !parameter.IsFlattened && !LendingConvention.PassesLocation(parameter) && Restricted(parameter.Type));
        var reference = GenericReadonlyLoan.RefPrefix(method);
        var erasure = new SignatureErasure(erased, Returned: reference.Length == 0 && !method.Modifiers.IsRef && Restricted(method.ReturnType));
        var signature = MethodEmitter.EmitSignature(method, diagnostics, name, erasure: erasure);
        var constraints = string.Concat(MethodEmitter.ConstraintLines(method).Select(line => $" {line}"));
        var forwarded = MethodEmitter.ForwardingArguments(method, spell: parameter =>
            erased.Contains(parameter) ? $"({TypeNameEmitter.Emit(parameter.Type)}){IdentifierSpelling.Of(parameter.Name)}" : null);
        writer.WriteLine($"{MemberModifierEmitter.Spell(access)}{signature}{constraints} => {reference}{target}{MethodEmitter.ForwardingTypeArguments(method)}({forwarded});");
    }

    private static bool Restricted(IMistType exposed)
    {
        return Declarations.Effective(TypeNameEmitter.Closed(exposed)) is not (Accessibility.Public or Accessibility.Internal);
    }

    private sealed class CalledScope(HashSet<string>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            called = enclosing;
        }
    }
}