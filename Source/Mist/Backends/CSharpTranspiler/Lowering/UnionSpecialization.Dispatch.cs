using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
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
        return (SlotFillers.IsDispatched(method)
            ? InstancesOf(method).Where(arguments => ReferenceEquals(writer, method.DeclaringType)
                ? CopyVisibility.AdmitsInAssembly(writer, method, arguments)
                : CopyVisibility.Admits(writer, method, arguments))
            : InstancesOf(method)).Where(arguments => FitsReceiver(method, arguments));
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

    public static string Copied(Method method, string name, IReadOnlyList<IMistType>? arguments)
    {
        return arguments is null ? IdentifierSpelling.Of(name) : Marked(method, Name(name, arguments), arguments);
    }

    private static List<MethodUse> Calls(ProgramModelClass model, HashSet<Method> requiredMethods)
    {
        return [.. model.GenericCalls.All().Select(call => call.Method.SourceDeclaration is { } source && requiredMethods.Contains(source)
                ? new MethodUse(source, call.TypeArguments) { BlockArguments = MethodUse.OfBlock(call.Method) }
                : MethodUse.Of(call.Method, call.TypeArguments)),
            .. model.GenericCalls.OfBlocks().Concat(model.GenericCalls.Reads().Select(ExtensionPropertyCalls.Getter).OfType<InvocationExpression>().Select(read => read.Method!))
                .Select(method => MethodUse.Of(method, []))];
    }

    private static List<MethodUse> Dispatched(List<MethodUse> calls, DispatchedMethods dispatched)
    {
        return [.. calls.SelectMany(call => dispatched.Fillers(call.Method)
            .Select(filler => new MethodUse(filler, call.Arguments, call.Method)).Prepend(call))];
    }

    private sealed record MethodUse(Method Method, IReadOnlyList<IMistType> Arguments, Method? Slot = null)
    {
        public IReadOnlyList<IMistType> BlockArguments { get; init; } = [];

        public static MethodUse Of(Method called, IReadOnlyList<IMistType> arguments)
        {
            var declared = called.SourceDeclaration is { DeclaringBlock.DeclarationNode: not null } source ? source : called;
            return new MethodUse(declared, arguments) { BlockArguments = OfBlock(called) };
        }

        public static IReadOnlyList<IMistType> OfBlock(Method called)
        {
            return called.DeclaringBlock is { DeclarationNode: not null } block
                ? block.TypeParametersList.ConvertAll(parameter => called.BlockClosing.Apply(parameter, interner: null))
                : [];
        }

        public object NameOver(IReadOnlyList<IMistType> arguments)
        {
            var method = Slot ?? Method;
            return (method.SourceDeclaration ?? method, string.Join(";", arguments.Select(argument => argument.FullyQualifiedName)));
        }

        public bool Admits(IReadOnlyList<IMistType> closing)
        {
            return Slot is null || (CopyVisibility.AdmitsInAssembly(Slot.DeclaringType!, Slot, closing)
                && CopyVisibility.AdmitsInAssembly(Method.DeclaringType!, Method, closing));
        }
    }
}