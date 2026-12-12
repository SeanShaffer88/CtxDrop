using System.Globalization;
using System.Text;

namespace CtxDrop.Core;

/// <summary>
/// The line-based text actions (line endings, UTF-8 conversion, line operations, counts) over files too
/// big to hold in memory. The design follows VeloEdit's discipline for huge files — never materialize the
/// text; work in bounded pieces and let an index, not the data, grow: every pass here reads and writes in
/// fixed-size chunks, sorting spills sorted runs to temp files and merges them, and reverse/shuffle first
/// copy the lines to a temp file behind a sparse index (one offset every <see cref="IndexStride"/> lines),
/// so peak memory stays flat however large the file gets. The one unavoidable exception is a single line:
/// a line is a string, so a pathological one-line file still needs that line's length.
///
/// Files up to <see cref="TextOps.MaxFileBytes"/> keep using the in-memory code, so small-file behavior is
/// byte-for-byte what it has always been; these paths only run above that, up to
/// <see cref="TextOps.MaxStreamFileBytes"/>.
/// </summary>
public static class TextStream
{
    const int ChunkChars = 65536;
    const int IndexStride = 4096;      // lines between sparse-index checkpoints (VeloEdit uses 64 KB of bytes; lines are the unit here)
    const int SortRunLines = 65536;    // lines per sorted run before it spills to a temp file
    const long SortRunChars = 32L * 1024 * 1024;

    public static bool IsLarge(string path) => new FileInfo(path).Length > TextOps.MaxFileBytes;

    static void GuardSize(string path)
    {
        long size = new FileInfo(path).Length;
        if (size > TextOps.MaxStreamFileBytes)
            throw new ToolException(string.Format(CultureInfo.InvariantCulture,
                "{0} is too large for this action ({1}; the limit is {2}).", Path.GetFileName(path), Fmt.Bytes(size), Fmt.Bytes(TextOps.MaxStreamFileBytes)));
    }

    // ── Encoding ─────────────────────────────────────────────────────────────────

    /// <summary>
    /// The encoding <see cref="TextOps.Decode"/> would report, decided from the first 64 KB: BOM first, then
    /// strict UTF-8 (a sequence cut off at the sample's edge still counts), then the legacy ANSI code page.
    /// A file whose first invalid byte sits past the sample is read as UTF-8 with replacement characters
    /// where the in-memory path would have fallen back to ANSI — the only place the two paths can differ.
    /// </summary>
    public static (Encoding Encoding, string Name) DetectEncoding(string path)
    {
        var sample = new byte[65536];
        int read = 0;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            while (read < sample.Length)
            {
                int n = fs.Read(sample, read, sample.Length - read);
                if (n == 0) break;
                read += n;
            }
        if (read >= 3 && sample[0] == 0xEF && sample[1] == 0xBB && sample[2] == 0xBF) return (new UTF8Encoding(false), "UTF-8 with BOM");
        if (read >= 2 && sample[0] == 0xFF && sample[1] == 0xFE) return (Encoding.Unicode, "UTF-16 LE");
        if (read >= 2 && sample[0] == 0xFE && sample[1] == 0xFF) return (Encoding.BigEndianUnicode, "UTF-16 BE");
        try
        {
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(sample, 0, read);
            return (new UTF8Encoding(false), "UTF-8");
        }
        catch (DecoderFallbackException ex)
        {
            if (ex.Index >= read - 3) return (new UTF8Encoding(false), "UTF-8"); // cut off mid-sequence at the edge
            var ansi = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
            return (ansi, ansi.WebName);
        }
    }

    /// <summary>The output encoding both text paths write for a detected encoding name (legacy becomes UTF-8).</summary>
    internal static Encoding OutputEncoding(string name) => name switch
    {
        "UTF-8 with BOM" => new UTF8Encoding(true),
        "UTF-16 LE" => new UnicodeEncoding(false, true),
        "UTF-16 BE" => new UnicodeEncoding(true, true),
        _ => new UTF8Encoding(false),
    };

    static StreamReader OpenReader(string path, Encoding encoding) =>
        new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous),
            encoding, detectEncodingFromByteOrderMarks: true, bufferSize: ChunkChars);

    static StreamWriter OpenWriter(string path, Encoding encoding) =>
        new(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
                1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous), encoding);

    // ── Line endings and encoding conversion ─────────────────────────────────────

    /// <summary>What <see cref="TextOps.Describe"/> would say about the whole file, counted in one pass.</summary>
    public static async Task<string> DescribeAsync(string path, CancellationToken ct)
    {
        GuardSize(path);
        var (enc, _) = DetectEncoding(path);
        using var reader = OpenReader(path, enc);
        var buf = new char[ChunkChars];
        long crlf = 0, lf = 0;
        bool prevCr = false;
        int n;
        while ((n = await reader.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
            for (int i = 0; i < n; i++)
            {
                if (buf[i] == '\n') { if (prevCr) crlf++; else lf++; }
                prevCr = buf[i] == '\r';
            }
        return crlf > 0 && lf > 0 ? "mixed" : crlf > 0 ? "CRLF" : lf > 0 ? "LF" : "none";
    }

    /// <summary>Line-ending conversion, streamed char by char (a CR at a chunk edge is held for its LF).</summary>
    public static async Task ConvertLineEndingsAsync(string path, string output, string newline, CancellationToken ct)
    {
        GuardSize(path);
        var (enc, name) = DetectEncoding(path);
        using var reader = OpenReader(path, enc);
        await using var writer = OpenWriter(output, OutputEncoding(name));
        var buf = new char[ChunkChars];
        var outBuf = new char[ChunkChars + 2];
        int n;
        bool skipLf = false;
        while ((n = await reader.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            int o = 0;
            for (int i = 0; i < n; i++)
            {
                char c = buf[i];
                if (skipLf) { skipLf = false; if (c == '\n') continue; }
                if (c == '\r') { foreach (var nc in newline) outBuf[o++] = nc; skipLf = true; }
                else if (c == '\n') { foreach (var nc in newline) outBuf[o++] = nc; }
                else outBuf[o++] = c;
                if (o > outBuf.Length - 4)
                {
                    await writer.WriteAsync(outBuf.AsMemory(0, o), ct).ConfigureAwait(false);
                    o = 0;
                }
            }
            if (o > 0) await writer.WriteAsync(outBuf.AsMemory(0, o), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Re-encodes the file as UTF-8 without a BOM, streamed. Returns the detected encoding's name.</summary>
    public static async Task<string> TranscodeToUtf8Async(string path, string output, CancellationToken ct)
    {
        GuardSize(path);
        var (enc, name) = DetectEncoding(path);
        using var reader = OpenReader(path, enc);
        await using var writer = OpenWriter(output, new UTF8Encoding(false));
        var buf = new char[ChunkChars];
        int n;
        while ((n = await reader.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
            await writer.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
        return name;
    }

    // ── Counts ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// <see cref="TextTools.Count"/> over a stream. Text elements are counted with the last element of each
    /// chunk held back uncounted until the next chunk proves it complete, so a grapheme split across chunks
    /// still counts once; totals saturate at <see cref="int.MaxValue"/> rather than wrapping.
    /// </summary>
    public static async Task<TextTools.Stats> CountAsync(string path, CancellationToken ct)
    {
        GuardSize(path);
        var (enc, _) = DetectEncoding(path);
        using var reader = OpenReader(path, enc);
        var buf = new char[ChunkChars];
        long lines = 0, words = 0, chars = 0, noSpace = 0;
        bool inWord = false, any = false, lastNewline = false;
        string carry = "";
        int n;
        while ((n = await reader.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            any = true;
            var chunk = new string(buf, 0, n);
            foreach (var c in chunk)
            {
                if (c == '\n') lines++;
                if (char.IsWhiteSpace(c)) inWord = false;
                else if (!inWord) { words++; inWord = true; }
            }
            lastNewline = chunk[^1] == '\n';
            var en = StringInfo.GetTextElementEnumerator(carry + chunk);
            string? held = null;
            while (en.MoveNext())
            {
                if (held is not null) { chars++; if (!held.All(char.IsWhiteSpace)) noSpace++; }
                held = en.GetTextElement();
            }
            carry = held ?? "";
        }
        if (carry.Length > 0) { chars++; if (!carry.All(char.IsWhiteSpace)) noSpace++; }
        long totalLines = !any ? 0 : lines + (lastNewline ? 0 : 1);
        int Sat(long v) => v > int.MaxValue ? int.MaxValue : (int)v;
        return new TextTools.Stats(Sat(totalLines), Sat(words), Sat(chars), Sat(noSpace));
    }

    // ── Line operations ──────────────────────────────────────────────────────────

    /// <summary>Applies a <see cref="TextTools.LineOps"/> operation to a large file, streaming.</summary>
    public static async Task TransformLinesAsync(string path, string output, string op, CancellationToken ct, Random? rng = null)
    {
        GuardSize(path);
        var (enc, name) = DetectEncoding(path);
        var outEnc = OutputEncoding(name);
        switch (op)
        {
            case "trim":
            case "noblank":
            case "number":
            case "dedupe":
                await ForwardAsync(path, output, op, enc, outEnc, ct).ConfigureAwait(false);
                break;
            case "sort":
            case "sortdesc":
                await SortAsync(path, output, descending: op == "sortdesc", enc, outEnc, ct).ConfigureAwait(false);
                break;
            case "reverse":
            case "shuffle":
                await IndexedAsync(path, output, op, enc, outEnc, rng ?? Random.Shared, ct).ConfigureAwait(false);
                break;
            default:
                throw new ArgumentException($"Unknown line operation '{op}'.");
        }
    }

    /// <summary>Keeps or removes lines containing literal text, without keeping the full file in memory.</summary>
    internal static async Task<(long Seen, long Kept)> FilterLinesAsync(string path, string output,
        string needle, bool keepMatches, bool matchCase, CancellationToken ct)
    {
        if (needle.Length == 0 || needle.Length > 4096 || needle.IndexOfAny(['\r', '\n', '\0']) >= 0)
            throw new ToolException("Enter a single line of text, up to 4096 characters.");
        ct.ThrowIfCancellationRequested();
        GuardSize(path);
        var (enc, name) = DetectEncoding(path);
        string newline = await ScanCrLfAsync(path, enc, ct).ConfigureAwait(false) ? "\r\n" : "\n";
        await using var reader = new LineReader(OpenReader(path, enc),1024*1024);
        await using var writer = new LineWriter(OpenWriter(output, OutputEncoding(name)), newline);
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        long seen = 0, kept = 0;
        while (await reader.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            ct.ThrowIfCancellationRequested();
            seen++;
            if (line.Contains(needle, comparison) != keepMatches) continue;
            await writer.WriteLineAsync(line, ct).ConfigureAwait(false);
            kept++;
        }
        writer.TrailingNewline = reader.LastLineTerminated;
        await writer.FinishAsync(ct).ConfigureAwait(false);
        return (seen, kept);
    }

    /// <summary>Whether the file uses CRLF anywhere (TextTools.NewlineOf's rule), from one scan pass.</summary>
    static async Task<bool> ScanCrLfAsync(string path, Encoding enc, CancellationToken ct)
    {
        using var reader = OpenReader(path, enc);
        var buf = new char[ChunkChars];
        bool prevCr = false;
        int n;
        while ((n = await reader.ReadAsync(buf.AsMemory(), ct).ConfigureAwait(false)) > 0)
            for (int i = 0; i < n; i++)
            {
                if (buf[i] == '\n' && prevCr) return true;
                prevCr = buf[i] == '\r';
            }
        return false;
    }

    /// <summary>One forward pass (number needs the line count first, so it counts in a pass of its own).</summary>
    static async Task ForwardAsync(string path, string output, string op, Encoding enc, Encoding outEnc, CancellationToken ct)
    {
        long total = 0;
        int width = 0;
        if (op == "number")
        {
            await using var counter = new LineReader(OpenReader(path, enc));
            while (await counter.ReadLineAsync(ct).ConfigureAwait(false) is not null) total++;
            width = total.ToString(CultureInfo.InvariantCulture).Length;
        }

        string newline = await ScanCrLfAsync(path, enc, ct).ConfigureAwait(false) ? "\r\n" : "\n";
        await using var lines = new LineReader(OpenReader(path, enc));
        await using var writer = new LineWriter(OpenWriter(output, outEnc), newline);
        var seen = op == "dedupe" ? new HashSet<string>(StringComparer.Ordinal) : null;
        long i = 0;
        string? line;
        while ((line = await lines.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
        {
            i++;
            switch (op)
            {
                case "trim": await writer.WriteLineAsync(line.Trim(), ct).ConfigureAwait(false); break;
                case "noblank": if (!string.IsNullOrWhiteSpace(line)) await writer.WriteLineAsync(line, ct).ConfigureAwait(false); break;
                case "dedupe": if (seen!.Add(line)) await writer.WriteLineAsync(line, ct).ConfigureAwait(false); break;
                case "number":
                    await writer.WriteLineAsync(i.ToString(CultureInfo.InvariantCulture).PadLeft(width) + ". " + line, ct).ConfigureAwait(false);
                    break;
            }
        }
        writer.TrailingNewline = lines.LastLineTerminated;
        await writer.FinishAsync(ct).ConfigureAwait(false);
    }

    /// <summary>External merge sort: bounded runs spill to temp files, then a heap merges them in order.</summary>
    static async Task SortAsync(string path, string output, bool descending, Encoding enc, Encoding outEnc, CancellationToken ct)
    {
        var natural = CultureInfo.CurrentCulture.CompareInfo.GetStringComparer(CompareOptions.NumericOrdering | CompareOptions.IgnoreCase);
        int Compare(string a, long ai, string b, long bi)
        {
            int c = descending ? natural.Compare(b, a) : natural.Compare(a, b);
            return c != 0 ? c : ai.CompareTo(bi); // stable: equal lines keep their original order, like OrderBy
        }

        var runs = new List<string>();
        try
        {
            await using var lines = new LineReader(OpenReader(path, enc));
            var run = new List<(string Line, long Index)>();
            long chars = 0, index = 0;
            string? line;
            while ((line = await lines.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                run.Add((line, index++));
                chars += line.Length;
                if (run.Count >= SortRunLines || chars >= SortRunChars)
                {
                    runs.Add(WriteRun(run, Compare));
                    run = [];
                    chars = 0;
                }
            }
            bool trailing = lines.LastLineTerminated;
            string newline = lines.SawCrLf ? "\r\n" : "\n";
            if (run.Count > 0 || runs.Count == 0) runs.Add(WriteRun(run, Compare));

            var readers = new List<BinaryReader>();
            try
            {
                var heap = new PriorityQueue<(int Run, string Line, long Index), (string Line, long Index)>(
                    Comparer<(string Line, long Index)>.Create((a, b) => Compare(a.Line, a.Index, b.Line, b.Index)));
                for (int r = 0; r < runs.Count; r++)
                {
                    var br = new BinaryReader(new FileStream(runs[r], FileMode.Open, FileAccess.Read, FileShare.Read,
                        1 << 16, FileOptions.SequentialScan));
                    readers.Add(br);
                    if (TryReadRecord(br, out var first, out var fi)) heap.Enqueue((r, first, fi), (first, fi));
                }
                await using var writer = new LineWriter(OpenWriter(output, outEnc), newline) { TrailingNewline = trailing };
                while (heap.Count > 0)
                {
                    var (r, line2, _) = heap.Dequeue();
                    await writer.WriteLineAsync(line2, ct).ConfigureAwait(false);
                    if (TryReadRecord(readers[r], out var next, out var ni)) heap.Enqueue((r, next, ni), (next, ni));
                }
                await writer.FinishAsync(ct).ConfigureAwait(false);
            }
            finally { foreach (var br in readers) br.Dispose(); }
        }
        finally { foreach (var f in runs) TryDelete(f); }

        static string WriteRun(List<(string Line, long Index)> run, Func<string, long, string, long, int> compare)
        {
            run.Sort((a, b) => compare(a.Line, a.Index, b.Line, b.Index));
            var file = ImageOps.TempFile(".run");
            using var bw = new BinaryWriter(new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None));
            foreach (var (line, index) in run)
            {
                bw.Write(index);
                bw.Write(line);
            }
            return file;
        }

        static bool TryReadRecord(BinaryReader br, out string line, out long index)
        {
            try
            {
                index = br.ReadInt64();
                line = br.ReadString();
                return true;
            }
            catch (EndOfStreamException) { line = ""; index = 0; return false; }
        }
    }

    /// <summary>
    /// Reverse and shuffle: the lines are first copied to a temp file of length-prefixed records behind a
    /// sparse index (the offset of every <see cref="IndexStride"/>-th line), then emitted in the wanted
    /// order by seeking — the whole file is never in memory. Shuffle's permutation costs 8 bytes per line.
    /// </summary>
    static async Task IndexedAsync(string path, string output, string op, Encoding enc, Encoding outEnc, Random rng, CancellationToken ct)
    {
        var copy = ImageOps.TempFile(".lines");
        try
        {
            var checkpoints = new List<long>();
            long count = 0;
            bool trailing;
            string newline;
            await using (var lines = new LineReader(OpenReader(path, enc)))
            {
                await using var bw = new BinaryWriter(new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous));
                string? line;
                while ((line = await lines.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
                {
                    if (count % IndexStride == 0) checkpoints.Add(((FileStream)bw.BaseStream).Position);
                    bw.Write(line);
                    count++;
                }
                trailing = lines.LastLineTerminated;
                newline = lines.SawCrLf ? "\r\n" : "\n";
            }

            await using var writer = new LineWriter(OpenWriter(output, outEnc), newline) { TrailingNewline = trailing };
            using var fs = new FileStream(copy, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.RandomAccess);

            string ReadLineAt(long index)
            {
                int block = (int)(index / IndexStride);
                fs.Position = checkpoints[block];
                using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
                string s = "";
                for (long k = block * (long)IndexStride; k <= index; k++) s = br.ReadString();
                return s;
            }

            if (op == "reverse")
            {
                var blockLines = new List<string>(IndexStride);
                for (long start = count == 0 ? -1 : (count - 1) / IndexStride * IndexStride; start >= 0; start -= IndexStride)
                {
                    blockLines.Clear();
                    fs.Position = checkpoints[(int)(start / IndexStride)];
                    using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: true);
                    for (long k = start; k < Math.Min(start + IndexStride, count); k++) blockLines.Add(br.ReadString());
                    for (int k = blockLines.Count - 1; k >= 0; k--)
                        await writer.WriteLineAsync(blockLines[k], ct).ConfigureAwait(false);
                }
            }
            else // shuffle
            {
                var order = new long[count];
                for (long i = 0; i < count; i++) order[i] = i;
                rng.Shuffle(order.AsSpan());
                foreach (var index in order)
                    await writer.WriteLineAsync(ReadLineAt(index), ct).ConfigureAwait(false);
            }
            await writer.FinishAsync(ct).ConfigureAwait(false);
        }
        finally { TryDelete(copy); }
    }

    /// <summary>Byte-for-byte comparison of two files, chunked (decides "nothing to change" for large files).</summary>
    public static async Task<bool> FilesEqualAsync(string a, string b, CancellationToken ct)
    {
        if (new FileInfo(a).Length != new FileInfo(b).Length) return false;
        await using var fa = new FileStream(a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous);
        await using var fb = new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous);
        var ba = new byte[1 << 16];
        var bb = new byte[1 << 16];
        while (true)
        {
            int na = await fa.ReadAsync(ba, ct).ConfigureAwait(false);
            int nb = await fb.ReadAsync(bb, ct).ConfigureAwait(false);
            if (na != nb) return false;
            if (na == 0) return true;
            if (!ba.AsSpan(0, na).SequenceEqual(bb.AsSpan(0, nb))) return false;
        }
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Lines as <see cref="TextTools"/> splits them ('\n' ends a line, trailing '\r's are part of the ending),
    /// read in chunks. The final line comes back whether or not it was terminated.
    /// </summary>
    sealed class LineReader(StreamReader reader,int maximumLineCharacters=int.MaxValue) : IAsyncDisposable
    {
        readonly char[] _buf = new char[ChunkChars];
        readonly StringBuilder _line = new();
        int _pos, _len;
        bool _eof;

        /// <summary>True when any line so far ended CR LF (the file's newline style, as TextTools.NewlineOf sees it).</summary>
        public bool SawCrLf { get; private set; }

        /// <summary>True when the last line read was ended by a newline (the file's trailing-newline flag).</summary>
        public bool LastLineTerminated { get; private set; }

        string? _pending;
        bool _first = true;

        public async Task<string?> ReadLineAsync(CancellationToken ct)
        {
            if (_pending is not null)
            {
                var p = _pending;
                _pending = null;
                return p;
            }
            var line = await ReadRawLineAsync(ct).ConfigureAwait(false);
            // TextTools.SplitLines treats a file that is only a newline as having no lines at all
            // (the body left after removing the trailing newline is empty). Match it: a lone empty
            // first line counts only when another line follows it.
            if (_first && line is "" && LastLineTerminated)
            {
                var next = await ReadRawLineAsync(ct).ConfigureAwait(false);
                if (next is null) return null;
                _pending = next;
            }
            _first = false;
            return line;
        }

        async Task<string?> ReadRawLineAsync(CancellationToken ct)
        {
            _line.Clear();
            bool any = false;
            while (true)
            {
                if (_pos >= _len)
                {
                    if (_eof) return any ? Finish(terminated: false) : null;
                    _len = await reader.ReadAsync(_buf, ct).ConfigureAwait(false);
                    _pos = 0;
                    if (_len == 0) _eof = true;
                    continue;
                }
                int nl = Array.IndexOf(_buf, '\n', _pos, _len - _pos);
                if (nl < 0)
                {
                    if(_len-_pos>maximumLineCharacters-_line.Length)throw new ToolException("Line filtering accepts at most 1 Mi characters per line.");
                    _line.Append(_buf, _pos, _len - _pos);
                    _pos = _len;
                    any = true;
                    continue;
                }
                if(nl-_pos>maximumLineCharacters-_line.Length)throw new ToolException("Line filtering accepts at most 1 Mi characters per line.");
                _line.Append(_buf, _pos, nl - _pos);
                if (nl > _pos && _buf[nl - 1] == '\r' || _line.Length > 0 && _line[^1] == '\r') SawCrLf = true;
                _pos = nl + 1;
                return Finish(terminated: true);
            }
        }

        string Finish(bool terminated)
        {
            LastLineTerminated = terminated;
            while (_line.Length > 0 && _line[^1] == '\r') _line.Length--;
            return _line.ToString();
        }

        public ValueTask DisposeAsync()
        {
            reader.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Writes lines joined by a newline, with the trailing newline only when the source had one and anything was written.</summary>
    sealed class LineWriter(StreamWriter writer, string newline) : IAsyncDisposable
    {
        long _lines, _chars;

        public bool TrailingNewline { get; set; }

        public async Task WriteLineAsync(string line, CancellationToken ct)
        {
            if (_lines > 0) await writer.WriteAsync(newline.AsMemory(), ct).ConfigureAwait(false);
            if (line.Length > 0) await writer.WriteAsync(line.AsMemory(), ct).ConfigureAwait(false);
            _lines++;
            _chars += line.Length;
        }

        public async Task FinishAsync(CancellationToken ct)
        {
            // TextTools.Join adds the trailing newline only when the joined text is non-empty.
            if (TrailingNewline && (_lines > 1 || _chars > 0))
                await writer.WriteAsync(newline.AsMemory(), ct).ConfigureAwait(false);
            await writer.FlushAsync(ct).ConfigureAwait(false);
        }

        public async ValueTask DisposeAsync() => await writer.DisposeAsync().ConfigureAwait(false);
    }
}
