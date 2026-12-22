# Text utilities

The Text menu, CLI `run` command and MCP `ctxdrop_run_action` tool use the same actions and job pipeline. The original file never changes. The result is a separate file, and the output planner adds a collision suffix if necessary. Cancellation and failure discard incomplete temporary results.

| Action id | Purpose | Parameters |
| --- | --- | --- |
| `text.lines.length` | Stable sort by line length | `descending` |
| `text.lines.filter` | Keep or remove matching lines | `find`, `match=literal/regex`, `result=keep/remove`, `ignorecase` |
| `text.format` | Normalize white space, wrap, unwrap or add line text | `format=space/wrap/unwrap/affix`, `width=10..1000`, `prefix`, `suffix` |
| `text.regex.replace` | Regex replacement | `find`, `replace`, `ignorecase` |
| `text.stripmarkdown` | Common Markdown to text | None |
| `text.txt.md` | Plain TXT to literal Markdown | None |
| `text.txt.rtf`, `text.txt.docx` | Plain TXT to editable RTF or Word | None |
| `text.txt.html` | Plain TXT to standalone HTML; text stays literal | None |
| `text.txt.pdf` | Plain TXT to a searchable, paginated PDF | Built-in PDF engine; Windows fonts |
| `text.xml.pretty`, `text.xml.min` | Format or minify XML | None |
| `text.yaml.pretty`, `text.yaml.min` | Block or compact YAML | None |
| `text.table.markdown` | CSV or JSON objects to Markdown table | None |
| `text.privacy.redact` | Hide personal details by rules | `emails`, `phones`, `cards` |
| `text.md.toc` | Markdown headings as a linked table of contents | None |
| `text.links` | Unique web and Markdown destinations | None |
| `text.md.epub` | Offline EPUB through optional Pandoc | None |

These in-memory utilities accept at most 4,194,304 UTF-16 characters. Expanding results have an 8,388,608-character limit. They fail rather than truncate. Wrap preserves paragraphs, does not split words and counts Unicode text elements. Sorting counts UTF-16 line length and preserves equal-length order. An empty filter, heading list or link list reports that no matching text was found.

Regex uses the .NET nonbacktracking subset, up to 256 pattern characters and 4096 replacement characters. The engine timeout is 250 ms. Filtering and replacement have a five-second operation budget. Pattern lookaround and backreferences are rejected. Replacement capture references such as `$1`, `${name}`, `$&`, `$$`, `$+`, `$_`, `$\u0060` and `$'` follow .NET substitution rules, with incremental output bounds. See [Microsoft regex guidance](https://learn.microsoft.com/en-us/dotnet/standard/base-types/best-practices-regex).

XML prohibits DTDs, external entities and nesting beyond 128 levels. It preserves mixed content and `xml:space`; minify removes indentation between elements. YAML uses pinned YamlDotNet 18.1.2 parsing events, not object deserialization. Its limits are 100,000 events and 64 nesting levels. It preserves scalar text and quoting and removes comments. Anchors, aliases and custom tags fail with a clear message; they are never silently expanded or discarded. See [YamlDotNet event APIs](https://github.com/YamlDotNet/YamlDotNet/tree/v18.1.2/YamlDotNet/Core/Events).

Plain TXT to Markdown uses a [CommonMark fenced block](https://spec.commonmark.org/0.31.2/#fenced-code-blocks). Characters such as brackets, asterisks, and HTML stay literal. This action accepts TXT files up to 4 MiB in UTF-8 or BOM-marked UTF-16. The new file uses UTF-8 without a BOM and LF line endings. If the source has no final line break, the action adds one before the closing fence. The source remains unchanged. Malformed text and unsupported control characters do not produce an output. This action does not need LibreOffice or Pandoc.

The same input rules apply to the native RTF and DOCX routes. They keep plain text, blank lines and tabs as editable text. They normalize CR, LF and CRLF as paragraph boundaries and cannot infer styles, pagination, or other document layout. They do not require an Office program. The DOCX action validates the staged Word package before it publishes the output.

Markdown helpers support common headings, links, lists, emphasis and fenced code. They are not a full Markdown parser. Relative link destinations are listed as text and never opened. Table cells escape markup and pad ragged rows. JSON tables reuse the existing JSON-to-CSV contract for arrays of objects.

Privacy redaction is a rule-based aid. It hides email-like strings, telephone-like numbers and card candidates that pass the Luhn checksum. It cannot guarantee anonymization, and some unrelated numbers can match. Review results before sharing. No model or service receives the text.

The existing `text.stats` action adds a reading estimate at 200 words per minute and the ten most frequent words for files up to 4 MB. Larger files keep streaming counts and show the estimate without frequent words. The report uses Unicode letters and numbers and does not infer language.

Markdown-to-EPUB requires a locally installed Pandoc with embedded data files. It uses CommonMark, `--sandbox` and `--fail-if-warnings`. It embeds no linked images or other external resources and fails on warnings. This keeps the conversion offline and prevents source documents from reading unrelated local files. See [Pandoc sandbox limits](https://pandoc.org/MANUAL.html#option--sandbox). External conversion has the normal process timeout and cancellation boundary; a failed process never commits a partial EPUB.

TXT to HTML saves a UTF-8, standalone page with literal text. It does not run markup from the source or load outside resources. TXT to PDF uses Windows Courier New to lay out searchable text on US Letter pages, expands tabs, and wraps long lines. The action requires the local font, accepts up to 4 MiB of text and 500 pages, and refuses scripts or characters it cannot render correctly. Use HTML for those inputs. Both conversions keep the source unchanged and choose a new output name rather than replace an existing file.

## Structured files

- **CSV → TSV** and **TSV → CSV** preserve field values, including leading zeroes,
  quoted separators, empty fields, and embedded newlines. TSV uses CSV-style
  quoting when a field contains a tab, a newline, or a quote. Some TSV readers do
  not accept quoted fields. CtxDrop does not evaluate formulas; spreadsheet
  software may still interpret formula-like values when opening the output.
- **JSON → YAML** and **YAML → JSON** use a single JSON-compatible document.
  Quoted YAML values stay strings. Only lowercase `true`, `false`, `null`, and
  exact JSON number syntax are inferred as typed scalars. For example, a date,
  `yes`, or `01` stays text. Numeric tokens are not routed through a floating-point
  number. Multiple documents, tags, aliases, merge keys, and duplicate or
  non-string keys are refused. Formatting and comments are not carried over.
- **Extract PDF text (built in)** extracts the existing text layer. It does not
  preserve page layout, guarantee reading order for columns, or perform OCR.
  Output uses form-feed page breaks. Pages with no text remain empty. Use OCR for
  scans. Limits are 32 MiB and 200 pages, with additional per-page and output
  text limits. Protected PDFs are refused.

## Spreadsheet and database conversions

- **CSV → XLSX** treats every cell as text. It does not turn *001* into a number or
  a cell starting with *=* into a formula. CSV headings occupy the first row;
  duplicate headings can remain because the workbook is a grid, not a database.
  Column widths are set from the data up to a readable limit; widen a column
  to view unusually long values. The cell contents are not shortened.
- **XLSX → CSV** uses one visible worksheet. Hidden rows/columns, merged cells,
  multiple worksheets and formulas with no cached value are refused rather
  than guessed. Formatting does not carry over. Stored numeric date serials
  remain numbers; explicit date strings stay text. Formula caches are not
  recalculated. If a text value begins with a formula-like character, opening
  the CSV in a spreadsheet can interpret it; open untrusted values as text.
### Export a SQLite table or inspect table names

Drop a recognized `.sqlite`, `.sqlite3`, or `.db` file and use **Convert > Data**.
Run **List SQLite tables as JSON** to see exact names, kinds, and column counts
before exporting. The result is an array of metadata records; no stored rows
are read. For a database with more than one schema entry, enter the exact
name of an ordinary stored table in **Table name**. Through MCP or the CLI
use parameter `table`; omit it for a closed single-table database.

Exports support CSV, TSV, JSON, JSON Lines, YAML, Excel, standalone HTML,
and Markdown. JSON, JSON Lines, and YAML preserve integers, real numbers,
text, and nulls. Text-table outputs use a blank for null. Excel writes
text cells and no formulas; for CSV or TSV, import untrusted spreadsheet
values as text. Row order is not specified. This is a data export, not a
database backup: indexes, schema, and constraints are not exported.
The output never replaces an existing file.

The reader requires Windows SQLite 3.37 or newer. Use a closed standalone
database no larger than 32 MiB, without WAL mode or journal sidecars, and a
stored table without hidden/generated columns, BLOB cells, or embedded NULs.
Table exports also enforce row, column, data-size, and read-time limits.
On a failed job CtxDrop does not commit output or change the source.

### Markdown tables and XML-to-YAML

TSV, JSON Lines, YAML, and Excel now have direct Markdown-table actions.
JSON Lines and YAML must contain flat records, and Excel uses stored values
from one visible sheet. Markup and separators in cells are displayed as text;
line breaks become HTML line breaks in the Markdown table. XML-to-YAML uses
the same structural projection as XML-to-JSON, including namespaces,
attributes, and mixed content in document order. It does not process a DTD.

### Creating a SQLite database

- **CSV → SQLite** uses the Windows SQLite library to create a new database with
  one *data* table. Its first row defines nonempty, unique column names and each
  field is stored as TEXT. Empty text stays empty, not NULL. Ragged records and
  duplicate headers are rejected. No input value is executed as SQL.
- **TSV → JSON** uses the first row as unique keys and keeps every field a string,
  including empty values and leading zeroes. Quote rules match CSV with a tab
  delimiter. Ragged rows are rejected.
- **JSON Lines → CSV** expects one flat JSON object per nonempty line. It uses the
  first-seen union of keys for headers. Missing keys and JSON null both become
  empty CSV cells, so that distinction is lost. Duplicate keys, nested values,
  and invalid lines are rejected. Numbers keep their original digit spelling.
- **XML → JSON** is a structural mapping, not a guess at the data schema. The
  result has an ordered *document* array, with qualified element and attribute
  names, namespace declarations, and ordered text, CDATA, comment and
  processing-instruction nodes. DTDs and external entities are not processed.
  XML parsing normalizes line endings and character references.

## More offline data conversions

In Windows, look under **Convert > Data**. MCP lists the same actions for the
selected files. These conversions do not need Office, external commands or a
network connection.

| Input | New outputs |
| --- | --- |
| CSV | JSON Lines, standalone HTML table |
| TSV | JSON Lines, standalone HTML table, XLSX, SQLite |
| JSON array of objects | JSON Lines, TSV, standalone HTML table |
| JSON Lines (one object per record) | JSON array, YAML list, TSV, standalone HTML table |
| INI | JSON, YAML |
| XLSX | TSV from one visible worksheet |

CSV and TSV cells stay literal in JSON Lines, HTML, Excel and SQLite output.
Quoted fields retain separators and line breaks. JSON Lines, HTML and SQLite
reject unequal rows. Excel can hold rows of different lengths. JSON object keys must be unique. TSV and HTML from JSON or JSON Lines
accept only flat records; missing and null values become blank cells. Large
JSON number tokens are kept without rounding. Import untrusted TSV as text:
spreadsheet apps may interpret formula-like values when opening it.

INI output separates global keys from named sections, keeps all values as
strings, and rejects ambiguous duplicate keys or sections. The Excel input
action exports stored values only; it does not recalculate formulas or keep
formatting. SQLite output requires the Windows SQLite system component. Input
size and row limits apply. Failure leaves the source and existing outputs
unchanged.

Excel can also export one visible worksheet to JSON, JSON Lines or an HTML
table. The first row supplies field names or column labels. JSON and JSON
Lines require nonempty, unique names. Values are stored as text. Missing
cells stay blank without shifting later columns. Formulas use only saved
results; layout and formatting are not exported.

Flat JSON and JSON Lines can produce an XLSX workbook. The first occurrence
of each field determines its column. All cells use text, so formula-like
values and long numbers remain literal. Missing fields and null values
become blank cells. Nested fields are not supported.

CSV, TSV and Excel can also export rows as a YAML list of objects. The first
row supplies nonempty, unique field names. Output quotes cell strings so a
YAML reader does not treat numbers, booleans, or empty strings as typed values.

YAML or YML can convert a list of objects to JSON Lines, including nested
fields. For CSV, TSV, HTML, XLSX and SQLite, use a list of flat objects.
Columns follow their first occurrence. Missing fields and null values become
blank cells. CSV and TSV can be interpreted by spreadsheet software; import
untrusted output as text. XLSX and SQLite store values as text. JSON and
JSON Lines can also write a SQLite table using flat objects. SQLite requires
the Windows SQLite system component and rejects names that collide in SQLite.
