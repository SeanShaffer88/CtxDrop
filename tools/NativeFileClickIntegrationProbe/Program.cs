using System.Text.Json;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 0 || args is ["--help"])
            {
                Console.WriteLine("Original CtxDrop Windows live held-click integration probe.\n" +
                    "prepare --parent <private task work directory> [--desktop] --allow-fixtures\n" +
                    "cleanup-selftest --parent <private task work directory> --allow-owned-work-tests\n" +
                    "diagnostics-selftest --parent <private task work directory> --allow-owned-work-tests\n" +
                    "inspect --receipt <receipt.json> --receipt-sha256 <SHA256> --surface Explorer|Desktop\n" +
                    "run --receipt <receipt.json> --receipt-sha256 <SHA256> --surface Explorer|Desktop --scenario <name> --runtime-sha256 <SHA256> --source-revision <40hex> --allow-live-input\n" +
                    "cleanup --receipt <receipt.json> --receipt-sha256 <SHA256> --allow-cleanup\n" +
                    "Live cases require a fresh runtime copy under <fixture-root>/cases and exclusive controller input approval.\n" +
                    "Preparation uses CreateNew, original inert files, exact native identity and retained receipts.\n" +
                    "Cleanup removes only unchanged receipt-listed Desktop files and empty owned Desktop directories.\n" +
                    "INPUT x64 ABI bytes: " + InputLease.NativeInputSize);
                return 0;
            }
            var options = Options(args);
            if (args[0] == "prepare")
            {
                Fixtures.Require(options.ContainsKey("--allow-fixtures"), "Fixture creation requires the explicit controller-reviewed command.");
                var receipt = Fixtures.Prepare(Required(options, "--parent"), options.ContainsKey("--desktop"));
                string path = Path.Combine(receipt.Root, "receipt.json");
                Console.WriteLine(JsonSerializer.Serialize(new { receiptPath = path, sha256 = Fixtures.Hash(path), receipt }, Fixtures.Json));
                return 0;
            }
            if (args[0] == "cleanup")
            {
                Fixtures.Require(options.ContainsKey("--allow-cleanup"), "Cleanup requires the explicit controller-reviewed command.");
                string path = Required(options, "--receipt");
                Console.WriteLine(JsonSerializer.Serialize(Fixtures.CleanupDesktop(Fixtures.Load(path, Required(options, "--receipt-sha256"))), Fixtures.Json));
                return 0;
            }
            if (args[0] == "cleanup-selftest")
            {
                Fixtures.Require(options.ContainsKey("--allow-owned-work-tests"), "Owned-work tests require the explicit controller-reviewed command.");
                return CleanupSelfTests.Run(Required(options, "--parent"));
            }
            if (args[0] == "diagnostics-selftest")
            {
                Fixtures.Require(options.ContainsKey("--allow-owned-work-tests"), "Owned-work tests require the explicit controller-reviewed command.");
                return DiagnosticsSelfTests.Run(Required(options, "--parent")).GetAwaiter().GetResult();
            }
            if (args[0] is "inspect" or "run")
            {
                var receipt = Fixtures.Load(Required(options, "--receipt"), Required(options, "--receipt-sha256"));
                Fixtures.Verify(receipt);
                string surfaceName = Required(options, "--surface");
                if (args[0] == "inspect")
                {
                    using var surface = ShellSurface.Open(receipt, surfaceName);
                    var snapshot = ViewObservation.Scan(surface).GetAwaiter().GetResult();
                    // Never serialize AllItemBounds: Desktop geometry may include unrelated icons.
                    Console.WriteLine(JsonSerializer.Serialize(new { surface = surfaceName, view = surface.Window.ToInt64(), rootWindow = surface.RootWindow.ToInt64(), surface.ProcessId, owned = snapshot.Owned, clientBounds = surface.ClientBounds(), inputInjected = false }, Fixtures.Json));
                    return 0;
                }
                Fixtures.Require(options.ContainsKey("--allow-live-input"), "Live input requires explicit controller approval after independent audit.");
                using var runtime = new PinnedRuntime(Required(options, "--runtime-sha256"), Required(options, "--source-revision"));
                return CaseDriver.Run(receipt, surfaceName, Required(options, "--scenario"), runtime.Manifest, Required(options, "--receipt"), Required(options, "--receipt-sha256"), Required(options, "--runtime-sha256"));
            }
            throw new ArgumentException("Unknown command. Use --help; no input was sent.");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.GetType().Name + ": " + error.Message);
            return 1;
        }
    }

    internal static Dictionary<string, string> Options(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 1; i < args.Length; i++)
        {
            string key = args[i];
            if (key is "--desktop" or "--allow-live-input" or "--allow-fixtures" or "--allow-cleanup" or "--allow-owned-work-tests") { if (!result.TryAdd(key, "true")) throw new ArgumentException("Duplicate option."); }
            else
            {
                if (!key.StartsWith("--", StringComparison.Ordinal) || ++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal) || !result.TryAdd(key, args[i]))
                    throw new ArgumentException("Missing, duplicate or invalid option.");
            }
        }
        return result;
    }
    internal static string Required(Dictionary<string, string> options, string key) => options.TryGetValue(key, out var value) ? value : throw new ArgumentException("Missing " + key);
}
