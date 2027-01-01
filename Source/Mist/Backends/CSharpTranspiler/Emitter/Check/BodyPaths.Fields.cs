using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis.Content;

namespace Mist.Backends.CSharpTranspiler.Emitter.Check;

internal sealed partial class BodyPaths
{
    private readonly Dictionary<LoweredLocal, Dictionary<object, int>> fields = [];

    private int IndexFields(int next)
    {
        foreach(var declaration in declarations)
        {
            if(declaration is { Initial: null, Local: { Assignment: { } storage } local })
            {
                var parts = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
                foreach(var leaf in storage.Leaves())
                {
                    parts.Add(leaf, next++);
                }

                fields.Add(local, parts);
            }
        }

        return next;
    }

    private void Destination(Place target, char[] cells, string action)
    {
        if(target is not LocalPlace && target.Assignment is null)
        {
            Read(target, cells);
        }
        else if(target.Root is { } root && cells[slots[root]] == Undeclared)
        {
            report(BodyRule.DefinedBeforeUse, $"{root.Name} is {action} before it is declared");
        }
    }

    private bool Assigned(LoweredLocal local, IAssignmentStorage selected, char[] cells)
    {
        return fields.TryGetValue(local, out var parts) && selected.Leaves().All(leaf => cells[parts[leaf]] == Set);
    }

    private void Fill(Place target, char[] cells, char value)
    {
        if(target.Root is not { } local)
        {
            return;
        }

        if(target is not LocalPlace)
        {
            if(target.Assignment is not { } field || cells[slots[local]] != Unset)
            {
                return;
            }

            var parts = fields[local];
            foreach(var leaf in field.Leaves())
            {
                cells[parts[leaf]] = Set;
            }

            if(parts.Values.Any(index => cells[index] != Set))
            {
                return;
            }
        }

        ClearFields(local, cells);
        cells[slots[local]] = value;
        Acquired(local, cells);
    }

    private void ClearFields(LoweredLocal local, char[] cells)
    {
        if(fields.TryGetValue(local, out var parts))
        {
            foreach(var index in parts.Values)
            {
                cells[index] = Undeclared;
            }
        }
    }
}