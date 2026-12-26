using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.LoweredBodies;

/// <summary>
/// Writes a lowered body as C#. Every statement of the lowered form becomes one C# statement and every operation one
/// expression, so nothing here plans, hoists or reorders. The few places where C# forces a different shape are marked
/// "C# forces" and listed in <c>spikes/backend/lowered-bodies/NOTES.md</c>. Spike (MIST-4560).
/// </summary>
internal sealed partial class LoweredBodyPrinter(CSharpWriter writer, Method method)
{
    private readonly Dictionary<LoweredLocal, string> names = [];

    private readonly HashSet<string> taken = new(StringComparer.Ordinal);

    /// <summary>
    /// What the printer could not spell. Any entry sends the whole body back to the existing emitter.
    /// </summary>
    public List<string> Refusals { get; } = [];

    public void Print(LoweredBody body)
    {
        foreach(var parameter in body.Parameters)
        {
            var spelled = IdentifierSpelling.Of(parameter.Name);
            names[parameter] = spelled;
            _ = taken.Add(spelled);
        }

        if(body.Self is not null)
        {
            names[body.Self] = "this";
        }

        PrintStatements(body.Block.Statements);

        // C# forces: its own reachability rules decide whether a value-returning member may end, and they do not see what
        // the analysis proved. Where C# would think the end can be reached, say that it cannot.
        if(method is not Constructor && !OptionalUnion.IsVoid(method.ReturnType) && Completes(body.Block))
        {
            writer.WriteLine($"throw new {TypeNames.Of("System.Diagnostics.UnreachableException")}();");
        }
    }

    private void Refuse(string reason)
    {
        Refusals.Add(reason);
    }

    private string NameOf(LoweredLocal local)
    {
        if(names.TryGetValue(local, out var name))
        {
            return name;
        }

        // C# forces: a name may be declared once in a member, whatever blocks separate two uses of it.
        var wanted = local.IsTemporary ? $"__{local.Name}" : IdentifierSpelling.Of(local.Name);
        name = wanted;
        for(var suffix = 1; !taken.Add(name); suffix++)
        {
            name = $"{wanted}_{suffix}";
        }

        names[local] = name;
        return name;
    }

    private void PrintStatements(IReadOnlyList<LoweredStatement> statements)
    {
        foreach(var statement in statements)
        {
            PrintStatement(statement);
        }
    }

    private void PrintBlock(LoweredBlock block)
    {
        using(writer.Block())
        {
            PrintStatements(block.Statements);
        }
    }

    private void PrintStatement(LoweredStatement statement)
    {
        switch(statement)
        {
            case LoweredBlock block:
                PrintBlock(block);
                break;

            case Declare { Initial: null } declared:
                // C# forces: it must prove a local assigned before a read by its own rules. The lowering assigns a
                // temporary once on every path, in arms C# does not connect, so each starts from the zero value.
                writer.WriteLine($"{TypeNameEmitter.Emit(declared.Local.Type)} {NameOf(declared.Local)} = default!;");
                break;

            case Declare declared:
                var initial = Operation(declared.Initial!);
                writer.WriteLine($"{TypeNameEmitter.Emit(declared.Local.Type)} {NameOf(declared.Local)} = {initial};");
                break;

            case Store store:
                writer.WriteLine($"{Place(store.Target, writes: true)} = {Operand(store.Value)};");
                break;

            case Evaluate evaluate:
                writer.WriteLine($"{Operation(evaluate.Operation)};");
                break;

            case Branch { Then.Statements.Count: 0, Otherwise: { } otherwise } branch:
                writer.WriteLine($"if (!{Atom(branch.Condition)})");
                PrintBlock(otherwise);
                break;

            case Branch branch:
                writer.WriteLine($"if ({Operand(branch.Condition)})");
                PrintBlock(branch.Then);
                if(branch.Otherwise is not null)
                {
                    writer.WriteLine("else");
                    PrintBlock(branch.Otherwise);
                }

                break;

            case Loop loop:
                writer.WriteLine("while (true)");
                PrintBlock(loop.Body);
                break;

            case Break:
                writer.WriteLine("break;");
                break;

            case Continue:
                writer.WriteLine("continue;");
                break;

            case Return { Value: null }:
                writer.WriteLine("return;");
                break;

            case Return returned:
                writer.WriteLine($"return {Operand(returned.Value!)};");
                break;

            case Release released:
                PrintRelease(released.Local);
                break;

            case Held held:
                writer.WriteLine("try");
                PrintBlock(held.During);
                writer.WriteLine("finally");
                using(writer.Block())
                {
                    PrintRelease(held.Local);
                }

                break;

            case Unreachable:
                writer.WriteLine($"throw new {TypeNames.Of("System.Runtime.CompilerServices.SwitchExpressionException")}();");
                break;

            default:
                Refuse($"printer: statement {statement.GetType().Name}");
                break;
        }
    }

    /// <summary>
    /// Whether C# considers the end of this statement reachable, by the rules it applies to these shapes.
    /// </summary>
    private static bool Completes(LoweredStatement statement)
    {
        return statement switch
        {
            Return or Unreachable => false,
            Break or Continue => false,
            LoweredBlock block => block.Statements.TrueForAll(Completes),
            Branch branch => Completes(branch.Then) || branch.Otherwise is null || Completes(branch.Otherwise),
            Loop loop => Leaves(loop.Body),
            Held held => Completes(held.During),
            _ => true,
        };
    }

    private static bool Leaves(LoweredStatement statement)
    {
        return statement switch
        {
            Break => true,
            LoweredBlock block => block.Statements.Exists(Leaves),
            Branch branch => Leaves(branch.Then) || (branch.Otherwise is not null && Leaves(branch.Otherwise)),
            Held held => Leaves(held.During),
            _ => false,
        };
    }
}