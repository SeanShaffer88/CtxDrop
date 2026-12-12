namespace CtxDrop.Tests;
public sealed class MoveDestinationsTests
{
    [Fact]
    public void Normalize_bounds_favorites_deduplicates_paths_and_keeps_missing_folders()
    {
        using var dir=new TestDir();string missing=Path.Combine(dir.Path,"missing");
        var settings=Make.Settings();settings.HiddenMoveDefaults=["music","MUSIC","unknown"];
        settings.MoveLocations=[new(){Id=Guid.NewGuid().ToString(),Label=" Missing ",Path=missing},new(){Id=Guid.NewGuid().ToString(),Label="Duplicate",Path=missing},new(){Id="bad",Label="Bad",Path=dir.Path}];
        MoveDestinations.Normalize(settings);Assert.Equal(["music"],settings.HiddenMoveDefaults);var favorite=Assert.Single(settings.MoveLocations);Assert.Equal("Missing",favorite.Label);
        var result=Assert.Single(MoveDestinations.Build(settings,new Dictionary<string,string>(),_=>false));Assert.False(result.Available);Assert.Equal(missing,result.Path);
    }
    [Fact]
    public void Defaults_follow_known_order_hidden_defaults_stay_hidden_and_custom_is_last()
    {
        using var dir=new TestDir();var settings=Make.Settings();settings.HiddenMoveDefaults=["music"];settings.MoveLocations=[new(){Id=Guid.NewGuid().ToString("N"),Label="Favorite",Path=dir.Path}];
        var defaults=MoveDestinations.DefaultIds.ToDictionary(id=>id,id=>Path.Combine(dir.Path,id));
        var result=MoveDestinations.Build(settings,defaults,_=>true);Assert.Equal(["desktop","documents","downloads","pictures","videos"],result.Where(x=>x.IsDefault).Select(x=>x.Id));Assert.False(result[^1].IsDefault);
    }
    [Fact]
    public void Custom_locations_round_trip_through_settings_json_and_reject_command_templates()
    {
        using var dir=new TestDir();var settings=Make.Settings();settings.MoveLocations=[new(){Id=Guid.NewGuid().ToString(),Label="Owned",Path=dir.Path},new(){Id=Guid.NewGuid().ToString(),Label="Command",Path="$(command)"}];
        MoveDestinations.Normalize(settings);var restored=System.Text.Json.JsonSerializer.Deserialize<Settings>(System.Text.Json.JsonSerializer.Serialize(settings))!;MoveDestinations.Normalize(restored);
        Assert.Equal(dir.Path,Assert.Single(restored.MoveLocations).Path);
    }
}