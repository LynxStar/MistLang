using Paths;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Mono.Cecil.Rocks;

static class Blocks
{
    public static int Rewrite(string input, string output, string map)
    {
        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(input));
        resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location));
        using var module = ModuleDefinition.ReadModule(input, new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadSymbols = true
        });
        var hit = module.ImportReference(typeof(Probe).GetMethod(nameof(Probe.Hit))!);
        using var writer = File.CreateText(map);
        var count = 0;
        foreach (var type in module.GetTypes().Where(t => !t.FullName.StartsWith("Storm.Runtime.")))
        {
            foreach (var method in type.Methods.Where(m => m.HasBody))
            {
                var body = method.Body;
                body.SimplifyMacros();
                var il = body.GetILProcessor();
                var starts = Leaders(body);
                var probes = new Dictionary<Instruction, Instruction>();
                foreach (var op in body.Instructions.Where(starts.Contains).ToArray())
                {
                    var point = method.DebugInformation.GetSequencePoint(op);
                    writer.WriteLine($"{count}\t{method.FullName}\t{op.Offset:x}\t{point?.StartLine}");
                    var probe = il.Create(OpCodes.Ldc_I4, count++);
                    il.InsertBefore(op, probe);
                    il.InsertBefore(op, il.Create(OpCodes.Call, hit));
                    probes.Add(op, probe);
                }

                foreach (var op in body.Instructions)
                {
                    if (op.Operand is Instruction target)
                        op.Operand = probes[target];
                    if (op.Operand is Instruction[] targets)
                        op.Operand = targets.Select(t => probes[t]).ToArray();
                }

                Instruction? Redirect(Instruction? target) => target == null ? null : probes[target];
                foreach (var handler in body.ExceptionHandlers)
                {
                    handler.TryStart = Redirect(handler.TryStart);
                    handler.TryEnd = Redirect(handler.TryEnd);
                    handler.FilterStart = Redirect(handler.FilterStart);
                    handler.HandlerStart = Redirect(handler.HandlerStart);
                    handler.HandlerEnd = Redirect(handler.HandlerEnd);
                }
            }
        }

        module.Write(output);
        return count;
    }

    static HashSet<Instruction> Leaders(MethodBody body)
    {
        var starts = new HashSet<Instruction> { body.Instructions[0] };
        foreach (var op in body.Instructions)
        {
            if (op.Operand is Instruction target)
                starts.Add(target);
            if (op.Operand is Instruction[] targets)
                starts.UnionWith(targets);
            if (op.Next != null && op.OpCode.FlowControl is FlowControl.Branch
                or FlowControl.Cond_Branch or FlowControl.Return or FlowControl.Throw)
                starts.Add(op.Next);
        }

        foreach (var h in body.ExceptionHandlers)
        {
            foreach (var bound in new[] { h.TryStart, h.TryEnd, h.FilterStart, h.HandlerStart, h.HandlerEnd })
                if (bound != null)
                    starts.Add(bound);
        }

        return starts;
    }

    public static Dictionary<int, string> Sources(string tests)
    {
        using var module = ModuleDefinition.ReadModule(tests, new ReaderParameters { ReadSymbols = true });
        var files = new Dictionary<int, string>();
        foreach (var method in module.GetTypes().SelectMany(t => t.Methods))
        {
            var info = method.DebugInformation;
            var point = info.SequencePoints.FirstOrDefault(p => !p.IsHidden);
            if (point != null)
            {
                var path = point.Document.Url.Replace('\\', '/');
                var start = path.LastIndexOf("/Test/Mist.Tests/", StringComparison.Ordinal);
                if (start >= 0)
                    files[(info.StateMachineKickOffMethod ?? method).MetadataToken.ToInt32()] = path[(start + 1)..];
            }
        }

        return files;
    }
}
