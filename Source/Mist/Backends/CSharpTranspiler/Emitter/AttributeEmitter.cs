using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A parameter takes its attributes inline, and <see cref="ParameterEmitter"/> builds its text as a string rather than
/// into the writer, so <see cref="Inline"/> renders through a writer of its own instead of sharing the caller's.
/// </summary>
internal static class AttributeEmitter
{
    public static void EmitLines(
        IReadOnlyList<DeclaredAttribute> attributes, CSharpWriter writer, DiagnosticBag diagnostics, bool onEnum = false,
        AttributeTargets targets = default)
    {
        foreach(var attribute in attributes)
        {
            RefuseFlags(attribute, onEnum, diagnostics);
            writer.Write("[");
            Render(attribute, writer, diagnostics, targets);
            writer.Append("]");
            writer.AppendLine();
        }
    }

    public static void RefuseFlags(IReadOnlyList<DeclaredAttribute> attributes, DiagnosticBag diagnostics)
    {
        foreach(var attribute in attributes)
        {
            RefuseFlags(attribute, onEnum: false, diagnostics);
        }
    }

    public static string Inline(IReadOnlyList<DeclaredAttribute> attributes, DiagnosticBag diagnostics)
    {
        if(attributes.Count == 0)
        {
            return "";
        }

        var scratch = new CSharpWriter();

        foreach(var attribute in attributes)
        {
            RefuseFlags(attribute, onEnum: false, diagnostics);
            scratch.Append("[");
            Render(attribute, scratch, diagnostics);
            scratch.Append("] ");
        }

        return scratch.ToString();
    }

    private static void RefuseFlags(DeclaredAttribute attribute, bool onEnum, DiagnosticBag diagnostics)
    {
        if(attribute.AttributeType is not ClassType { FullyQualifiedName: "System.FlagsAttribute", Assembly.Kind: MistAssemblyKind.Ambient })
        {
            return;
        }

        // One written attribute is rendered once per C# copy of its declaration.
        var refusal = DiagnosticFactory.Create(
            BackendDiagnostics.FlagsOnMistDeclaration, DiagnosticHelper.ResolveLocation(attribute.Node, attribute.Node.Span),
            diagnostics.Stage, [new EnumValue(onEnum ? "A Mist enum" : "This declaration")]);
        if(!diagnostics.Admitted.Any(reported => reported.Number == refusal.Occurrence.Number && reported.Location == refusal.Occurrence.Location))
        {
            diagnostics.Admit(refusal);
        }
    }

    private static void Render(DeclaredAttribute attribute, CSharpWriter writer, DiagnosticBag diagnostics, AttributeTargets targets = default)
    {
        using var reach = SlotReach.OfAttributeArgument();
        writer.Append(TypeNameEmitter.Emit(attribute.AttributeType));

        if(attribute.PositionalArguments.Count == 0 && attribute.NamedArguments.Count == 0)
        {
            return;
        }

        writer.Append("(");
        var lead = "";

        if(targets != default && attribute.AttributeType is ClassType { FullyQualifiedName: "System.AttributeUsageAttribute", Assembly.Kind: MistAssemblyKind.Ambient })
        {
            foreach(var target in new[] { AttributeTargets.Struct, AttributeTargets.Enum }.Where(target => targets.HasFlag(target)))
            {
                writer.Append($"{TypeNames.Of("System.AttributeTargets")}.{target} | ");
            }
        }

        foreach(var argument in attribute.PositionalArguments)
        {
            writer.Append(lead);
            BodyEmitter.EmitExpression(argument, writer, diagnostics);
            lead = ", ";
        }

        foreach(var (name, value) in attribute.NamedArguments)
        {
            writer.Append($"{lead}{IdentifierSpelling.Of(name)} = ");
            BodyEmitter.EmitExpression(value, writer, diagnostics);
            lead = ", ";
        }

        writer.Append(")");
    }
}