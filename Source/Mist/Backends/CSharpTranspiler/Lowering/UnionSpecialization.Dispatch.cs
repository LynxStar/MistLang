using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    public static IEnumerable<IReadOnlyList<IMistType>?> CopiesOf(Method slot, Method answer)
    {
        answer = !Specializes(answer) && answer.SourceDeclaration is { } source ? source : answer;
        if(Specializes(slot) != Specializes(answer))
        {
            return [];
        }

        if(!Specializes(slot))
        {
            return [null];
        }

        var answered = InstancesOf(answer).Select(arguments => Name(slot, arguments)).ToHashSet(StringComparer.Ordinal);
        return CopiesIn(slot.DeclaringType!, slot).Where(arguments => answered.Contains(Name(slot, arguments)));
    }

    public static IEnumerable<IReadOnlyList<IMistType>?> RestatedCopies(Method slot, MemberType writer)
    {
        if(!Specializes(slot))
        {
            return [null];
        }

        return CopiesIn(writer, slot);
    }

    public static IEnumerable<IReadOnlyList<IMistType>> CopiesIn(MemberType writer, Method method)
    {
        return SlotFillers.IsDispatched(method)
            ? InstancesOf(method).Where(arguments => ReferenceEquals(writer, method.DeclaringType)
                ? CopyVisibility.AdmitsInAssembly(writer, method, arguments)
                : CopyVisibility.Admits(writer, method, arguments))
            : InstancesOf(method);
    }

    public static bool Bridges(IMistType closing, Method answer, IReadOnlyList<IMistType>? copy)
    {
        var substitution = TypeSubstitution.ForReceiver(closing as ConstructedType);
        var contract = (closing as ConstructedType)?.Definition ?? closing;
        var slot = (contract as AbstractType)?.MethodsList.Find(candidate => candidate.Name == answer.Name
            && candidate.TypeParametersList.Count > 0
            && SlotSignatures.Answers(candidate, answer, substitution, TypeSubstitution.Empty, interner: null));

        return slot is null || CopiesOf(slot, answer).Any(arguments => copy is null || Name(slot, arguments!) == Name(slot, copy));
    }

    public static string Copied(string name, IReadOnlyList<IMistType>? arguments)
    {
        return arguments is null ? IdentifierSpelling.Of(name) : Name(name, arguments);
    }

    private static List<MethodUse> Calls(ProgramModelClass model, HashSet<Method> requiredMethods, CopiedBlocks blocks)
    {
        return
        [
            .. model.GenericCalls.All().Select(call => new MethodUse(
                call.Method.SourceDeclaration is { } source
                    && (source.DeclaringBlock?.DeclarationNode is not null || requiredMethods.Contains(source))
                    ? source : call.Method,
                call.TypeArguments)
            { BlockClosing = call.Method.BlockClosing }),
            .. model.GenericCalls.Extended.Select(method => new MethodUse(method.SourceDeclaration ?? method, []) { BlockClosing = method.BlockClosing }),
            .. model.GenericCalls.Read.SelectMany(read => blocks.Getter(read.Property) is { } getter
                ? new[] { new MethodUse(getter, []) { BlockClosing = read.Closing } } : []),
        ];
    }

    private static List<MethodUse> Dispatched(List<MethodUse> calls, DispatchedMethods dispatched)
    {
        return [.. calls.SelectMany(call => dispatched.Fillers(call.Method)
            .Select(filler => new MethodUse(filler, call.Arguments, call.Method)).Prepend(call))];
    }

    private sealed record MethodUse(Method Method, IReadOnlyList<IMistType> Arguments, Method? Slot = null)
    {
        public TypeSubstitution BlockClosing { get; init; } = TypeSubstitution.Empty;

        public bool Admits(IReadOnlyList<IMistType> closing)
        {
            return Slot is null || (CopyVisibility.AdmitsInAssembly(Slot.DeclaringType!, Slot, closing)
                && CopyVisibility.AdmitsInAssembly(Method.DeclaringType!, Method, closing));
        }
    }
}