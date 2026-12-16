using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// A value with no statement of its own -- a field or property initializer, an argument chained to a base or
/// sibling constructor -- that needs statements run ahead of it. They run in a private static method called
/// where the value stood, taking the constructor parameters the value reads. Static because C# lets none of
/// these positions read the instance; a method rather than a lambda because a lambda captures, and a
/// by-reference parameter cannot be captured.
/// </summary>
internal static class StatementHost
{
    public static bool NeedsStatements(Expression value, bool inlineClones = false)
    {
        return LifetimeLowering.HoldsSwitchField(value) || BodyEmitter.NeedsStatements(value, discarded: false, inlineClones: inlineClones);
    }

    public static Hosted? Emit(
        Expression value,
        string name,
        IMistType type,
        IReadOnlyList<Parameter> parameters,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        Constructor? constructor = null)
    {
        if(AsyncCallGraph.OwnNodes(value).OfType<Expression>().Any(AsyncPromotion.RequiresSpecialAwait))
        {
            AsyncMemberPosition.Refuse(value.Node, "a synchronous initializer", diagnostics);
            writer.Append("default!");
            return null;
        }

        var plan = LifetimeLowering.SwitchFieldPlan([value]);
        if(plan is null && !BodyEmitter.NeedsStatements(value, discarded: false))
        {
            BodyEmitter.EmitEntering(value, type, writer, diagnostics);
            return null;
        }

        var read = Read(value, parameters);

        writer.Append($"{name}({string.Join(", ", read.Select(parameter => ArgumentKeywords.Prefix(parameter, constructor) + IdentifierSpelling.Of(parameter.Name)))})");
        return new Hosted(name, value, type, read, constructor, plan);
    }

    public static void EmitMethods(IEnumerable<Hosted> hosted, CSharpWriter writer, DiagnosticBag diagnostics, bool instance = false)
    {
        foreach(var method in hosted)
        {
            writer.WriteBlankLine();
            writer.WriteLine(
                $"private {(instance ? "" : "static ")}{TypeNameEmitter.Emit(method.Type)} {method.Name}({ParameterEmitter.Emit(method.Parameters, diagnostics, method: method.Constructor)})");

            using(writer.Block())
            {
                using var lifetimes = method.Lifetimes is { } plan ? LifetimeLowering.Enter(plan) : null;
                BodyEmitter.EmitSequenced(method.Value, "return ", writer, diagnostics, slot: method.Type);
            }
        }
    }

    private static List<Parameter> Read(Expression value, IReadOnlyList<Parameter> parameters)
    {
        var names = BodyWalker.DescendantsAndSelf(value)
            .OfType<LocalReferenceExpression>()
            .Select(reference => reference.Local.Name)
            .ToHashSet(StringComparer.Ordinal);

        return [.. parameters.Where(parameter => names.Contains(parameter.Name))];
    }

    internal sealed record Hosted(string Name, Expression Value, IMistType Type, IReadOnlyList<Parameter> Parameters, Constructor? Constructor, LifetimePlan? Lifetimes);
}