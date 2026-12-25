using System.Text.RegularExpressions;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class AwaitedCoalescingStoreEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void TheTestAndTheStoreReachTheFieldThroughOneSavedReceiver()
    {
        var packed = f.RelevantStruct("Packed");
        var type = f.Optional(packed);
        var field = new Field("Kept", type, OwnershipKind.Owned, default) { DeclaringType = f.Box };
        f.Box.FieldsList.Add(field);
        f.AddSourceTypes(f.Box, packed);
        var target = new MemberAccessExpression(HandBuiltModel.Node(), Ref(f.Local("box", f.Box)), field.Name, type, member: new FieldResult(field, f.Box, []));
        var store = new AssignmentExpression(HandBuiltModel.Node(), target, Awaited(packed), type, isCoalescing: true);

        var emitted = Emitted(HandBuiltModel.Block(Run(store)));

        var receiver = Regex.Match(emitted, @"\(box \?\? throw [^\n]+ is var (?<saved>__e\d+);").Groups["saved"].Value;
        Assert.NotEmpty(receiver);
        Assert.Contains($"if (MistConstruction.Locate(ref {receiver}.Kept, ", emitted, StringComparison.Ordinal);
        Assert.Matches(@"= [^\n]*await [^\n]+\n\s*_ = MistConstruction\.TakeInto\(__e\d+, MistConstruction\.Locate\(ref " + receiver + @"\.Kept, ", emitted);
        var declared = Regex.Matches(emitted, @"\bvar (?<name>__e\d+)").Select(match => match.Groups["name"].Value).ToArray();
        Assert.Equal(declared.Distinct(), declared);
    }

    private InvocationExpression Awaited(StructType result)
    {
        var task = f.Model.Type("Task<>");
        var pending = f.Local("pending", f.Model.Interner.GetOrCreateConstructedType(task, [result]));
        var drop = new Method("Drop", result, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task };
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), Ref(pending), drop.Name, result);
        return new InvocationExpression(HandBuiltModel.Node(), receiver, [], result, drop, []);
    }
}