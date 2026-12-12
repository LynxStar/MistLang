namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class SharedNullableStorage
{
    public static void Emit(CSharpWriter writer)
    {
        // The two projections must alias even while the compiler spills the payload field across an await.
        writer.Append("""
            [global::System.Runtime.CompilerServices.CompilerGenerated]
            internal sealed class MistSharedNullableStorage<T> where T : struct
            {
                [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
                public struct Layout
                {
                    public bool Present;
                    public T Item;
                }

                [global::System.Runtime.InteropServices.StructLayout(global::System.Runtime.InteropServices.LayoutKind.Sequential)]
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
                        throw new global::System.PlatformNotSupportedException("Nullable storage has an unexpected layout.");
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

                public ref T? Native => ref global::System.Runtime.CompilerServices.Unsafe.As<Layout, T?>(ref Slot);

                private static bool CheckLayout()
                {
                    T? native = default(T);
                    Layout slot = default;
                    ref var item = ref global::System.Runtime.CompilerServices.Unsafe.AsRef(
                        in global::System.Nullable.GetValueRefOrDefaultRef(in native));

                    return global::System.Runtime.CompilerServices.Unsafe.SizeOf<T?>() == global::System.Runtime.CompilerServices.Unsafe.SizeOf<Layout>()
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
                    return global::System.Runtime.CompilerServices.Unsafe.ByteOffset(
                        ref global::System.Runtime.CompilerServices.Unsafe.As<TStorage, byte>(ref storage),
                        ref global::System.Runtime.CompilerServices.Unsafe.As<TField, byte>(ref field));
                }

                [global::System.Runtime.CompilerServices.UnsafeAccessor(
                    global::System.Runtime.CompilerServices.UnsafeAccessorKind.Field, Name = "hasValue")]
                private static extern ref bool Present(ref T? value);
            }
            """);
    }
}