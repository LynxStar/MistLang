using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A ref struct fits neither a tuple nor a ref field, so its construction state travels in a <c>Call</c> beside the value.
/// </summary>
internal static partial class ConstructionLowering
{
    public static bool TracksOwner(IMistType type)
    {
        return Tracks(type) || IsStackOwner(type);
    }

    public static bool IsStackOwner(IMistType type)
    {
        return ReplacementLifetimes.IsStackOwner(type);
    }

    public static bool TracksStackOwner(IMistType type)
    {
        return IsStackOwner(type) && TracksStructFields(type);
    }

    public static bool TracksOwnerArgument(Parameter parameter)
    {
        return !parameter.Modifier.IsRef && TracksStackOwner(parameter.Type);
    }

    public static void DeclareOwner(LocalVariable local, CSharpWriter writer)
    {
        if(!local.IsRef && TracksStackOwner(TypeNameEmitter.Closed(local.Type)))
        {
            writer.WriteLine($"{Runtime()}.State {BindLocalState(local)} = default;");
        }
    }

    private static bool HoldsState(Parameter parameter)
    {
        return TracksParameter(parameter) || TracksProjectedParameter(parameter) || TracksOwnerArgument(parameter);
    }

    private static void EmitStackOwners(CSharpWriter writer)
    {
        const string stackOnly = "where T : allows ref struct";
        writer.WriteLine($"public delegate void EndOwner<T>(T value, State constructed) {stackOnly};");
        writer.WriteLine($"public static T ReadOwner<T>(Call destination, T value, State constructed) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("destination.Returned(constructed.Copy());");
            writer.WriteLine("return value;");
        }

        writer.WriteLine($"public static T ReturnOwner<T>(Call source, T value, Call destination) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("destination.Returned(source.ReturnConstructed);");
            writer.WriteLine("return value;");
        }

        writer.WriteLine($"public static T ArgumentOwner<T>(Call source, T value, Call destination, int index) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("destination.Fallback(index) = source.ReturnConstructed.Copy();");
            writer.WriteLine("return value;");
        }

        writer.WriteLine($"public static T GetterOwner<T>(Call destination, ulong before, T value, string key) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("destination.Returned(TakeGetterState(before, key));");
            writer.WriteLine("return value;");
        }

        writer.WriteLine($"public static T Target<T>(Call call, T target, out T captured) where T : {TypeNames.Of("System.Delegate")} => captured = target;");
        writer.WriteLine($"public static T Dispatch<T>(Call call, {TypeNames.Of("System.Delegate")}? target, T value) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("delegateCall = DelegateCall(call, target);");
            writer.WriteLine("return value;");
        }

        writer.WriteLine($"public static T StageOwner<T>(Call source, T value, string key, State receiver) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("var call = Call.Create().WithReceiver(receiver);");
            writer.WriteLine("call.Fallback(0) = source.ReturnConstructed.Copy();");
            writer.WriteLine("stagedSetter = (key, call);");
            writer.WriteLine("return value;");
        }

        writer.WriteLine($"public static T StoreOwner<T>(Call source, T value, out State constructed) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("constructed = source.ReturnConstructed.Copy();");
            writer.WriteLine("return value;");
        }

        writer.WriteLine($"public static void ReleaseOwner<T>(Call source, T value, EndOwner<T> end) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("if (source.ReturnConstructed) { end(value, source.ReturnConstructed); }");
        }

        writer.WriteLine($"public static T AssignOwner<T>(scoped ref T slot, scoped ref State constructed, Call source, T value, EndOwner<T>? end) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("try");
            using(writer.Block())
            {
                writer.WriteLine("if (end is not null && constructed)");
                using(writer.Block())
                {
                    writer.WriteLine("var previous = constructed.Copy();");
                    writer.WriteLine("State.Write(ref constructed, default);");
                    writer.WriteLine("end(slot, previous);");
                }
            }

            writer.WriteLine("finally");
            using(writer.Block())
            {
                writer.WriteLine("slot = value;");
                writer.WriteLine("State.Install(ref constructed, source.ReturnConstructed);");
            }

            writer.WriteLine("return value;");
        }

        writer.WriteLine($"public static T ReplaceOwner<T>(scoped ref T slot, scoped ref State constructed, Call source, T value, Call destination) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("var old = slot;");
            writer.WriteLine("destination.Returned(constructed.Copy());");
            writer.WriteLine("slot = value;");
            writer.WriteLine("State.Install(ref constructed, source.ReturnConstructed);");
            writer.WriteLine("return old;");
        }

        writer.WriteLine($"public static void SwapOwners<T>(scoped ref T left, scoped ref State leftState, scoped ref T right, scoped ref State rightState) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("var (previous, next) = (leftState.Copy(), rightState.Copy());");
            writer.WriteLine("var old = left;");
            writer.WriteLine("left = right;");
            writer.WriteLine("right = old;");
            writer.WriteLine("State.Install(ref leftState, next);");
            writer.WriteLine("State.Install(ref rightState, previous);");
        }

        writer.WriteLine($"public static ref T GetterReceiver<T>(ref T value, scoped ref State state, string key) {stackOnly}");
        using(writer.Block())
        {
            writer.WriteLine("_ = BeforeGetter(key, State.Share(ref state));");
            writer.WriteLine("return ref value;");
        }

        writer.WriteLine($"public static ref T OwnerReference<T>(Call source, ref T value) {stackOnly} => ref value;");
        writer.WriteLine($"public static ref readonly T ReadonlyOwnerReference<T>(Call source, in T value) {stackOnly} => ref value;");
        writer.WriteBlankLine();
    }
}