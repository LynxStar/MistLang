using System.Globalization;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class FlagsLoopEmissionTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void TheSourceIsTheFlagMembersOfOneCopy_LowestFirstWithoutAliasesOrMasks()
    {
        var access = Access(("Write", 2), ("None", 0), ("Read", 1), ("View", 1), ("Mask", 13), ("All", -1));

        Assert.Equal(
            """
            foreach (Probe.Access one in ((held) switch { var __e1 => System.Array.FindAll(new Probe.Access[] { (Probe.Access)(1), (Probe.Access)(2) }, __e2 => (__e1 & __e2) != 0) }))
            {
                break;
            }
            """.ReplaceLineEndings("\n"),
            Emit(access, access));
    }

    [Fact]
    public void AnEnumWithoutAFlagMember_HasAnEmptySource()
    {
        var access = Access(("None", 0), ("Mask", 12));

        Assert.Contains("FindAll(new Probe.Access[] {  }, ", Emit(access, access), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SByte", sbyte.MinValue, "(Probe.Access)(1), (Probe.Access)(-128)")]
    [InlineData("Int32", int.MinValue, "(Probe.Access)(1), (Probe.Access)(-2147483648)")]
    [InlineData("Int64", long.MinValue, "(Probe.Access)(1L), (Probe.Access)(-9223372036854775808L)")]
    [InlineData("UInt64", 1UL << 63, "(Probe.Access)(1UL), (Probe.Access)(9223372036854775808UL)")]
    public void TheTopFlagOfABase_IsAConstantOfThatBase(string underlying, object top, string members)
    {
        var one = Convert.ChangeType(1, top.GetType(), CultureInfo.InvariantCulture);
        var access = Access(underlying, ("Top", top), ("One", one));

        Assert.Contains($"FindAll(new Probe.Access[] {{ {members} }}, ", Emit(access, access), StringComparison.Ordinal);
    }

    [Fact]
    public void ARefinementOfAFlagsEnum_IsLoopedOverAsTheEnum()
    {
        var access = Access(("Read", 1));

        Assert.Contains("new Probe.Access[] { (Probe.Access)(1) }", Emit(HandBuiltModel.Refined(access, "Chosen"), access), StringComparison.Ordinal);
    }

    [Fact]
    public void AnArrayOfAFlagsEnum_IsStillLoopedOverAsAnArray()
    {
        var access = Access(("Read", 1));
        var array = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [access, model.Interner.GetOrCreateUnknownValue(model.Type("Int32"))]);

        Assert.StartsWith("foreach (Probe.Access one in held)", Emit(array, access), StringComparison.Ordinal);
    }

    private EnumType Access(params (string Name, int Value)[] members)
    {
        return Access("Int32", [.. members.Select(member => (member.Name, (object)member.Value))]);
    }

    private EnumType Access(string underlying, params (string Name, object Value)[] members)
    {
        var integer = model.Type(underlying);
        var access = HandBuiltModel.Enum("Access", integer);
        access.Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient);
        access.IsFlags = true;
        access.MembersList.AddRange(members.Select(member => new EnumMember(member.Name, isDefault: false, HandBuiltModel.Literal(integer, member.Value))));
        return access;
    }

    private static string Emit(IMistType collection, IMistType element)
    {
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", collection));
        var loop = new ForEachStatement(new LocalVariable("one", element) { IsReadonly = true }, held, HandBuiltModel.Block(new BreakStatement()));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(loop, writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString().Trim().ReplaceLineEndings("\n");
    }
}