namespace CtxDrop.Core;

/// <summary>Read-only representative naming over an immutable, evidence-filtered selection. Call on a bounded background worker.</summary>
internal static class ActionOutputPreview
{
    internal static string? Describe(DropAction action,IReadOnlyList<InputItem> exactTargets,Settings settings,IReadOnlyDictionary<string,string> supplied,CancellationToken ct)
    {
        if(SensitiveParameters.HasSensitiveParameters(action)||action.PlannedOutput is null||exactTargets.Count==0||action.Mode==ActionMode.Batch&&exactTargets.Count!=1)return null;
        // These naming delegates read image metadata; selection previews never parse file content.
        if(action.Id is "image.strip" or "image.resize" or "image.half" or "image.fit1920" or "image.fit1280")return null;
        var input=exactTargets[0];if(action.Mode==ActionMode.Batch&&input.BaseDir!=input.Dir)return null;
        try
        {
            ct.ThrowIfCancellationRequested();var resolved=Automation.ResolveParams(action,supplied);
            if(action.Id is "text.filterlines" or "text.lines.filter"&&string.IsNullOrWhiteSpace(resolved.GetValueOrDefault("find")))return null;
            if(action.PlannedOutput(input,resolved) is not { } planned)return null;
            var planner=new OutputPlanner(settings);string dir=planner.ConfiguredDir(input.Dir);
            var path=planner.PreviewPath(dir,planned,ct);if(path is null)return null;
            string description=Loc.F("preview.output","Expected folder: {0} | Example: {1} | The actual folder or name can change",dir,Path.GetFileName(path));
            return exactTargets.Count>1?description+" · "+Loc.F("preview.representative","Example for 1 of {0} files",exactTargets.Count):description;
        }
        catch(Exception ex)when(ex is AutomationException or ToolException or ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException){return null;}
    }
}
