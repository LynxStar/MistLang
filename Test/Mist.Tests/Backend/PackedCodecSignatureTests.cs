using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PackedCodecSignatureTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    public void AVariadicAccessorUsesTheReachedWidthsWithoutMeasuringAnOpenLayout(int width, bool inherited)
    {
        var built = new HandBuiltModel();
        var assembly = built.Model.AddSelfAssembly("Probe");
        var holder = HandBuiltModel.Struct("Holder<>");
        holder.Assembly = assembly;
        var pack = Pack(holder, "Ts");
        var field = new Field("Item", new TupleType([new SpreadType(pack)]), default, default)
        { DeclarationNode = HandBuiltModel.Node(), DeclaringType = holder };
        holder.FieldsList.Add(field);
        var number = Number("Int32");
        var arguments = built.Interner.LiftPack(built.Type("Type"), new TypePackValue(Enumerable.Repeat<IMistType>(number, width).ToArray()));
        var closing = new ConstructedType(holder, [arguments]);
        var owner = holder;
        if(inherited)
        {
            owner = HandBuiltModel.Struct("Derived<>");
            owner.Assembly = assembly;
            var derivedPack = Pack(owner, "Us");
            owner.BaseType = new ConstructedType(holder, [derivedPack]);
            closing = new ConstructedType(owner, [arguments]);
        }

        var caller = HandBuiltModel.Struct("Caller<>");
        _ = Pack(caller, "Vs");
        using var callerWidth = Monomorph.For(caller.TypeParametersList, [7])!.Enter();
        var writer = new CSharpWriter();

        _ = new PackedCodecEmitter(writer).Emit(PackedShape.Of(closing));

        var parameters = string.Join(", ", Enumerable.Range(1, width).Select(index => $"T{index}"));
        var storage = width == 1 ? "System.ValueTuple<T1>" : $"({parameters})";
        var text = writer.ToString();
        Assert.Contains($"Accessor<{parameters}>", text, StringComparison.Ordinal);
        Assert.Contains($"extern ref {storage} Get(ref Probe.{(inherited ? "Derived" : "Holder")}_{width}<{parameters}> value)", text, StringComparison.Ordinal);
        Assert.Equal([7], Monomorph.InScope()!.Widths);
    }

    [Fact]
    public void AVariadicAccessorIncludesEnclosingPacksAndLengthParametersInDeclarationOrder()
    {
        var built = new HandBuiltModel();
        var assembly = built.Model.AddSelfAssembly("Probe");
        var outer = HandBuiltModel.Class("Outer<>");
        outer.Assembly = assembly;
        var around = Pack(outer, "Us");
        var holder = new StructType("Holder<,>", "Probe", outer.Scope, outer, null) { Assembly = assembly };
        var length = DeclarationFragments.Parameter(holder, holder.Scope, "N");
        (length.IsDependent, length.Domain) = (true, built.Type("Int32"));
        var pack = Pack(holder, "Ts");
        holder.FieldsList.Add(new Field("Item", new TupleType([new SpreadType(around), new SpreadType(pack)]), default, default)
        { DeclarationNode = HandBuiltModel.Node(), DeclaringType = holder });
        var first = built.Interner.LiftPack(built.Type("Type"), new TypePackValue([Number("Byte")]));
        var second = built.Interner.LiftPack(built.Type("Type"), new TypePackValue([Number("Int32"), Number("Boolean")]));
        var closing = new ConstructedType(holder, [new LiftedType(built.Type("Int32"), 4), second], new ConstructedType(outer, [first]));
        var writer = new CSharpWriter();

        _ = new PackedCodecEmitter(writer).Emit(PackedShape.Of(closing));

        var text = writer.ToString();
        Assert.Contains("Accessor<T1, TN, T2, T3>", text, StringComparison.Ordinal);
        Assert.Contains("extern ref (T1, T2, T3) Get(ref Probe.Outer_1<T1>.Holder_2<TN, T2, T3> value)", text, StringComparison.Ordinal);
    }

    private static TypeParameter Pack(MemberType owner, string name)
    {
        var pack = DeclarationFragments.Parameter(owner, owner.Scope, name);
        pack.PackKind = TypePackKind.Unbracketed;
        pack.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        return pack;
    }

    private static StructType Number(string name)
    {
        return new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };
    }
}