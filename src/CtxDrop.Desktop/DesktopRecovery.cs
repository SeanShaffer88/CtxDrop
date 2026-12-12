using System.Text.Json.Nodes;
using CtxDrop.Core;

namespace CtxDrop.Desktop;

public sealed record RecoveryPreview(PendingRun Pending, DropAction? Action, ResumePlan? Plan, bool HasJournal, string? Refusal);

/// <summary>Explicit desktop recovery over the shared pending-run and fingerprint contracts.</summary>
public static class DesktopRecovery
{
    public static PendingRun Prepare(DropAction action, IReadOnlyList<string> paths, IReadOnlyDictionary<string,string> values, Settings settings,string? outputDirectory=null)
    {
        if(SensitiveParameters.HasSensitiveParameters(action))throw new InvalidOperationException("Private-input actions are not saved for resume.");
        var (items,_,_)=Automation.Inspect(paths,settings);
        var targets=action.Targets(items);
        return PrepareTargets(action,targets,values,outputDirectory);
    }
    public static PendingRun PrepareTargets(DropAction action,IReadOnlyList<InputItem> targets,IReadOnlyDictionary<string,string> values,string? outputDirectory=null)
    {
        if(SensitiveParameters.HasSensitiveParameters(action))throw new InvalidOperationException("Private-input actions are not saved for resume.");
        if(targets.Count==0)throw new ArgumentException("This action cannot use the selected files.");
        string? output=string.IsNullOrWhiteSpace(outputDirectory)?null:Path.GetFullPath(Environment.ExpandEnvironmentVariables(outputDirectory));
        return new(){ActionId=action.Id,Paths=targets.Select(i=>i.Path).ToList(),Parameters=SensitiveParameters.ForPersistence(action,values),OutputDirectory=output,
            Origins=targets.ToDictionary(i=>i.Path,i=>new InputOrigin(i.BaseDir,i.Root),PathIdentity.Comparer)};
    }
    public static RecoveryPreview Preview(PendingRun pending,Settings settings,IReadOnlyList<RunRecord> history)
    {
        if(pending.Paths.Any(p=>string.IsNullOrWhiteSpace(p)||!Path.IsPathFullyQualified(p)))
            return new(pending,null,null,false,"The saved run has invalid file paths. Discard it and select the files again.");
        var action=Automation.RunnableActions(settings).FirstOrDefault(a=>a.Id==pending.ActionId);
        if(action is null)return new(pending,null,null,false,"This action is no longer available. You can discard the saved record.");
        if(SensitiveParameters.HasSensitiveParameters(action))return new(pending,action,null,false,"This action needs private input. Start it again and choose the private file.");
        var (items,_,_)=Automation.Inspect(pending.Paths,settings);
        var targets=action.Targets(items);
        if(targets.Count==0)return new(pending,action,null,false,"The saved files are unavailable or this action cannot use them now.");
        var record=history.FirstOrDefault(r=>r.Id==pending.Id);
        return new(pending,action,ResumePlanner.Plan(targets.Select(i=>i.Path),record),record is not null,null);
    }
    public static IReadOnlyList<string> Choose(RecoveryPreview preview,bool retryUncertain)
    {
        if(preview.Refusal is not null||preview.Plan is null)return [];
        var chosen=preview.Plan.ToRun.ToHashSet(PathIdentity.Comparer);
        if(retryUncertain)chosen.UnionWith(preview.Plan.Uncertain);
        return preview.Pending.Paths.Where(chosen.Contains).ToArray();
    }
    /// <summary>At explicit resume, retain held work and remove only fingerprint-matched completed inputs.</summary>
    public static PendingRun ForResume(RecoveryPreview preview)
    {
        if(preview.Refusal is not null||preview.Plan is null)throw new InvalidOperationException("This saved run cannot resume.");
        var skipped=preview.Plan.Skipped.ToHashSet(PathIdentity.Comparer);
        var original=preview.Pending;
        return new(){Id=original.Id,ActionId=original.ActionId,CreatedUtc=original.CreatedUtc,Parameters=new(original.Parameters),
            OutputDirectory=original.OutputDirectory,Origins=new(original.Origins,PathIdentity.Comparer),Paths=original.Paths.Where(p=>!skipped.Contains(p)).ToList()};
    }
    /// <summary>Only known completed files leave the queue. Failed, canceled and held files remain pending.</summary>
    public static IReadOnlyList<string> Remainder(PendingRun pending,JsonObject result)
    {
        var complete=new HashSet<string>(PathIdentity.Comparer);
        foreach(var row in (result["results"] as JsonArray)?.OfType<JsonObject>()??[])
            if(row["status"]?.ToString() is "done" or "skipped")
                foreach(var path in (row["inputs"] as JsonArray)?.Select(p=>p?.ToString()).OfType<string>()??[])complete.Add(path);
        return pending.Paths.Where(p=>!complete.Contains(p)).ToArray();
    }
}
