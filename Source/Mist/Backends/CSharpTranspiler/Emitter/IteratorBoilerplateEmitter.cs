using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The members a conformer owes the CLR enumerable interfaces but never wrote. Mist's
/// <c>IEnumerable</c> and <c>IEnumerator</c> declare only what iteration needs -- an enumerator, a
/// move and a current -- while the CLR pair they project onto inherit from the non-generic
/// interfaces and <c>IDisposable</c>, so conforming to one obliges four more members.
/// <para>
/// Synthesized rather than declared in <c>Source/Standard</c>, because each one's body is a
/// forward to a member the CONFORMER declares, which the abstract cannot name. <c>Reset</c> is the
/// exception and throws: Mist models no restart, and the CLR documents refusing it as the allowed
/// answer for an enumerator that cannot.
/// </para>
/// </summary>
internal static class IteratorBoilerplateEmitter
{
    public static void Emit(ConcreteType type, IReadOnlyList<Method> declared, CSharpWriter writer, ref bool anyEmitted)
    {
        var emitted = new HashSet<string>(StringComparer.Ordinal);

        foreach(var (reached, definition, _) in AbstractInheritance.Reached(SlotLift.Reached(type), interner: null))
        {
            if(Is(definition, WellKnownTypes.IEnumerator) && emitted.Add("enumerator"))
            {
                EmitEnumerator(type, declared, writer, ref anyEmitted);
            }
            else if(Is(definition, WellKnownTypes.IEnumerable) && emitted.Add("enumerable"))
            {
                var element = reached is ConstructedType { TypeArguments.Count: > 0 } constructed
                    ? TypeNameEmitter.Emit(constructed.TypeArguments[0])
                    : "object";

                EmitEnumerable(element, writer, ref anyEmitted);
            }
        }
    }

    private static void EmitEnumerator(
        ConcreteType type, IReadOnlyList<Method> declared, CSharpWriter writer, ref bool anyEmitted)
    {
        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"object {TypeNames.Of("System.Collections.IEnumerator")}.Current => Current;");

        EmitVoid(type, declared, "Reset", "System.Collections.IEnumerator", $"{{ throw new {TypeNames.Of("System.NotSupportedException")}(); }}", writer, ref anyEmitted);
        EmitVoid(type, declared, "Dispose", "System.IDisposable", "{ }", writer, ref anyEmitted);
    }

    private static void EmitVoid(
        ConcreteType type, IReadOnlyList<Method> declared, string name, string owner, string body, CSharpWriter writer, ref bool anyEmitted)
    {
        if(Answered(type, declared, name))
        {
            return;
        }

        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        writer.WriteLine(Taken(type, declared, name) ? $"void {TypeNames.Of(owner)}.{name}() {body}" : $"public void {name}() {body}");
    }

    /// <summary>
    /// <paramref name="declared"/> is every method the conformer emits, its restated defaults and a struct's
    /// flattened set included. Only a public member returning <c>void</c> implements the CLR's; any other
    /// that a call of the name with no arguments could mean is the program's own, so the adapter beside it is
    /// explicit, where neither the declaration nor a call meets it (<see cref="Taken"/>).
    /// </summary>
    private static bool Answered(ConcreteType type, IReadOnlyList<Method> declared, string name)
    {
        return declared.Concat(Ancestors(type).SelectMany(ancestor => ancestor.MethodsList)).Any(method =>
            Parameterless(method, name)
            && method.Modifiers.Accessibility == Accessibility.Public
            && MethodEmitter.EmitReturnType(method) == "void");
    }

    private static bool Taken(ConcreteType type, IReadOnlyList<Method> declared, string name)
    {
        return declared.Any(method => Collides(method, name))
            || Holds(type, name, inherited: false)
            || Ancestors(type).Any(ancestor => Holds(ancestor, name, inherited: true));
    }

    private static bool Holds(ConcreteType type, string name, bool inherited)
    {
        bool reached(MemberModifiers modifiers)
        {
            return !inherited || modifiers.Accessibility != Accessibility.Private;
        }

        return type.MethodsList.Exists(method => Collides(method, name) && reached(method.Modifiers))
            || type.PropertiesList.Exists(property => property.Name == name && reached(property.Modifiers))
            || type.FieldsList.Exists(field => field.Name == name && reached(field.Modifiers))
            || type.NestedTypes.Any(nested => nested.Name == name);
    }

    private static bool Collides(Method method, string name)
    {
        return method.Name == name && method.TypeParametersList.Count == 0 && ValuePack.AcceptsCount(method.ParametersList, 0);
    }

    public static bool InheritsUndeclared(AbstractType definition, Method method)
    {
        return Is(definition, WellKnownTypes.IEnumerator) && (Parameterless(method, "Reset") || Parameterless(method, "Dispose"));
    }

    private static bool Parameterless(Method method, string name)
    {
        return method.Name == name
            && !method.Modifiers.IsStatic
            && method.ParametersList.Count == 0
            && method.TypeParametersList.Count == 0;
    }

    private static IEnumerable<ConcreteType> Ancestors(ConcreteType type)
    {
        for(var ancestor = Base(type); ancestor is not null; ancestor = Base(ancestor))
        {
            yield return ancestor;
        }
    }

    private static ConcreteType? Base(ConcreteType type)
    {
        return type.BaseType is { } baseType ? SlotLift.Definition(baseType) as ConcreteType : null;
    }

    private static void EmitEnumerable(string element, CSharpWriter writer, ref bool anyEmitted)
    {
        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        writer.WriteLine(
            $"{TypeNames.Of("System.Collections.Generic.IEnumerator")}<{element}>"
            + $" {TypeNames.Of("System.Collections.Generic.IEnumerable")}<{element}>.GetEnumerator() => GetEnumerator();");

        TypeEmitter.SeparateMember(writer, ref anyEmitted);
        writer.WriteLine(
            $"{TypeNames.Of("System.Collections.IEnumerator")} {TypeNames.Of("System.Collections.IEnumerable")}.GetEnumerator()"
            + " => GetEnumerator();");
    }

    private static bool Is(IMistType definition, WellKnownType wellKnown)
    {
        return definition.FullyQualifiedName == wellKnown.FullyQualifiedName;
    }
}