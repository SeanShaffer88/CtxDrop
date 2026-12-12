using System.Text.Json.Nodes;

namespace CtxDrop.Domain.Tests;

public class ContextBundleTests
{
    static JsonObject Bundle() => new() { ["schema"] = ContextBundles.Schema, ["files"] = new JsonArray(
        new JsonObject { ["path"] = "b.txt", ["context"] = new JsonObject { ["file"] = new JsonObject { ["id"] = "sha256:b" },
            ["chunks"] = new JsonArray(new JsonObject { ["id"] = "c1", ["type"] = "paragraph", ["text"] = "alpha beta; person@example.org", ["loc"] = new JsonObject { ["line_start"] = 3 } }) } },
        new JsonObject { ["path"] = "a.csv", ["context"] = new JsonObject { ["file"] = new JsonObject { ["id"] = "sha256:a" },
            ["chunks"] = new JsonArray(new JsonObject { ["id"] = "c1", ["type"] = "table", ["text"] = "alpha beta", ["loc"] = new JsonObject { ["row_start"] = 1 } }) } }) };

    [Fact]
    public void Search_ranks_terms_then_path_and_keeps_distinct_file_citations()
    {
        var bundle = Bundle();
        var before = bundle.ToJsonString();
        var result = ContextBundles.Search(bundle, "alpha beta", 1);
        Assert.True((bool)result["truncated"]!);
        Assert.Equal("a.csv", (string?)result["matches"]![0]!["path"]);
        Assert.Equal("sha256:a", (string?)result["matches"]![0]!["file_id"]);
        Assert.Equal(1, (int)result["matches"]![0]!["loc"]!["row_start"]!);
        Assert.Equal(before, bundle.ToJsonString());
        Assert.Empty(ContextBundles.Search(bundle, "a.*")["matches"]!.AsArray());
    }

    [Fact]
    public void Schemas_fill_only_source_literals_and_do_not_invent_reasoning()
    {
        var contacts = ContextBundles.Project(Bundle(), "Contacts");
        Assert.Equal("person@example.org", (string?)contacts["items"]![0]!["email"]);
        Assert.Null(contacts["items"]![0]!["name"]);
        Assert.True((bool)contacts["needs_reasoning"]!);
        Assert.Single(ContextBundles.Project(Bundle(), "Line items")["items"]!.AsArray());
        Assert.Empty(ContextBundles.Project(Bundle(), "Action items")["items"]!.AsArray());
        Assert.Empty(ContextBundles.Project(Bundle(), "Risks")["items"]!.AsArray());
        Assert.Throws<ArgumentException>(() => ContextBundles.OutputSchema("unknown"));
    }

    [Fact]
    public void Search_rejects_invalid_contract_and_resource_limits()
    {
        Assert.Throws<ArgumentException>(() => ContextBundles.Search(new JsonObject(), "text"));
        Assert.Throws<ArgumentException>(() => ContextBundles.Search(Bundle(), " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => ContextBundles.Search(Bundle(), "text", 101));
    }

    [Fact]
    public void Malformed_citation_locations_are_rejected_before_projection_amplification()
    {
        var bundle = Bundle();
        bundle["files"]![0]!["context"]!["chunks"]![0]!["loc"] = new JsonObject { ["nested"] = new JsonArray(new string('x', 100_000)) };
        Assert.Throws<ArgumentException>(() => ContextBundles.Project(bundle, "Contacts"));
        Assert.Throws<ArgumentException>(() => ContextBundles.Search(bundle, "alpha"));
    }
}
