using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class SharedNullableStorage
{
    public static void Emit(CSharpWriter writer)
    {
        var unsafeType = TypeNames.Of("System.Runtime.CompilerServices.Unsafe");
        var layout = TypeNames.Attribute("System.Runtime.InteropServices.StructLayout");
        var layoutKind = TypeNames.Of("System.Runtime.InteropServices.LayoutKind");

        // The two projections must alias even while the compiler spills the payload field across an await.
        writer.Append($$"""
            [{{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}}]
            internal sealed class MistSharedNullableStorage<T> where T : struct
            {
                [{{layout}}({{layoutKind}}.Sequential)]
                public struct Layout
                {
                    public bool Present;
                    public T Item;
                }

                [{{layout}}({{layoutKind}}.Sequential)]
                private struct Alignment<TStorage>
                {
                    public byte Prefix;
                    public TStorage Value;
                }

                private static readonly bool LayoutMatches = CheckLayout();
                public Layout Slot;

                public MistSharedNullableStorage(T? optional)
                {
                    if (!LayoutMatches)
                    {
                        throw new {{TypeNames.Of("System.PlatformNotSupportedException")}}("Nullable storage has an unexpected layout.");
                    }

                    Optional = optional;
                }

                public T? Optional
                {
                    get => Slot.Present ? Slot.Item : null;
                    set => Slot = new Layout { Present = value.HasValue, Item = value.GetValueOrDefault() };
                }

                public T Value => Optional.Value;

                public MistSharedNullableStorage<T> Checked()
                {
                    _ = Value;
                    return this;
                }

                public ref T? Native => ref {{unsafeType}}.As<Layout, T?>(ref Slot);

                private static bool CheckLayout()
                {
                    T? native = default(T);
                    Layout slot = default;
                    ref var item = ref {{unsafeType}}.AsRef(
                        in {{TypeNames.Of("System.Nullable")}}.GetValueRefOrDefaultRef(in native));

                    return {{unsafeType}}.SizeOf<T?>() == {{unsafeType}}.SizeOf<Layout>()
                        && AlignmentOf<T?>() == AlignmentOf<Layout>()
                        && Offset(ref native, ref item) == Offset(ref slot, ref slot.Item)
                        && Offset(ref native, ref Present(ref native)) == Offset(ref slot, ref slot.Present);
                }

                private static nint AlignmentOf<TStorage>()
                {
                    var probe = new Alignment<TStorage> { Prefix = 1 };
                    return Offset(ref probe, ref probe.Value);
                }

                private static nint Offset<TStorage, TField>(ref TStorage storage, ref TField field)
                {
                    return {{unsafeType}}.ByteOffset(
                        ref {{unsafeType}}.As<TStorage, byte>(ref storage),
                        ref {{unsafeType}}.As<TField, byte>(ref field));
                }

                [{{TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor")}}(
                    {{TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind")}}.Field, Name = "hasValue")]
                private static extern ref bool Present(ref T? value);
            }
            """);
    }
}