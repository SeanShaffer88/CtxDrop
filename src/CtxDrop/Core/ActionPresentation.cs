namespace CtxDrop.Core;

/// <summary>Presentation identities only. Stable action IDs retain their original execution contracts.</summary>
public static class ActionPresentation
{
    public static string? AliasOf(string id)=>id switch{"text.lines.filter"=>"text.filterlines","image.rotate180"=>"image.rot180","image.flip.vertical"=>"image.flipv",_=>null};
    public static string CanonicalId(string id)=>AliasOf(id)??id;
    public static IEnumerable<string> CompatibilityIds(string canonical)=>new[]{"text.lines.filter","image.rotate180","image.flip.vertical"}.Where(id=>AliasOf(id)==canonical);
    public static void Validate(IReadOnlyList<DropAction> actions)
    {
        var lookup=actions.ToDictionary(a=>a.Id,StringComparer.Ordinal);
        foreach(var alias in actions.Where(a=>a.MenuAliasOf is not null))
            if(!lookup.TryGetValue(alias.MenuAliasOf!,out var canonical)||canonical.MenuAliasOf is not null||canonical.Id==alias.Id)
                throw new InvalidOperationException("Menu aliases must reference an existing non-alias action.");
    }
}