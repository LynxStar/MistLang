using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private sealed record Observation(object Declaration, LoweredLocal Value, LoweredLocal Ready, Observations Children);

    private sealed record Observations(List<Observation> Members, List<Observations> Parts)
    {
        public Observation? Member(PropertySubpattern sub)
        {
            return Members.Find(path => path.Declaration == ProgramFacts.DeclarationOf(sub));
        }

        public Observations? Part(int index)
        {
            return Parts.ElementAtOrDefault(index);
        }
    }

    private Observations Observe(IEnumerable<Pattern> patterns)
    {
        var paths = facts.Content.SharedPaths(patterns);
        var members = new List<Observation>();
        foreach(var path in paths.Members)
        {
            var first = path.First();
            var type = Close(first.MemberType);
            var value = Temporary(type, first);
            var ready = Temporary(Truth, first);
            Emit(new Declare(first, value, new StorageDefault(first, type)));
            Emit(new Declare(first, ready, new Copy(first, Answer(first, false))));
            members.Add(new Observation(path.Key, value, ready, Observe(path.Select(sub => sub.Pattern))));
        }

        return new Observations(members, [.. paths.Parts.Select(Observe)]);
    }

    private Operand Observed(PropertySubpattern sub, Operand held, Observation? path)
    {
        Operand read()
        {
            return MemberOf(sub, held) ?? throw new UnsupportedConstructException("pattern: member outside the supported places");
        }

        if(path is null)
        {
            return read();
        }

        var ready = new LocalValue(sub, path.Ready);
        var needed = Hold(new UnaryOperation(sub, UnaryOperatorKind.LogicalNot, ready, Truth));
        Emit(new Branch(sub, needed, Scope(sub, () =>
        {
            Emit(new Store(sub, new LocalPlace(sub, path.Value), read()));
            Emit(new Store(sub, new LocalPlace(sub, path.Ready), Answer(sub, true)));
        }), null));
        return new LocalValue(sub, path.Value);
    }
}