using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed class ConstructionPlan(StepContent step)
{
    public bool Absent => step.Construction.Any(action => action.Phase == ConstructionPhase.Absent);
    public bool Zero => step.Construction.Any(action => action.Phase == ConstructionPhase.Zero);
    public bool HasEntries => step.Construction.Any(action => action.Phase == ConstructionPhase.Entry);

    public void Enter(Action<Constructor, bool> chain, Action body)
    {
        foreach(var action in step.Construction)
        {
            switch(action.Phase)
            {
                case ConstructionPhase.Base or ConstructionPhase.Sibling:
                    chain((Constructor)action.Site, action.Phase == ConstructionPhase.Sibling);
                    break;
                case ConstructionPhase.Body:
                    body();
                    break;
            }
        }
    }

    public void Follow(IReadOnlyList<ClosedField> fields, Action<SlotCapture, ClosedField> capture,
        Action<TypeParameter, ClosedField> forward, Action allocate, Action<ClosedField, SlotCapture?> install)
    {
        foreach(var action in step.Construction)
        {
            switch(action.Phase)
            {
                case ConstructionPhase.Capture:
                    var source = (SlotCapture)action.Site;
                    var destination = step.Construction.FirstOrDefault(item => item.Phase == ConstructionPhase.Install && item.Argument == source.Value);
                    if(fields.FirstOrDefault(field => field.Slot == destination?.Site) is { } target)
                    {
                        capture(source, target);
                    }

                    break;
                case ConstructionPhase.Forward:
                    if(fields.FirstOrDefault(field => field.Slot == action.Site) is { } slot)
                    {
                        forward((TypeParameter)action.Argument!, slot);
                    }

                    break;
                case ConstructionPhase.Construct or ConstructionPhase.Zero:
                    allocate();
                    break;
                case ConstructionPhase.Install:
                    if(fields.FirstOrDefault(field => field.Slot == action.Site) is { } stored)
                    {
                        install(stored, (action.Argument as CapturedValue)?.Capture);
                    }

                    break;
            }
        }
    }
}

internal sealed partial class BodyContent
{
    public ConstructionPlan Construction(object site)
    {
        return new(content.Of(site));
    }
}