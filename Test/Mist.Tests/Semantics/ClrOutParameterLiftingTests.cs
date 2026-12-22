using Mist.Backends.CSharpTranspiler.AmbientProvider;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ParameterModifier = Mist.ProgramModel.Model.Enums.ParameterModifier;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ClrOutParameterLiftingTests
{
    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData("class", true, true)]
    [InlineData("function", true, true)]
    [InlineData("Mist enum", true, true)]
    [InlineData("CLR enum", true, false)]
    [InlineData("struct", true, false)]
    [InlineData("class", false, false)]
    public void AnOutParameterTheClrMayLeaveNullIsOptionalWhereItsClosingHoldsNull(string kind, bool leavesNull, bool optional)
    {
        var closed = Closed(kind);
        var parameter = new Parameter("value", closed, new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Out))
        {
            IsClrProjected = true,
            ClrLeavesNull = leavesNull,
        };

        var written = Assert.Single(ClrInboundLifting.Parameters(
            [parameter], [closed], [HandBuiltModel.Literal(closed)], built.Type("Void"), built.Interner));

        Assert.Same(optional ? Optional(closed) : closed, written);
        Assert.Same(optional ? Optional(closed) : closed, ClrInboundLifting.Parameter(parameter, closed, Optional(closed), built.Interner));
    }

    [Theory]
    [InlineData(typeof(Dictionary<,>), "TryGetValue", 1, true)]
    [InlineData(typeof(Uri), "TryCreate", 2, true)]
    [InlineData(typeof(KeyValuePair<,>), "Deconstruct", 1, false)]
    public void TheMetadataSaysWhetherAnOutParameterMayBeLeftNull(Type declaring, string method, int position, bool mayBeNull)
    {
        var parameter = declaring.GetMethods().First(each => each.Name == method && each.GetParameters() is var all
            && all.Length > position && all[position].IsOut).GetParameters()[position];

        Assert.Equal(mayBeNull, ClrNullability.OutMayBeNull(parameter));
    }

    private IMistType Closed(string kind)
    {
        return kind switch
        {
            "function" => built.Interner.GetOrCreateFunctionType([], built.Type("Int32")),
            "Mist enum" => new EnumType("Color", "Probe", null, null, null) { Assembly = new MistAssembly("Probe", MistAssemblyKind.Self) },
            "CLR enum" => new EnumType("DayOfWeek", "System", null, null, null) { Assembly = MistAssembly.Ambient },
            "struct" => HandBuiltModel.Struct("Count"),
            _ => HandBuiltModel.Class("Point"),
        };
    }

    private IMistType Optional(IMistType type)
    {
        return built.Interner.GetOrCreateUnionType([type, built.Type("Void")]);
    }
}