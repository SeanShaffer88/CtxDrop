using System.Text.Json.Nodes;

namespace CtxDrop.Core;

public static partial class Automation
{
    /// <summary>Read-only preflight. Never calls an action, reserves a path, or probes writability by creating a file.</summary>
    public static JsonObject Plan(RunRequest req, Settings s, CancellationToken ct)
    {
        var prepared = PrepareRun(req, s, ct, checkSensitiveSelection: true);
        var (action, settings, values, groups, notApplicable, problems, truncated, _) = prepared;
        var planner = new OutputPlanner(settings);
        var outputs = new JsonArray();
        bool mayChangeInputs = EffectLine.ChangesOriginals(action);
        var picked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            ct.ThrowIfCancellationRequested();
            var first = group[0];
            string? directory = null, candidate = null, collision = null;
            string estimate = "not_available";
            string? refusal = action.MayTouchInputs
                ? group.Select(item => MutationPathPolicy.System.Check(item.Path)).OfType<string>().FirstOrDefault()
                : null;
            if (refusal is null && !Preflight.HasNoOutput(action))
                refusal = MutationPathPolicy.System.Check(planner.ConfiguredDir(first.Dir));
            if (refusal == MutationPathPolicy.MissingDrive && !req.SkipExisting && string.IsNullOrWhiteSpace(req.OutputDir))
            {
                // The fallback itself is only decided at run time; do not invent an example.
                estimate = "fallback_may_be_used";
                refusal = null;
            }
            if (refusal is not null) estimate = "blocked";
            // Some batch handlers derive the name or destination from the full selection.
            if (estimate == "not_available" && !Preflight.HasNoOutput(action) && !mayChangeInputs && (action.Mode != ActionMode.Batch || (group.Count == 1 && first.BaseDir == first.Dir)))
            {
                directory = planner.ConfiguredDir(first.Dir);
                try
                {
                    if (ActionOutputPreview.CanSampleName(action) && action.PlannedOutput!(first, values) is { } name)
                    {
                        var preferred = Path.Combine(directory, OutputPlanner.SafeStem(name.Stem) + name.Ext);
                        if (req.SkipExisting)
                        {
                            preferred = OutputPlanner.PreferredPath(directory, name);
                            bool occupied = OutputPlanner.DestinationExists(preferred) || OutputPlanner.IsReserved(preferred) || picked.Contains(preferred);
                            if (occupied) collision = preferred;
                            else { candidate = preferred; picked.Add(preferred); }
                            estimate = occupied ? "would_skip_existing" : "example";
                        }
                        else
                        {
                            candidate = planner.PreviewPath(directory, name, ct, additionallyTaken: picked.Contains);
                            if (!string.Equals(candidate, preferred, StringComparison.OrdinalIgnoreCase))
                                collision = preferred;
                            if (candidate is not null)
                            {
                                picked.Add(candidate);
                                estimate = "example";
                            }
                            else estimate = "no_example_in_search_limit";
                        }
                    }
                }
                catch (ToolException ex)
                {
                    refusal = ex.Message;
                    estimate = "blocked";
                    candidate = collision = null;
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
                {
                    // A naming hint is not a promise: leave it unavailable rather than guessing.
                    candidate = collision = null;
                }
            }

            var output = new JsonObject
            {
                ["inputs"] = Strings(group.Select(i => i.Path)),
                ["configured_directory"] = directory,
                ["example_output"] = candidate,
                ["likely_collision"] = collision,
                ["estimate"] = estimate,
            };
            if (refusal is not null) output["refusal"] = refusal;
            outputs.Add(output);
        }

        var plan = new JsonObject
        {
            ["ok"] = true,
            ["schema"] = "ctxdrop.plan/1",
            ["dry_run"] = true,
            ["action"] = action.Id,
            ["may_change_inputs"] = mayChangeInputs,
            ["params"] = new JsonObject([.. SensitiveParameters.ForDisplay(action, values)
                .Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)JsonValue.Create(kv.Value)))]),
            ["groups"] = outputs,
            ["discovered_count"] = groups.Sum(g => g.Count) + notApplicable.Count,
            ["accepted_count"] = groups.Sum(g => g.Count),
            ["not_applicable"] = Strings(notApplicable),
            ["problems"] = Strings(problems),
            ["truncated"] = truncated,
            ["output_override"] = string.IsNullOrWhiteSpace(req.OutputDir) ? null : settings.OutputFolder,
            ["collision_policy"] = req.SkipExisting ? "skip_existing" : "keep_both",
            ["note"] = req.SkipExisting ? "No action ran. Occupied names are skipped, including names expected from earlier inputs if they succeed. No fallback folder is used. Final names and permissions are checked again at run time."
                : "No action ran. Output examples do not reserve paths. Content, permissions, fallback, and final names are checked at run time.",
        };
        if (prepared.HasSensitiveSelection) plan["privacy_notice"] = SensitiveSelectionNotice.Message;
        return plan;
    }
}
