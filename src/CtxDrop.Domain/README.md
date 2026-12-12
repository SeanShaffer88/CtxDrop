# CtxDrop.Domain

Reusable .NET 10 domain code, licensed under the repository [MIT license](../../LICENSE). The code is original CtxDrop code. It has no external packages, UI, file access, background tasks or network access.

`JobStatusRules` validates job state transitions. `JobFailure` and `SecretRedactor` describe failures without secrets. `TextUtilities` provides bounded, deterministic text transforms. `TextDocuments` provides heuristic privacy redaction and Markdown outlines/links. `ColorPalette` computes bounded RGB histograms. `FloatingTargetResize` performs proportional logical-pixel wheel sizing without window or settings access. `ContextBundles` projects typed context into bounded, cited bundles.

```csharp
using CtxDrop.Domain;

var size = FloatingTargetResize.Apply(100, 200, 120, 0, enabled: true, minimum: 64, maximum: 1024);
var palette = ColorPalette.Extract(new byte[] { 255, 0, 0, 255, 0, 0, 0, 0, 255 }, count: 2);
string sorted = TextUtilities.SortByLength("long\nx\nbb\n", descending: false);
string errors = TextUtilities.FilterLines(sorted, "error", regex: false,
    keep: true, ignoreCase: true, cancellationToken);
```

Text transforms accept at most 4,194,304 UTF-16 characters. Expanding transforms reject output beyond 8,388,608 characters. They never silently truncate. Callers supply cancellation and own input decoding and result persistence. Regex uses the .NET nonbacktracking subset with patterns up to 256 characters and a 250 ms engine timeout. Line filtering and replacement also have a five-second operation budget. Lookaround and backreferences in the pattern are rejected. Capture references in replacement strings remain supported.

XML rejects DTDs, external entities and nesting beyond 128 levels. Formatting preserves mixed content and `xml:space`. Minification removes indentation only between child elements. Markdown stripping handles common headings, list prefixes, inline code, links, emphasis and fenced code. It is not a full Markdown parser. Word reports use Unicode letters and numbers and a reading estimate of 200 words per minute. They do not infer language or meaning.

Tests run with `dotnet test tests/CtxDrop.Domain.Tests -c Release`. Independent packed-artifact consumption is a separate release verification gate.
